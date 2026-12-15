using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game's save files that live on a memory card or in the console's own storage, from its page (the iPhone's
/// GameSaveFilesView): PS2 memory cards and Dreamcast VMUs exported and imported whole, a GameCube game's saves on
/// the card region and slot the player picks, and a 3DS game's save and extra data as Checkpoint lays them out, with
/// whether an update is installed. Whatever an import replaces is kept in Save history first.
public sealed class GameSaveFilesView : IPage
{
    private readonly AppModel _app;
    private readonly Game _game;
    private readonly Border _root;
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly List<(FocusRing ring, Action action)[]> _rows = new();
    private int _row, _column;
    private bool _busy;
    private string? _message;

    // GameCube: the card region and slot an import goes to, and a .gci handed over from the game page.
    private string _region = "USA";
    private string _slot = GameCubeCard.Slots[0];
    private string? _pendingGci;

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    /// The consoles this page is for.
    public static bool Supports(GameSystem system) => system is GameSystem.ps2 or GameSystem.dreamcast or GameSystem.gamecube or GameSystem.n3ds;

    /// The game page's cell for it.
    public static string CellTitle(GameSystem system) => system switch
    {
        GameSystem.ps2 => "PS2 memory cards",
        GameSystem.dreamcast => "Dreamcast VMUs",
        GameSystem.gamecube => "GameCube memory card",
        _ => "Nintendo 3DS save",
    };

    /// `gci`: a GameCube save to import, chosen on the game page; this page asks where it goes.
    public GameSaveFilesView(AppModel app, Game game, string? gci = null)
    {
        _app = app;
        _game = game;
        _pendingGci = gci;
        if (game.System == GameSystem.gamecube && ConsoleSaves.GameId(game) is { Length: 6 } id)
        {
            // The region the game's saves are already in, else the one its ID suggests.
            var found = GameCubeCard.Entries(id).Select(e => e.Region).Distinct().ToList();
            _region = found.Count == 1 ? found[0] : GameCubeCard.SuggestedRegion(id);
        }
        var title = KTheme.Display("Save files · " + game.DisplayTitle, 18, FontWeight.SemiBold)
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

    public void Activate() => _app.Pad.Push("gameSaveFiles", Handle);
    public void Deactivate() => _app.Pad.Pop("gameSaveFiles");
    public void Refresh() { }

    private void Back() => _app.Window.ShowSheet(new GameDetailView(_app, _game));

    // MARK: Layout

    private StackPanel _list = new();

    private void Build()
    {
        _rows.Clear();
        _list = new StackPanel { Spacing = 10, Margin = new Thickness(4, 2, 10, 4) };
        try
        {
            switch (_game.System)
            {
                case GameSystem.ps2: Cards("PS2 memory cards", Ps2Cards(), "Every PS2 game saves on these cards, so a card holds all their saves."); break;
                case GameSystem.dreamcast: Cards("Dreamcast VMUs", Vmus(), "This game's own VMUs. A card you import replaces the one here whole."); break;
                case GameSystem.gamecube: GameCube(); break;
                case GameSystem.n3ds: N3ds(); break;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Note(error.Message); }
        if (_message != null) _list.Children.Add(KTheme.Body(_message, 13, FontWeight.SemiBold).With(t => t.TextWrapping = TextWrapping.Wrap));
        _scroll.Content = _list;
        _row = Math.Clamp(_row, 0, Math.Max(0, _rows.Count - 1));
        if (_rows.Count > 0) _column = Math.Clamp(_column, 0, _rows[_row].Length - 1);
        Focus(_app.Pad.IsConnected);
    }

    private void Heading(string text) => _list.Children.Add(KTheme.Body(text, 15, FontWeight.SemiBold).With(t => t.Margin = new Thickness(0, 6, 0, 0)));

    private void Note(string text) =>
        _list.Children.Add(KTheme.Body(text, 12.5, opacity: 0.6).With(t => t.TextWrapping = TextWrapping.Wrap));

    /// A card: a name on the left, buttons on the right; each button one focus stop.
    private void Row(string name, string? detail, params (string title, string glyph, Func<Task> action)[] buttons)
    {
        var index = _rows.Count;
        var stops = new List<(FocusRing ring, Action action)>();
        var actions = UI.HStack(8);
        foreach (var (title, glyph, action) in buttons)
        {
            var label = UI.HStack(7, KTheme.Icon(glyph, 13), KTheme.Body(title, 13, FontWeight.SemiBold).With(t => t.TextWrapping = TextWrapping.NoWrap));
            var ring = new FocusRing(KTheme.GlassCard(label.Pad(13, 9, 13, 9), 13), 13, 1.04, 3);
            var column = stops.Count;
            void Run() => _ = RunAsync(action);
            ring.Tap(() => { _row = index; _column = column; Run(); });
            stops.Add((ring, Run));
            actions.Children.Add(ring);
        }
        if (stops.Count > 0) _rows.Add(stops.ToArray());
        var text = UI.VStack(2, KTheme.Body(name, 14.5, FontWeight.SemiBold).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis),
            detail != null ? KTheme.Body(detail, 12.5, opacity: 0.6) : null);
        text.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        row.Children.Add(text);
        _list.Children.Add(KTheme.GlassCard(row.Pad(14, 10, 10, 10), 16));
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        try { await action(); }
        catch (Exception error) when (error is N3dsSaves.Problem or GameCubeCard.Problem) { _message = error.Message; }
        catch (Exception error) { Log.Write("save files: " + error); _message = "That didn't work: " + error.Message; }
        finally { _busy = false; }
        Build();
    }

    /// Writing while the game runs would be lost: its emulator keeps its own copy open. A PS2 card is every PS2 game's.
    private bool Closed()
    {
        if (_app.Playing == null || (_app.Playing != _game.Id && _game.System != GameSystem.ps2)) return true;
        _app.Window.ShowToast("Close the game first: it would write over the imported save");
        return false;
    }

    private static string Relative(string path) => Path.GetRelativePath(AppPaths.Root, path).Replace(Path.DirectorySeparatorChar, '/');

    // MARK: PS2 memory cards and Dreamcast VMUs

    private static List<string> CardFiles(string folder, params string[] extensions) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Where(f => extensions.Contains(Path.GetExtension(f).TrimStart('.').ToLowerInvariant()))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList()
            : new();

    private static List<string> Ps2Cards() => CardFiles(Path.Combine(AppPaths.SystemFiles, "pcsx2", "memcards"), "ps2", "mcd", "bin");

    /// Flycast keeps each game's VMUs in a folder of its own (Saves\flycast_libretro\<game ID>), as the iPhone does.
    private List<string> Vmus() => CardFiles(Path.Combine(AppPaths.Saves, "flycast_libretro", _game.Id.ToString().ToUpperInvariant()), "bin");

    private void Cards(string heading, List<string> cards, string note)
    {
        Heading(heading);
        if (cards.Count == 0) Note("Start the game to create its memory cards.");
        foreach (var card in cards)
        {
            var size = new FileInfo(card).Length;
            Row(Path.GetFileName(card), size >= 1 << 20 ? $"{size >> 20} MB" : $"{size >> 10} KB",
                ("Export to Files", Icons.SaveState, () => ExportCardAsync(card)),
                ("Import into this card", Icons.LoadState, () => ImportCardAsync(card)));
        }
        Note(note);
    }

    private async Task ExportCardAsync(string card)
    {
        var path = await Pick.SaveAsync(_app.Window, new FilePickerSaveOptions { Title = "Export " + Path.GetFileName(card), SuggestedFileName = Path.GetFileName(card) });
        if (path == null) return;
        await Task.Run(() => File.Copy(card, path, overwrite: true));
        _message = "Saved " + Path.GetFileName(path);
    }

    /// Replaces a card with a file of the same size (a whole card), after asking; the card it replaces goes to Save history.
    private async Task ImportCardAsync(string card)
    {
        if (!Closed()) return;
        var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions { Title = "Import into " + Path.GetFileName(card) });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        var size = new FileInfo(path).Length;
        if (size == 0 || size > 128L << 20 || size != new FileInfo(card).Length)
        {
            _message = $"That file isn't a card the size of {Path.GetFileName(card)} ({new FileInfo(card).Length >> 10} KB).";
            return;
        }
        if (!await TextPrompt.ConfirmAsync(_app.Window, "Replace this game's saved data?",
                $"{Path.GetFileName(card)} is replaced by {Path.GetFileName(path)}. A copy of the card it replaces goes to Save history first.", "Replace", "Cancel")) return;
        if (!Closed()) return;
        await Task.Run(() =>
        {
            SaveVault.KeepBefore(_game, new[] { Relative(card) }, "Before importing");
            AtomicFile.Write(card, File.ReadAllBytes(path));
        });
        _message = "Save imported.";
    }

    // MARK: GameCube

    private void GameCube()
    {
        Heading("GameCube memory card");
        if (ConsoleSaves.GameId(_game) is not { Length: 6 } id) { Note("The GameCube title ID could not be read from this disc."); return; }
        var entries = GameCubeCard.Entries(id);
        if (entries.Count == 0) Note("No memory card saves for this game yet.");
        foreach (var entry in entries)
            Row(entry.Name, entry.Label, ("Export", Icons.SaveState, () => ExportGciAsync(entry, id)));
        Row("Card region", _region, ("Change", Icons.Sync, ChooseRegionAsync));
        Row("Import destination", _slot,
            (GameCubeCard.Slots[0], _slot == GameCubeCard.Slots[0] ? Icons.Check : Icons.Disc, () => { _slot = GameCubeCard.Slots[0]; return Task.CompletedTask; }),
            (GameCubeCard.Slots[1], _slot == GameCubeCard.Slots[1] ? Icons.Check : Icons.Disc, () => { _slot = GameCubeCard.Slots[1]; return Task.CompletedTask; }));
        if (_pendingGci is string pending)
            Row(Path.GetFileName(pending), $"Ready to import into {_region} · {_slot}",
                ("Import", Icons.LoadState, () => ImportGciAsync(pending, id)),
                ("Cancel", Icons.Close, () => { _pendingGci = null; return Task.CompletedTask; }));
        else Row("Import .gci from Files", $"Goes to {_region} · {_slot}", ("Choose", Icons.LoadState, () => ImportGciAsync(null, id)));
    }

    private async Task ChooseRegionAsync()
    {
        var picked = await PadList.ChooseAsync(_app.Window, "Card region", GameCubeCard.Regions, Array.IndexOf(GameCubeCard.Regions, _region));
        if (picked >= 0) _region = GameCubeCard.Regions[picked];
    }

    private async Task ExportGciAsync(GameCubeCard.Entry entry, string id)
    {
        var path = await Pick.SaveAsync(_app.Window, new FilePickerSaveOptions { Title = "Export " + entry.Name, SuggestedFileName = Path.GetFileName(entry.File) });
        if (path == null) return;
        await Task.Run(() => GameCubeCard.Export(entry, id, path));
        _message = "Saved " + Path.GetFileName(path);
    }

    private async Task ImportGciAsync(string? source, string id)
    {
        if (!Closed()) return;
        if (source == null)
        {
            var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
            {
                Title = $"A .gci save for {_game.DisplayTitle}",
                FileTypeFilter = new[] { new FilePickerFileType("GameCube save") { Patterns = new[] { "*.gci" } }, FilePickerFileTypes.All },
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not string picked) return;
            source = picked;
        }
        var (region, slot) = (_region, _slot);
        var prepared = await Task.Run(() => GameCubeCard.Prepare(source, id, region, slot));
        if (prepared.ReplacesSave)
        {
            if (!await TextPrompt.ConfirmAsync(_app.Window, "Replace this GameCube save?",
                    $"The save on {region} · {slot} is replaced. A copy of it goes to Save history first.", "Replace saved data", "Cancel")) return;
            if (!Closed()) return;
            await Task.Run(() => SaveVault.KeepBefore(_game, new[] { GameCubeCard.Unit(prepared.Existing!) }, "Before importing"));
        }
        await Task.Run(() => GameCubeCard.Install(prepared, id, prepared.ReplacesSave));
        _pendingGci = null;
        _message = "GameCube save imported.";
    }

    // MARK: Nintendo 3DS

    private void N3ds()
    {
        Heading("Nintendo 3DS save");
        if (N3dsSaves.TitleId(_game) is not ulong id) { Note("Kestrel Lab couldn't read this game's title ID."); return; }
        if (N3dsSaves.HasSave(id))
            Row("Save", null, ("Export to Files", Icons.SaveState, () => ExportN3dsAsync(id, extData: false)),
                ("Import from Files", Icons.LoadState, () => ImportN3dsAsync(id, extData: false)));
        else
            Row("No save yet. Play the game and save in it first.", null, ("Import from Files", Icons.LoadState, () => ImportN3dsAsync(id, extData: false)));
        if (N3dsSaves.ExtDataFolder(id, _game.Path) != null)
            Row("Extra data", null, ("Export extra data", Icons.SaveState, () => ExportN3dsAsync(id, extData: true)),
                ("Import extra data", Icons.LoadState, () => ImportN3dsAsync(id, extData: true)));
        if (N3dsSaves.InstalledUpdate(id) != null)
            _list.Children.Add(UI.HStack(8, KTheme.Icon(Icons.Check, 14), KTheme.Body("Update installed", 13.5, opacity: 0.7)));
        Note("A folder of save files, as Checkpoint and JKSM make on a 3DS. Some games also keep extra data (shared progress, downloads), which moves the same way. "
            + "Add an update or DLC (.cia) the same way you add a game.");
    }

    private async Task ExportN3dsAsync(ulong id, bool extData)
    {
        var folders = await Pick.FoldersAsync(_app.Window, new FolderPickerOpenOptions { Title = extData ? "Where to put the extra data folder" : "Where to put the save folder" });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not string parent) return;
        var (title, file) = (_game.DisplayTitle, _game.Path);
        var folder = await Task.Run(() => extData ? N3dsSaves.ExportExtData(id, file, title, parent) : N3dsSaves.ExportSave(id, title, parent));
        _message = "Saved " + Path.GetFileName(folder);
    }

    private async Task ImportN3dsAsync(ulong id, bool extData)
    {
        if (!Closed()) return;
        var folders = await Pick.FoldersAsync(_app.Window, new FolderPickerOpenOptions
        {
            Title = extData ? $"The extra data folder for {_game.DisplayTitle}" : $"The save folder for {_game.DisplayTitle}",
        });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not string picked) return;
        if ((extData || N3dsSaves.HasSave(id)) && !await TextPrompt.ConfirmAsync(_app.Window, "Replace this game's saved data?",
                "A copy of the save it replaces goes to Save history first.", "Replace", "Cancel")) return;
        if (!Closed()) return;
        var file = _game.Path;
        await Task.Run(() =>
        {
            SaveVault.KeepBefore(_game, N3dsSaves.Units(id, file, extData), "Before importing");
            if (extData) N3dsSaves.ImportExtData(picked, id, file);
            else N3dsSaves.ImportSave(picked, id);
        });
        _message = extData ? "Extra data imported." : "Save imported.";
    }

    // MARK: Controller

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
