using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game's save states, the ones you made and the automatic ones, newest first, with the device each came from, and
/// the game started from any of them (Texel 1.0.6's GameSavesView). Save history is the game's own save; this is states.
public sealed class GameSavesView : IPage
{
    private readonly AppModel _app;
    private readonly Game _game;
    private readonly Border _root;
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly List<(FocusRing ring, Action action)[]> _rows = new();
    private int _row, _column;
    private bool _busy;

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    public GameSavesView(AppModel app, Game game)
    {
        _app = app;
        _game = game;
        var title = KTheme.Display("Saves · " + game.DisplayTitle, 18, FontWeight.SemiBold)
            .With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(14, 0, 0, 0); t.TextTrimming = TextTrimming.CharacterEllipsis; });
        var back = UI.GlassIconButton(Icons.Close, Back);
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(back, Dock.Left);
        header.Children.Add(back);
        header.Children.Add(title);
        var layout = new DockPanel { Margin = new Thickness(24) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(_scroll);
        _root = new Border
        {
            CornerRadius = new CornerRadius(28), ClipToBounds = true, MaxWidth = 860, MaxHeight = 760, Margin = new Thickness(32),
            Background = new SolidColorBrush(KTheme.Graphite),
            BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow,
            Child = layout,
        };
        Build();
    }

    public void Activate() => _app.Pad.Push("gameSaves", Handle);
    public void Deactivate() => _app.Pad.Pop("gameSaves");
    public void Refresh() { }

    private void Back() => _app.Window.ShowSheet(new GameDetailView(_app, _game));

    private void Build()
    {
        _rows.Clear();
        var saves = SaveStateStore.Timeline(_game.Id);
        var list = new StackPanel { Spacing = 10, Margin = new Thickness(4, 2, 10, 4) };
        list.Children.Add(KTheme.Body(saves.Count == 0
                ? "No saves yet. Save from the game's menu while you play, and your saves show up here."
                : "Start the game from any of these moments. Saves from your other devices arrive with Cloud Sync and say where they came from.",
            13, opacity: 0.65).With(t => t.TextWrapping = TextWrapping.Wrap));
        var manual = SaveStateStore.Slots(_game.Id).OrderBy(s => s.Index).Select(s => s.Index).ToList();
        foreach (var save in saves) list.Children.Add(Row(save, manual));
        _scroll.Content = list;
        _row = Math.Clamp(_row, 0, Math.Max(0, _rows.Count - 1));
        Focus(_app.Pad.IsConnected);
    }

    private static string When(DateTime utc)
    {
        var date = utc.ToLocalTime();
        return date.Date == DateTime.Today ? $"Today, {date:t}" : date.Date == DateTime.Today.AddDays(-1) ? $"Yesterday, {date:t}" : $"{date:MMM d, yyyy}, {date:t}";
    }

    private Control Row(SaveSlot save, List<int> manual)
    {
        // "Save 2" for one the player made (counted as the pause menu lists them); automatic ones by their time.
        var name = save.Kind == "manual" ? $"Save {manual.IndexOf(save.Index) + 1}" : "Automatic save";
        var from = SaveOrigins.Device(save);
        var detail = string.Join(" · ", new[] { When(save.Date), from != null ? "From " + from : null,
            SaveStateStore.CoreMismatch(save) != null ? "Made with another core" : null }.OfType<string>());
        var text = UI.VStack(2, KTheme.Body(name, 14.5, FontWeight.SemiBold).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis),
            KTheme.Body(detail, 12.5, opacity: 0.6));
        text.VerticalAlignment = VerticalAlignment.Center;
        Control picture = new Border { Width = 96, Height = 72, CornerRadius = new CornerRadius(8), Background = KTheme.Black(0.35) };
        try
        {
            if (File.Exists(save.ThumbnailPath))
                picture = new Border
                {
                    Width = 96, Height = 72, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = KTheme.Black(0.35),
                    Child = new Image { Source = new Bitmap(save.ThumbnailPath), Stretch = Stretch.Uniform },
                };
        }
        catch (Exception error) { Log.Write("saves: " + error.Message); }
        picture.Margin = new Thickness(0, 0, 14, 0);

        var index = _rows.Count;
        var buttons = new List<(FocusRing ring, Action action)>();
        Control Button(string title, string glyph, Func<Task> action)
        {
            var label = UI.HStack(7, KTheme.Icon(glyph, 13), KTheme.Body(title, 13, FontWeight.SemiBold).With(t => t.TextWrapping = TextWrapping.NoWrap));
            var ring = new FocusRing(KTheme.GlassCard(label.Pad(13, 9, 13, 9), 13), 13, 1.04, 3);
            var column = buttons.Count;
            void Run() => _ = RunAsync(action);
            ring.Tap(() => { _row = index; _column = column; Run(); });
            buttons.Add((ring, Run));
            return ring;
        }
        var actions = UI.HStack(8,
            Button("Start from here", Icons.Play, () => StartAsync(save)),
            Button("Delete", Icons.Trash, () => DeleteAsync(save, name)));
        _rows.Add(buttons.ToArray());
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(picture, Dock.Left);
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(picture);
        row.Children.Add(actions);
        row.Children.Add(text);
        return KTheme.GlassCard(row.Pad(10, 10, 10, 10), 16);
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        try { await action(); }
        catch (Exception error) { Log.Write("saves: " + error); _app.Window.ShowToast("That didn't work: " + error.Message); }
        finally { _busy = false; }
    }

    private async Task StartAsync(SaveSlot save)
    {
        if (_app.Playing != null) { _app.Window.ShowToast("Close the game that's playing first"); return; }
        _app.Window.CloseSheet();
        await _app.PlayFromSaveAsync(_game, save);
    }

    private async Task DeleteAsync(SaveSlot save, string name)
    {
        if (!await TextPrompt.ConfirmAsync(_app.Window, "Delete this save?", $"{name} from {When(save.Date)} is deleted for good. The game's own save isn't touched.", "Delete", "Cancel")) return;
        SaveStateStore.Delete(save);
        Build();
    }

    private void Focus(bool shown)
    {
        for (var r = 0; r < _rows.Count; r++)
            for (var c = 0; c < _rows[r].Length; c++)
                _rows[r][c].ring.Focused = shown && r == _row && c == _column;
        if (shown && _row < _rows.Count) _rows[_row][_column].ring.BringIntoView();
    }

    private void Handle(PadCommand command)
    {
        if (command is PadCommand.back or PadCommand.menu) { Back(); return; }
        if (_rows.Count == 0 || _busy) return;
        switch (command)
        {
            case PadCommand.up: _row = Math.Max(0, _row - 1); if (_row == 0) _scroll.Offset = default; break;
            case PadCommand.down: _row = Math.Min(_rows.Count - 1, _row + 1); break;
            case PadCommand.left: _column = Math.Max(0, _column - 1); break;
            case PadCommand.right: _column = Math.Min(1, _column + 1); break;
            case PadCommand.confirm: _rows[_row][_column].action(); return;
            default: return;
        }
        Focus(true);
    }
}
