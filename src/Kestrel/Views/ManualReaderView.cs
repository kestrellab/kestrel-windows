using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game's manual, full size (the iPhone's ManualReaderView): L / R or left / right turn pages, up / down zoom, B
/// closes; the mouse has arrows beside the page and the wheel scrolls a zoomed page. It opens at the page read last
/// time. PDFs are drawn by Windows' own renderer (PdfPages); a manual that is one picture shows as one page. From the
/// game page it is a sheet; over a paused game the pause card shows it and passes it the controller.
public sealed class ManualReaderView : IPage
{
    private readonly AppModel? _app;
    private readonly Game _game;
    private readonly string _path;
    private readonly Action _close;
    private readonly Border _root;
    private readonly Image _page = new() { Stretch = Stretch.Uniform };
    private readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
    };
    private readonly TextBlock _pageLine = KTheme.Body("", 12.5, opacity: 0.6);
    private readonly TextBlock _state = KTheme.Body("Opening the manual…", 14, opacity: 0.7).With(t =>
    {
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        t.TextWrapping = TextWrapping.Wrap;
        t.TextAlignment = TextAlignment.Center;
    });
    private PdfPages? _pdf;
    private Bitmap? _picture;
    private readonly Dictionary<int, Bitmap> _rendered = new();
    private int _index;
    private int _count;
    private double _zoom = 1;
    private bool _closed;

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    /// `app`: given when shown as a sheet, which takes the controller itself; over a game the pause card calls Handle.
    public ManualReaderView(Game game, string path, Action close, AppModel? app = null)
    {
        _app = app;
        _game = game;
        _path = path;
        _close = close;

        var title = KTheme.Display(game.DisplayTitle, 17, FontWeight.SemiBold).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis);
        var heading = UI.VStack(2, title, _pageLine);
        heading.VerticalAlignment = VerticalAlignment.Center;
        heading.Margin = new Thickness(14, 0, 0, 0);
        var done = new Border
        {
            Child = KTheme.Body("Done", 14, FontWeight.SemiBold).With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; }),
            MinWidth = 76, MinHeight = 34, CornerRadius = new CornerRadius(17), Background = KTheme.Brand, Padding = new Thickness(14, 0),
        }.Tap(Close);
        var hint = KTheme.Body("L / R turn pages · up / down zoom · B closes", 12, opacity: 0.5).With(t =>
        {
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(0, 0, 14, 0);
            t.TextWrapping = TextWrapping.NoWrap;
        });
        var right = UI.HStack(0, hint, done);
        right.VerticalAlignment = VerticalAlignment.Center;
        var closeButton = UI.GlassIconButton(Icons.Close, Close);
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(closeButton, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(closeButton);
        header.Children.Add(right);
        header.Children.Add(heading);

        _scroll.Content = _page;
        _scroll.SizeChanged += (_, _) => Fit();
        var previous = Arrow("‹", () => Turn(-1), HorizontalAlignment.Left);
        var next = Arrow("›", () => Turn(1), HorizontalAlignment.Right);
        var body = new Grid { Children = { new Border { Background = KTheme.Black(0.35), CornerRadius = new CornerRadius(14) }, _scroll, _state, previous, next } };

        var layout = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(body);
        _root = new Border
        {
            CornerRadius = new CornerRadius(24), ClipToBounds = true, Margin = new Thickness(24),
            Background = new SolidColorBrush(KTheme.Graphite),
            BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow,
            Child = layout,
        };
        _root.DetachedFromVisualTree += (_, _) => { if (_closed) Free(); };
        _ = OpenAsync();
    }

    /// Opens the game's manual from a page: in the reader when it's a PDF or a picture, else in Windows' own viewer.
    /// `back`: what closing the reader shows again.
    public static void Open(AppModel app, Game game, Action back)
    {
        if (Manuals.Find(game) is not string path) return;
        if (!Manuals.ReadsInApp(path)) { Manuals.Open(game); return; }
        app.Window.ShowSheet(new ManualReaderView(game, path, back, app));
    }

    private static Control Arrow(string glyph, Action action, HorizontalAlignment side) => new Border
    {
        Child = KTheme.Body(glyph, 30, FontWeight.SemiBold, 0.8).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
        Width = 44, Height = 72, CornerRadius = new CornerRadius(12), Background = KTheme.Black(0.35),
        HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0),
        Cursor = new Cursor(StandardCursorType.Hand),
    }.Tap(action);

    public void Activate() => _app?.Pad.Push("manual", Handle, capturesMenu: true);
    public void Deactivate() => _app?.Pad.Pop("manual");
    public void Refresh() { }

    public void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.previousTab or PadCommand.left: Turn(-1); break;
            case PadCommand.nextTab or PadCommand.right or PadCommand.confirm: Turn(1); break;
            case PadCommand.up: Zoom(1.25); break;
            case PadCommand.down: Zoom(0.8); break;
            case PadCommand.back or PadCommand.menu: Close(); break;
        }
    }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        Free();
        _close();
    }

    private void Free()
    {
        _pdf?.Dispose();
        _pdf = null;
    }

    private async Task OpenAsync()
    {
        try
        {
            if (Path.GetExtension(_path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                _pdf = await PdfPages.OpenAsync(_path);
                _count = _pdf.Count;
            }
            else
            {
                _picture = await Task.Run(() => new Bitmap(_path));
                _count = 1;
            }
        }
        catch (Exception error)
        {
            Log.Write("manual: " + error.Message);
            _count = 0;
        }
        if (_closed) { Free(); return; }
        if (_count == 0)
        {
            _state.Text = "This manual couldn't be opened.\n" + Path.GetFileName(_path);
            return;
        }
        _index = Math.Clamp(Manuals.LastPage(_game), 0, _count - 1);
        await ShowAsync();
    }

    private void Turn(int by)
    {
        if (_count == 0) return;
        var next = Math.Clamp(_index + by, 0, _count - 1);
        if (next == _index) return;
        _index = next;
        Manuals.SetLastPage(_game, _index);
        _ = ShowAsync();
    }

    private void Zoom(double factor)
    {
        _zoom = Math.Clamp(_zoom * factor, 1, 4);
        Fit();
    }

    /// The page fits the space at zoom 1; zoomed, it grows and the space scrolls.
    private void Fit()
    {
        var space = _scroll.Bounds.Size;
        if (space.Width <= 0 || space.Height <= 0) return;
        _page.Width = space.Width * _zoom;
        _page.Height = space.Height * _zoom;
    }

    private async Task ShowAsync()
    {
        var index = _index;
        _pageLine.Text = $"Page {index + 1} of {_count}";
        var bitmap = await PageAsync(index);
        if (_closed || index != _index) return;
        _page.Source = bitmap;
        _state.IsVisible = bitmap == null;
        if (bitmap == null) _state.Text = $"Page {index + 1} couldn't be drawn.";
        _scroll.Offset = default;
        Fit();
        // The next page is drawn ahead, so turning is quick.
        if (index + 1 < _count) _ = PageAsync(index + 1);
    }

    private async Task<Bitmap?> PageAsync(int index)
    {
        if (_picture != null) return _picture;
        if (_rendered.TryGetValue(index, out var ready)) return ready;
        if (_pdf is not { } pdf) return null;
        // Wide enough to read when zoomed in on a large screen.
        var png = await pdf.RenderAsync(index, 1800);
        if (png == null) return null;
        Bitmap? bitmap;
        try { bitmap = await Task.Run(() => { using var stream = new MemoryStream(png); return new Bitmap(stream); }); }
        catch (Exception error) { Log.Write("manual: " + error.Message); return null; }
        // A few pages either side are kept.
        foreach (var far in _rendered.Keys.Where(k => Math.Abs(k - _index) > 3).ToList()) _rendered.Remove(far);
        _rendered[index] = bitmap;
        return bitmap;
    }
}
