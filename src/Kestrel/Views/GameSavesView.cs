using System.Threading.Tasks;
using Avalonia.Platform.Storage;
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
    /// Which saves are shown: all, the ones made on this PC, or the ones Cloud Sync brought from other devices.
    private enum Filter { All, Here, Synced }
    private Filter _filter = Filter.All;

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
        var all = SaveStateStore.Timeline(_game.Id);
        var origins = all.ToDictionary(s => s.Id, SaveOrigins.Device);
        var synced = origins.Values.Count(d => d != null);
        if (synced == 0) _filter = Filter.All;
        var saves = _filter switch
        {
            Filter.Here => all.Where(s => origins[s.Id] == null).ToList(),
            Filter.Synced => all.Where(s => origins[s.Id] != null).ToList(),
            _ => all,
        };
        var list = new StackPanel { Spacing = 10, Margin = new Thickness(4, 2, 10, 4) };
        list.Children.Add(KTheme.Body(all.Count == 0
                ? "No save states yet. Save from the game's menu while you play, and they show up here."
                : "Start the game from any of these moments. Saves from your other devices arrive with Cloud Sync and say where they came from.",
            13, opacity: 0.65).With(t => t.TextWrapping = TextWrapping.Wrap));
        // All / This device / Other devices, once Cloud Sync has brought a save from another device (the iPhone's picker).
        if (synced > 0) list.Children.Add(Filters(all.Count, synced));
        var manual = SaveStateStore.Slots(_game.Id).OrderBy(s => s.Index).Select(s => s.Index).ToList();
        foreach (var save in saves) list.Children.Add(Row(save, manual, origins[save.Id]));
        if (_game.System.SupportsSaveStates()) list.Children.Add(ImportCell());
        _scroll.Content = list;
        _row = Math.Clamp(_row, 0, Math.Max(0, _rows.Count - 1));
        if (_rows.Count > 0) _column = Math.Clamp(_column, 0, _rows[_row].Length - 1);
        Focus(_app.Pad.IsConnected);
    }

    private Control Filters(int total, int synced)
    {
        var index = _rows.Count;
        var chips = new List<(FocusRing ring, Action action)>();
        var row = UI.HStack(8);
        foreach (var (filter, title) in new[] { (Filter.All, "All"), (Filter.Here, "This device"), (Filter.Synced, "Other devices") })
        {
            var on = _filter == filter;
            var label = KTheme.Body(title, 13, FontWeight.SemiBold).With(t => t.TextWrapping = TextWrapping.NoWrap);
            var chip = new Border
            {
                Child = label.Pad(14, 8, 14, 8), CornerRadius = new CornerRadius(14),
                Background = on ? KTheme.Brand : KTheme.Tint(0.08), BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(on ? 0 : 1),
            };
            var ring = new FocusRing(chip, 14, 1.04, 3);
            var column = chips.Count;
            void Choose() { _filter = filter; _row = index; _column = column; Build(); }
            ring.Tap(Choose);
            chips.Add((ring, Choose));
            row.Children.Add(ring);
        }
        _rows.Add(chips.ToArray());
        var summary = (total == 1 ? "1 save" : $"{total} saves") + $" · {synced} from your other devices";
        return UI.VStack(6, row, KTheme.Body(summary, 12.5, opacity: 0.6));
    }

    /// Brings a .state file in as a new manual save (the iPhone's "Import into a new slot").
    private Control ImportCell()
    {
        var index = _rows.Count;
        var label = UI.HStack(10, KTheme.Icon(Icons.LoadState, 15), UI.VStack(2,
            KTheme.Body("Import a save state", 14.5, FontWeight.SemiBold),
            KTheme.Body("A .state file from Kestrel Lab on another device or from RetroArch, added as a new save.", 12.5, opacity: 0.6)
                .With(t => t.TextWrapping = TextWrapping.Wrap)));
        var ring = new FocusRing(KTheme.GlassCard(label.Pad(14, 12, 14, 12), 16), 16, 1.02, 3);
        void Run() => _ = RunAsync(ImportAsync);
        ring.Tap(() => { _row = index; _column = 0; Run(); });
        _rows.Add(new (FocusRing ring, Action action)[] { (ring, Run) });
        return ring;
    }

    private static string When(DateTime utc)
    {
        var date = utc.ToLocalTime();
        return date.Date == DateTime.Today ? $"Today, {date:t}" : date.Date == DateTime.Today.AddDays(-1) ? $"Yesterday, {date:t}" : $"{date:MMM d, yyyy}, {date:t}";
    }

    private Control Row(SaveSlot save, List<int> manual, string? from)
    {
        // "Save 2" for one the player made (counted as the pause menu lists them); automatic ones by their time.
        var name = save.Kind == "manual" ? $"Save {manual.IndexOf(save.Index) + 1}" : "Automatic save";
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
            Button("Export", Icons.SaveState, () => ExportAsync(save, name)),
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

    /// Writes the state to a file the player picks: the core's data as it is (unpacked), as the iPhone exports it, so
    /// Kestrel Lab on another device, or RetroArch with the same core, can load it.
    private async Task ExportAsync(SaveSlot save, string name)
    {
        var path = await Pick.SaveAsync(_app.Window, new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = $"Export {name}",
            SuggestedFileName = $"{SafeName(_game.DisplayTitle)} - {save.Id}.state",
        });
        if (path == null) return;
        await Task.Run(() =>
        {
            var bytes = SaveStateStore.Read(save) ?? File.ReadAllBytes(save.StatePath);
            if (bytes.Length == 0) throw new InvalidDataException("the save is empty");
            AtomicFile.Write(path, bytes);
        });
        _app.Window.ShowToast("Saved " + Path.GetFileName(path));
    }

    private async Task ImportAsync()
    {
        var files = await Pick.FilesAsync(_app.Window, new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = $"A save state for {_game.DisplayTitle}" });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        var slot = await Task.Run(() =>
        {
            if (new FileInfo(path).Length is 0 or > 1024L << 20) return null;
            return SaveImport.ReadState(path) is { Length: > 0 } state ? SaveStateStore.Write(state, null, _game.Id) : null;
        });
        if (slot == null) { _app.Window.ShowToast("That isn't a save state Kestrel Lab can read"); return; }
        _app.Window.ShowToast("Save imported.");
        _filter = Filter.All;
        Build();
    }

    private static string SafeName(string text)
    {
        var safe = string.Concat(text.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim();
        return safe.Length == 0 ? "Save" : safe;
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
            case PadCommand.up: _row = Math.Max(0, _row - 1); _column = Math.Min(_column, _rows[_row].Length - 1); if (_row == 0) _scroll.Offset = default; break;
            case PadCommand.down: _row = Math.Min(_rows.Count - 1, _row + 1); _column = Math.Min(_column, _rows[_row].Length - 1); break;
            case PadCommand.left: _column = Math.Max(0, _column - 1); break;
            case PadCommand.right: _column = Math.Min(_rows[_row].Length - 1, _column + 1); break;
            case PadCommand.confirm: _rows[_row][_column].action(); return;
            default: return;
        }
        Focus(true);
    }
}
