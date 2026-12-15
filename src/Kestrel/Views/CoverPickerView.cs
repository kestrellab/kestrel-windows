using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// Choosing a game's artwork (iOS CoverPickerSheet): an Artwork shape bar (Box, Wide, Portrait, Banner), a search by
/// name across the box art database and SteamGridDB for that shape, the covers shown as they load, a picture file as
/// the other way, and "Reset to automatic artwork". Always says what it's doing: searching, how many it found, or why
/// there's nothing.
public sealed class CoverPickerView : IPage
{
    private readonly AppModel _app;
    private readonly Game _game;
    private readonly Border _root;
    private readonly TextBox _query;
    private readonly TextBlock _state;
    private readonly WrapPanel _results = new() { Orientation = Orientation.Horizontal };
    private readonly ProgressBar _busy = new() { IsIndeterminate = true, Height = 4, MinHeight = 4, IsVisible = false };
    private CancellationTokenSource? _search;
    private bool _choosing;
    private ArtKind _kind;
    private readonly StackPanel _shapes = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly TextBlock _shapeNote = KTheme.Body("", 12.5, opacity: 0.6).With(t => t.TextWrapping = TextWrapping.Wrap);
    private readonly Image _current = new() { Width = 76, Height = 60, Stretch = Stretch.Uniform };
    private readonly StackPanel _resetRow = new() { Spacing = 4 };
    private readonly TextBlock _resetNote = KTheme.Body("", 12.5, opacity: 0.6).With(t => { t.TextWrapping = TextWrapping.Wrap; t.IsVisible = false; });
    private bool _resetting;
    private TextBlock? _header;

    private static readonly ArtKind[] Shapes = { ArtKind.box, ArtKind.wide, ArtKind.portrait, ArtKind.hero };

    private static string ShapeLabel(ArtKind kind) => kind switch
    {
        ArtKind.wide => "Wide", ArtKind.portrait => "Portrait", ArtKind.hero => "Banner", _ => "Box",
    };

    private static string ShapeNote(ArtKind kind) => kind switch
    {
        ArtKind.wide => "Used for the featured game and wide library tiles.",
        ArtKind.portrait => "Used for upright covers and portrait library tiles.",
        ArtKind.hero => "A panoramic background used when a game has no wide art.",
        _ => "The game's cover in the library and on its page.",
    };

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    public CoverPickerView(AppModel app, Game game, ArtKind? kind = null)
    {
        _app = app;
        _game = game;
        _kind = kind ?? (app.Settings.LandscapeTiles ? ArtKind.wide : ArtKind.box);
        _query = new TextBox { Text = CoverArt.SearchName(game.DisplayTitle), MinWidth = 320, Watermark = "Game name" };
        _query.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; Search(); } };
        _state = KTheme.Body("", 13, opacity: 0.65).With(t => t.TextWrapping = TextWrapping.Wrap);

        var search = Button("Search", Icons.Search, Search);
        var file = Button("Choose a file…", Icons.Photo, () => _ = FromFileAsync());
        var close = UI.GlassIconButton(Icons.Close, Back);
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(close, Dock.Left);
        header.Children.Add(close);
        var currentFrame = new Border { Child = _current, CornerRadius = new CornerRadius(6), ClipToBounds = true, Background = KTheme.Black(0.24), Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(currentFrame, Dock.Right);
        header.Children.Add(currentFrame);
        header.Children.Add(_header = KTheme.Display("Artwork for " + game.DisplayTitle, 18, FontWeight.SemiBold)
            .With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(14, 0, 0, 0); t.TextTrimming = TextTrimming.CharacterEllipsis; }));

        var shapeLine = UI.HStack(12, KTheme.Body("Artwork shape", 13, FontWeight.SemiBold, 0.75).With(t => t.VerticalAlignment = VerticalAlignment.Center), _shapes);
        var bar = UI.HStack(10, _query, search, file);
        var top = UI.VStack(10, header, shapeLine, _shapeNote, _resetRow, bar, _busy, _state);
        var scroll = new ScrollViewer { Content = _results, Margin = new Thickness(0, 14, 0, 0) };
        var layout = new DockPanel { Margin = new Thickness(24) };
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(scroll);
        _root = new Border
        {
            CornerRadius = new CornerRadius(28), ClipToBounds = true, MaxWidth = 1100, MaxHeight = 760, Margin = new Thickness(32),
            Background = new SolidColorBrush(KTheme.Graphite),
            BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow,
            Child = layout,
        };
        ShowShape();
    }

    /// The shape bar, the note and current picture for the shape chosen, the reset row, then a search for that shape.
    private void ShowShape()
    {
        _shapes.Children.Clear();
        foreach (var kind in Shapes)
        {
            var chosen = kind == _kind;
            var chip = new Border
            {
                Child = KTheme.Body(ShapeLabel(kind), 13, FontWeight.SemiBold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
                MinWidth = 84, MinHeight = 32, Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(9),
                Background = chosen ? KTheme.Brand : KTheme.Tint(0.08),
                BorderBrush = KTheme.Tint(chosen ? 0.3 : 0.12), BorderThickness = new Thickness(1),
            };
            var pick = kind;
            _shapes.Children.Add(chip.Tap(() => { if (_kind != pick) { _kind = pick; ShowShape(); } }));
        }
        _shapeNote.Text = ShapeNote(_kind);
        _current.Source = CoverArt.LoadKind(_game, _kind, 240);
        _current.IsVisible = _current.Source != null;
        ShowReset();
        Search();
    }

    /// "Reset to automatic artwork": once the player has picked art of any shape (or chose the plain cover).
    private void ShowReset()
    {
        _resetRow.Children.Clear();
        if (!CoverArt.HasPicks(_game) && !_resetNote.IsVisible) return;
        if (CoverArt.HasPicks(_game) || _resetting)
            _resetRow.Children.Add(Button(_resetting ? "Resetting…" : "Reset to automatic artwork", Icons.Restart, () => _ = ResetAsync()).With(b => b.HorizontalAlignment = HorizontalAlignment.Left));
        _resetRow.Children.Add(_resetNote);
    }

    private async Task ResetAsync()
    {
        if (_resetting || _choosing) return;
        _resetting = true;
        _resetNote.IsVisible = false;
        ShowReset();
        int? found;
        try { found = await CoverArt.ResetAsync(_game); }
        catch (Exception error) { Log.Write("covers: reset: " + error.Message); found = null; }
        _resetting = false;
        _resetNote.Text = found switch
        {
            null => "Couldn't reach the box art database or SteamGridDB. Your artwork wasn't changed.",
            0 => "No automatic artwork found; the plain cover is shown.",
            _ => "Automatic artwork restored.",
        };
        _resetNote.IsVisible = true;
        if (found != null) _app.Library.NotifyChanged();
        _current.Source = CoverArt.LoadKind(_game, _kind, 240);
        _current.IsVisible = _current.Source != null;
        ShowReset();
    }

    /// A controller's way around the page.
    private PadWalk? _walk;

    public void Activate()
    {
        _walk ??= new PadWalk(() => _root);
        _app.Pad.Push("coverPicker", command =>
        {
            if (command == Kestrel.Controller.PadCommand.back) Back();
            else _walk.Handle(command);
        });
        _walk.Start();
    }

    public void Deactivate() { _walk?.Clear(); _app.Pad.Pop("coverPicker"); _search?.Cancel(); }
    public void Refresh() { }

    private static Control Button(string title, string glyph, Action action)
    {
        var row = UI.HStack(8, KTheme.Icon(glyph, 15), KTheme.Body(title, 14, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        row.VerticalAlignment = VerticalAlignment.Center;
        row.Margin = new Thickness(14, 0);
        var card = KTheme.GlassCard(row, 14);
        card.MinHeight = 36;
        return card.Tap(action);
    }

    private void Back() => _app.Window.ShowSheet(new GameDetailView(_app, _game));

    private async void Search()
    {
        _search?.Cancel();
        var cancel = (_search = new CancellationTokenSource()).Token;
        var name = (_query.Text ?? "").Trim();
        if (name.Length == 0) { _state.Text = "Type the game's name."; return; }
        _results.Children.Clear();
        _busy.IsVisible = true;
        _state.Text = _kind == ArtKind.box ? $"Searching the box art database and SteamGridDB for “{name}”…" : $"Searching SteamGridDB for “{name}”…";
        try
        {
            var (options, failed) = await CoverArt.SearchKindAsync(_game, name, _kind, cancel);
            if (cancel.IsCancellationRequested) return;
            _busy.IsVisible = false;
            _state.Text = options.Count > 0
                ? $"{options.Count} cover{(options.Count == 1 ? "" : "s")} found. Click one to use it."
                : failed ? "Couldn't reach a cover service. Check the connection and try again."
                : "Nothing found for this name. Try a shorter name, or the name without its subtitle.";
            foreach (var option in options) _results.Children.Add(Tile(option, cancel));
        }
        catch (OperationCanceledException) { }
    }

    /// One cover: a placeholder at once, its picture as soon as it arrives.
    private Control Tile(CoverArt.CoverOption option, CancellationToken cancel)
    {
        var picture = new Image { Stretch = Stretch.Uniform };
        var label = KTheme.Body(option.Source, 11, opacity: 0.55).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; });
        // A landscape picture gets a tile twice as wide, the shape it has on the library; a banner wider still.
        var landscape = option.Source is "Landscape" or "Wide" or "Banner";
        var banner = option.Source == "Banner";
        var frame = new Border
        {
            Width = banner ? 478 : landscape ? 314 : 150, Height = banner ? 154 : landscape ? 147 : 210, CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = KTheme.Tint(0.06),
            Child = new Grid { Children = { new ProgressBar { IsIndeterminate = true, Width = 60, Height = 4, MinHeight = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, picture } },
        };
        var tile = UI.VStack(4, frame, label);
        tile.Margin = new Thickness(0, 0, 14, 14);
        tile.Width = banner ? 478 : landscape ? 314 : 150;
        ToolTip.SetTip(tile, option.Name);
        _ = LoadAsync();
        async Task LoadAsync()
        {
            var data = await CoverArt.DownloadOptionAsync(option, cancel, thumb: true);
            if (cancel.IsCancellationRequested) return;
            if (data == null) { frame.Child = KTheme.Body("Couldn't load", 12, opacity: 0.5).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }); return; }
            try { using var stream = new MemoryStream(data); picture.Source = Bitmap.DecodeToWidth(stream, 300); ((Grid)frame.Child).Children.RemoveAt(0); }
            catch (Exception) { frame.Child = KTheme.Body("Couldn't load", 12, opacity: 0.5); }
        }
        return tile.Tap(() => _ = ChooseAsync(option));
    }

    private async Task ChooseAsync(CoverArt.CoverOption option)
    {
        if (_choosing) return;
        _choosing = true;
        _busy.IsVisible = true;
        _state.Text = "Saving the cover…";
        var ok = await CoverArt.ChooseAsync(_game, option, _kind);
        _choosing = false;
        _busy.IsVisible = false;
        if (!ok) { _state.Text = "That picture couldn't be downloaded. Try another one."; return; }
        _app.Library.NotifyChanged();
        _app.Window.ShowToast(ShapeLabel(_kind) + " artwork changed");
        Back();
    }

    private async Task FromFileAsync()
    {
        var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
        {
            Title = $"{ShapeLabel(_kind)} artwork for {_game.DisplayTitle}",
            FileTypeFilter = new[] { FilePickerFileTypes.ImageAll },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        var kind = _kind;
        var ok = await Task.Run(() => CoverArt.ChooseFileAsync(_game, kind, path));
        if (!ok) { _state.Text = "That file isn't a picture Kestrel Lab can read."; return; }
        _app.Library.NotifyChanged();
        _app.Window.ShowToast(ShapeLabel(kind) + " artwork changed");
        Back();
    }
}
