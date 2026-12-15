using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game's own settings and cheats from its page, before it starts (the iPhone's Game settings). The pause menu has the
/// same ones, and those that need the game running (moving the picture, the core's own options).
public sealed class GameSettingsView : IPage
{
    private readonly AppModel _app;
    private readonly Game _game;
    private readonly GamePreferences _prefs;
    private readonly List<GameCheat> _cheats;
    private readonly StackPanel _rows = new() { Spacing = 18 };
    private readonly Border _root;
    private readonly Border _frame;
    private TextBox? _cheatName, _cheatCode;
    private bool _searching;

    public Control View => _frame;

    /// Games an emulator plays in its own window keep their settings there.
    public static bool Supports(Game game) => ExternalEmulator.For(game.System) == null && CoreCatalog.CanPlay(game.System);

    public GameSettingsView(AppModel app, Game game)
    {
        _app = app;
        _game = game;
        _prefs = GamePreferences.For(game.Id);
        _cheats = GameCheats.For(game.Id);
        var close = UI.GlassIconButton(Icons.Close, Back);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        // Above the choices, so a controller goes from one to the other.
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(KTheme.Display("Game settings", 18, FontWeight.SemiBold)
            .With(t => { t.VerticalAlignment = VerticalAlignment.Center; }));
        var name = KTheme.Body($"{game.DisplayTitle}. For this game only; they apply the next time it starts.", 13, opacity: 0.6);
        name.TextWrapping = TextWrapping.Wrap;
        name.Margin = new Thickness(0, 0, 0, 14);
        var layout = new DockPanel { Margin = new Thickness(24) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(name, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(name);
        // Room on the right for the scroll bar, so it doesn't lie over the choices.
        _rows.Margin = new Thickness(0, 0, 14, 0);
        layout.Children.Add(new ScrollViewer { Content = _rows });
        _root = new Border
        {
            CornerRadius = new CornerRadius(28), ClipToBounds = true, Width = 680, MaxHeight = 760, Margin = new Thickness(32),
            Background = new SolidColorBrush(KTheme.Graphite), BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow, Child = layout,
        };
        _frame = KTheme.Lifted(_root);
        Build();
    }

    private PadWalk? _walk;

    public void Activate()
    {
        _walk ??= new PadWalk(() => _root);
        _app.Pad.Push("gameSettings", command =>
        {
            if (command == Kestrel.Controller.PadCommand.back) Back();
            else _walk.Handle(command);
        });
        _walk.Start(_rows.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault());
    }

    public void Deactivate() { _walk?.Clear(); _app.Pad.Pop("gameSettings"); }
    public void Refresh() { }

    private void Back() => _app.Window.ShowSheet(new GameDetailView(_app, _game));

    // MARK: Rows

    private static Control Line(string title, Control control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(control, Dock.Right);
        var line = new DockPanel { MinHeight = 44, Margin = new Thickness(16, 2) };
        line.Children.Add(control);
        line.Children.Add(KTheme.Body(title, 14.5).With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; }));
        return line;
    }

    private static Control Section(string title, string? footer, List<Control> rows)
    {
        var card = new StackPanel();
        foreach (var row in rows)
        {
            if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Background = KTheme.Tint(0.08), Margin = new Thickness(16, 0, 0, 0) });
            card.Children.Add(row);
        }
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(KTheme.Body(title.ToUpperInvariant(), 12, FontWeight.SemiBold, 0.55).Pad(16, 0, 16, 0));
        stack.Children.Add(new Border { Child = card, CornerRadius = new CornerRadius(14), Background = KTheme.Tint(0.05) });
        if (footer != null) stack.Children.Add(KTheme.Body(footer, 12, opacity: 0.55).With(t => t.TextWrapping = TextWrapping.Wrap).Pad(16, 0, 16, 0));
        return stack;
    }

    /// A choice from a list; `rebuild` when other rows depend on it.
    private Control Choice<T>(string title, IReadOnlyList<(T value, string name)> choices, T current, Action<T> set, bool rebuild = false)
    {
        var at = 0;
        for (var i = 0; i < choices.Count; i++) if (EqualityComparer<T>.Default.Equals(choices[i].value, current)) at = i;
        var box = new ComboBox { ItemsSource = choices.Select(c => c.name).ToList(), SelectedIndex = at, MinWidth = 190, MaxWidth = 330 };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex < 0 || box.SelectedIndex >= choices.Count) return;
            set(choices[box.SelectedIndex].value);
            _prefs.Save(_game.Id);
            // Once the list has closed: its own row goes away with the rest.
            if (rebuild) Dispatcher.UIThread.Post(Build);
        };
        return Line(title, box);
    }

    private static ToggleSwitch Switch(bool on, Action<bool> set)
    {
        var toggle = new ToggleSwitch { IsChecked = on, OnContent = null, OffContent = null };
        toggle.IsCheckedChanged += (_, _) => set(toggle.IsChecked == true);
        return toggle;
    }

    private Control Toggle(string title, bool on, Action<bool> set) => Line(title, Switch(on, value => { set(value); _prefs.Save(_game.Id); }));

    private static (bool?, string)[] OnOffDefault(bool standard) => new (bool?, string)[] { (null, $"Default ({(standard ? "On" : "Off")})"), (true, "On"), (false, "Off") };

    private void Build()
    {
        _rows.Children.Clear();
        var system = _game.System;
        var settings = _app.Settings;

        var picture = new List<Control>
        {
            Choice("Aspect ratio", Enum.GetValues<GamePreferences.AspectMode>().OrderBy(m => m != GamePreferences.AspectMode.automatic).Where(m => m != GamePreferences.AspectMode.fill || system != GameSystem.n3ds)
                .Select(m => (m, GamePreferences.AspectTitle(m))).ToList(), _prefs.Aspect, value => _prefs.Aspect = value),
        };
        if (GamePreferences.Resolutions(_game, _prefs) is { } resolution)
        {
            var usual = GamePreferences.ProfileResolution(resolution, _prefs.ProfileFor()) ?? resolution.standard;
            picture.Add(Choice("Internal resolution", resolution.values.Select(v => (v, GamePreferences.ResolutionTitle(system, v)))
                .Prepend(("", $"Default ({GamePreferences.ResolutionTitle(system, usual)})")).ToList(), _prefs.Resolution, value => _prefs.Resolution = value));
        }
        var pcsx2 = GamePreferences.OnPcsx2(_game, _prefs);
        if (system is GameSystem.gamecube or GameSystem.wii || pcsx2) picture.Add(Toggle("Widescreen", _prefs.Widescreen, on => _prefs.Widescreen = on));
        if (pcsx2) picture.Add(Toggle("Sharper picture (no interlacing)", _prefs.NoInterlacing, on => _prefs.NoInterlacing = on));
        if (DualScreens.Supports(system))
        {
            picture.Add(Choice("Screen layout", DualScreens.Choices(system).Select(c => ((string?)c.Value, c.Title))
                .Prepend((null, $"Default ({DualScreens.Title(system, DualScreens.Default(system, settings))})")).ToList(), _prefs.ScreenLayout, value => _prefs.ScreenLayout = value));
            picture.Add(Toggle("Swap screens", _prefs.DsSwapScreens, on => _prefs.DsSwapScreens = on));
        }
        if (system == GameSystem.lynx && LynxRotation.Here(_game, _prefs))
            picture.Add(Choice("Rotate screen", LynxRotation.Values.Select(v => (v, LynxRotation.Title(v))).ToList(), LynxRotation.Of(_prefs), value => LynxRotation.Set(_prefs, value)));
        if (TexturePacks.HasPack(_game)) picture.Add(Toggle("HD textures", _prefs.HdTextures, on => _prefs.HdTextures = on));
        picture.Add(Toggle("Smooth pixels", _prefs.SmoothPixels, on => _prefs.SmoothPixels = on));
        if (ScreenEffects.Supports(system))
            picture.Add(Choice("Screen effect", ScreenEffects.ChoicesFor(system).Select(e => ((ScreenEffect?)e, e.Title()))
                .Prepend((null, $"Default ({ScreenEffects.Default(system, settings).Title()})")).ToList(), _prefs.Effect, value => _prefs.Effect = value));
        _rows.Children.Add(Section("Picture", pcsx2 ? "Widescreen and the sharper picture come from PCSX2's own patches. Not every game has them."
            : DualScreens.Supports(system) ? "Screen layout: Large top screen and side by side suit a wide window; the mouse is the stylus wherever the touch screen is. Swap screens puts the touch screen first. Both change at once from the pause menu too."
            : null, picture));

        var playing = new List<Control>();
        if (GameLanguages.For(system) is { } console)
            playing.Add(Choice("Language", console.Languages.Select(l => ((GameLanguage?)l, l.Title()))
                .Prepend((null, $"Default ({GameLanguages.Resolve(null, system, settings.GameLanguage)?.Title()})")).ToList(), _prefs.Language, value => _prefs.Language = value));
        if (GamePreferences.Resolutions(_game, _prefs) != null)
            playing.Add(Choice("Performance profile", Profiles.Select(p => ((string?)p.value, p.name))
                .Prepend((null, $"Default ({ProfileTitle(settings.PerformanceProfile)})")).ToList(), _prefs.PerformanceProfile, value => _prefs.PerformanceProfile = value, rebuild: true));
        playing.Add(Choice("Sound delay", SoundDelays.Select(d => ((int?)d.ms, d.name))
            .Prepend((null, $"Default ({SoundDelayTitle(settings.SoundLatencyMs)})")).ToList(), _prefs.SoundLatencyMs, value => _prefs.SoundLatencyMs = value));
        playing.Add(Choice("Fast-forward speed", EmulatorSession.FastForwardChoices.Select(s => ((int?)s, $"{s}×"))
            .Prepend((null, $"Default ({settings.FastForwardSpeed}×)")).ToList(), _prefs.FastForwardSpeed, value => _prefs.FastForwardSpeed = value));
        if (EmulatorSession.CanRunAhead(system, CoreChoice.For(_game, _prefs) ?? CoreCatalog.CoreName(system)))
            playing.Add(Choice("Run-ahead", new (int?, string)[]
            {
                (null, $"Default ({Frames(settings.RunAheadFrames)})"), (0, Frames(0)), (1, Frames(1)), (2, Frames(2)),
            }, _prefs.RunAhead, value => _prefs.RunAhead = value));
        if (CoreChoice.Supports(system))
            playing.Add(Choice("Core", CoreChoice.Options(system).Select(o => ((string?)o.Core, o.Name))
                .Prepend((null, $"Default ({CoreChoice.DefaultTitle(system)})")).ToList(), _prefs.Core, SetCore, rebuild: true));
        if (system is GameSystem.gamecube or GameSystem.wii or GameSystem.psp or GameSystem.n3ds)
            playing.Add(Choice("Graphics", new[] { (false, "OpenGL"), (true, "Vulkan") }, _prefs.OwnCoreOptions.GetValueOrDefault("kestrel_renderer") == "vulkan", vulkan =>
            {
                if (vulkan) _prefs.OwnCoreOptions["kestrel_renderer"] = "vulkan"; else _prefs.OwnCoreOptions.Remove("kestrel_renderer");
            }));
        _rows.Children.Add(Section("Playing", null, playing));
        AddControls();

        if (system == GameSystem.wii)
            _rows.Children.Add(Section("Wii controller", "More motion settings are in the pause menu.", new List<Control>
            {
                Choice("Controller", Enum.GetValues<WiiController>().Select(c => ((WiiController?)c, c.Title()))
                    .Prepend((null, "Suggested: " + WiiControls.Suggested(_game.MediaId).Title())).ToList(), _prefs.WiiController, value => _prefs.WiiController = value),
                Choice("MotionPlus", OnOffDefault(settings.WiiMotionPlus), _prefs.WiiMotionPlus, value => _prefs.WiiMotionPlus = value),
                Choice("Swing with the right stick", OnOffDefault(settings.WiiStickSwing), _prefs.WiiStickSwing, value => _prefs.WiiStickSwing = value),
                Choice("Motion controls", Enum.GetValues<GamePreferences.MotionSource>().Select(m => (m, GamePreferences.MotionTitle(m))).ToList(), _prefs.Motion, value => _prefs.Motion = value),
            }));

        if (system == GameSystem.n3ds)
            _rows.Children.Add(Section("Motion", "Tilt the console in the games that use it: from your controller's gyro, or a phone or app sending DSU motion.", new List<Control>
            {
                Choice("Motion controls", Enum.GetValues<GamePreferences.MotionSource>().Select(m => (m, GamePreferences.MotionTitle(m))).ToList(), _prefs.Motion, value => _prefs.Motion = value),
            }));

        if (GameCheats.Supports(system)) AddCheats();
    }

    /// Settings › Playing's choices (SettingsView), for a game's own.
    public static readonly (string value, string name)[] Profiles = { ("balanced", "Balanced"), ("quality", "Quality"), ("performance", "Performance") };
    public static readonly (int ms, string name)[] SoundDelays = { (60, "Automatic"), (40, "Low (40 ms)"), (90, "High (90 ms)"), (130, "Very high (130 ms)") };
    public static string ProfileTitle(string? profile) => Profiles.FirstOrDefault(p => p.value == profile).name ?? "Balanced";
    public static string SoundDelayTitle(int ms) => SoundDelays.FirstOrDefault(d => d.ms == ms).name ?? $"{ms} ms";

    /// The controller profile and rumble for this game (iOS GamePreferences profile and rumbleOff).
    private void AddControls()
    {
        var system = _game.System;
        var controls = _app.Controls;
        var profiles = controls.ProfilesFor(system);
        var console = controls.ConsoleProfile(system)?.Name ?? "Standard layout";
        var rows = new List<Control>
        {
            Choice("Profile", profiles.Select(p => ((string?)p.Id, p.Name)).Prepend((null, $"Use the {system.Name()} profile ({console})")).ToList(),
                controls.GameChoice(system, _game.Id)?.Id, value => _prefs.ControlProfile = value),
            Toggle("Rumble", _prefs.RumbleOff != true, on => _prefs.RumbleOff = on ? null : true),
        };
        _rows.Children.Add(Section("Controller", (_app.Settings.Rumble
            ? "Rumble shakes your controller when the game rumbles."
            : "Controller rumble is off for every game in Settings.") + " Profiles are made in Settings › Controls.", rows));
    }

    private static string Frames(int frames) => frames switch { 1 => "1 frame", 2 => "2 frames", _ => "Off" };

    private void SetCore(string? core)
    {
        _prefs.Core = core;
        // For falls back to a core that can run the game, so compare it with what was asked for.
        var wanted = CoreChoice.Requested(_game, _prefs);
        var actual = CoreChoice.For(_game, _prefs);
        _app.Window.ShowToast(wanted != null && actual != null && wanted != actual
            ? $"{CoreChoice.Name(wanted, _game.System)} can't open this game, so it will start on {CoreChoice.Name(actual, _game.System)}"
            : "Save states from the other core won't load.");
    }

    // MARK: Cheats

    /// These are found by what the running game says it is (its disc and revision, its title ID).
    private bool FindsWhilePlaying => _game.System is GameSystem.gamecube or GameSystem.wii or GameSystem.n3ds;

    /// The most cheats listed at once; a popular game has hundreds, found with the search.
    private const int CheatsShown = 60;
    private readonly StackPanel _cheatList = new();
    private string _cheatFilter = "";

    private void AddCheats()
    {
        var rows = new List<Control>();
        if (_cheatName != null && _cheatCode != null)
        {
            // Taken out of the page they were in before, when it was built again with them open.
            (_cheatName.Parent as Panel)?.Children.Clear();
            rows.Add(UI.VStack(8, _cheatName, _cheatCode).Pad(16, 12, 16, 12));
            rows.Add(Action("Add cheat", Icons.Check, AddTyped));
            rows.Add(Action("Cancel", Icons.Close, () => { _cheatName = _cheatCode = null; Build(); }));
        }
        else
        {
            if (!FindsWhilePlaying) rows.Add(Action(_searching ? "Looking for cheats…" : "Find cheats for this game", Icons.Search, () => _ = FindAsync()));
            // The other files the list has for this game (iOS: the matching files, Show more matching files).
            if (_cheatSource != null) rows.Add(KTheme.Body("Identified as " + _cheatSource, 12.5, opacity: 0.6).Pad(16, 6, 16, 6));
            foreach (var file in _cheatFiles.Take(_cheatFilesShown))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                rows.Add(Action(name == _cheatSource ? name + " · added" : name, Icons.Document, () => _ = AddCatalogFileAsync(file)));
            }
            if (_cheatFiles.Count > _cheatFilesShown) rows.Add(Action("Show more matching files", Icons.Plus, () => { _cheatFilesShown += 40; Build(); }));
            rows.Add(Action("Add from a .cht file", Icons.Folder, () => _ = AddFileAsync()));
            rows.Add(Action("Type a code", Icons.Pencil, () =>
            {
                _cheatName = new TextBox { Watermark = "Name (optional)" };
                _cheatCode = new TextBox { Watermark = "Code, one per line", AcceptsReturn = true, MinHeight = 70, FontFamily = new FontFamily("Consolas") };
                Build();
                _cheatName.Focus();
            }));
        }
        var footer = FindsWhilePlaying
            ? "To look up cheats for this game, start it and open Cheats in the pause menu. They stay off online and in RetroAchievements hardcore."
            : "Find cheats looks in the libretro database on GitHub; only the game's name is sent. It adds the best match and lists the other matching files: choose one if the first isn't your game. Cheats stay off online and in RetroAchievements hardcore. " + GameCheats.FreezeWarning;
        _rows.Children.Add(Section("Cheats", footer, rows));
        if (_cheats.Count == 0) return;
        var listed = new List<Control>();
        if (_cheats.Count > 12)
        {
            var search = new TextBox { Text = _cheatFilter, Watermark = "Search these cheats" };
            search.TextChanged += (_, _) => { _cheatFilter = search.Text ?? ""; FillCheats(); };
            listed.Add(search.Pad(12, 8, 12, 8));
        }
        else _cheatFilter = "";
        (_cheatList.Parent as Panel)?.Children.Remove(_cheatList);
        listed.Add(_cheatList);
        FillCheats();
        _rows.Children.Add(Section($"{_cheats.Count} cheat{(_cheats.Count == 1 ? "" : "s")}", null, listed));
    }

    /// The cheats that match the search, those that are on first.
    private void FillCheats()
    {
        _cheatList.Children.Clear();
        var words = _cheatFilter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = _cheats.Where(c => words.All(w => c.DisplayName.Contains(w, StringComparison.OrdinalIgnoreCase))).OrderByDescending(c => c.Enabled).ToList();
        foreach (var cheat in found.Take(CheatsShown))
        {
            // The switch comes first from above, so a controller never lands on the bin by itself.
            var bin = new Border { Child = KTheme.Icon(Icons.Trash, 14, KTheme.Tint(0.6)), Padding = new Thickness(8), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent }
                .Tap(() => { _cheats.Remove(cheat); SaveCheats(); });
            ToolTip.SetTip(bin, "Remove this cheat");
            _cheatList.Children.Add(new Border
            {
                Child = Line(cheat.DisplayName, UI.HStack(0, Switch(cheat.Enabled, on => { cheat.Enabled = on; GameCheats.Save(_game.Id, _cheats); }), bin)),
                BorderBrush = KTheme.Tint(0.08), BorderThickness = new Thickness(0, _cheatList.Children.Count > 0 ? 1 : 0, 0, 0),
            });
        }
        if (found.Count == 0 || found.Count > CheatsShown)
            _cheatList.Children.Add(KTheme.Body(found.Count == 0 ? "No cheat has that name." : $"{found.Count - CheatsShown} more. Search to find them.", 12.5, opacity: 0.55).Pad(16, 10, 16, 12));
    }

    /// As wide as the page, so a controller finds it between the choices on the right.
    private static Control Action(string title, string glyph, Action action) => new Border
    {
        Child = UI.HStack(12, KTheme.Icon(glyph, 15, new SolidColorBrush(KTheme.V)), KTheme.Body(title, 14.5).With(t => t.VerticalAlignment = VerticalAlignment.Center)).Pad(16, 0, 16, 0),
        MinHeight = 44, CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
    }.Tap(action);

    private void SaveCheats()
    {
        GameCheats.Save(_game.Id, _cheats);
        Build();
    }

    /// The catalog's files that match this game, how many are listed, and the one whose cheats were added.
    private List<string> _cheatFiles = new();
    private int _cheatFilesShown = 40;
    private string? _cheatSource;

    private async Task FindAsync()
    {
        if (_searching) return;
        _searching = true;
        Build();
        try
        {
            if (await GameCheats.FindAsync(_game, new GameCheats.Identity()) is not { } result) _app.Window.ShowToast("No cheats found for this game");
            else
            {
                var added = GameCheats.Merge(_cheats, result.cheats);
                _cheatSource = result.source;
                _app.Window.ShowToast(added == 0 ? "No new cheats" : $"Added {added} cheats from {result.source}");
            }
            _cheatFiles = await GameCheats.MatchingFilesAsync(_game);
            _cheatFilesShown = 40;
        }
        catch (Exception error) { _app.Window.ShowToast("Couldn't reach the cheat catalog"); Log.Write("cheats: " + error.Message); }
        _searching = false;
        SaveCheats();
    }

    /// One of the matching files: its cheats are added to the game's.
    private async Task AddCatalogFileAsync(string file)
    {
        if (_searching) return;
        _searching = true;
        try
        {
            var added = GameCheats.Merge(_cheats, await GameCheats.DownloadAsync(_game.System, file));
            _cheatSource = Path.GetFileNameWithoutExtension(file);
            _app.Window.ShowToast(added == 0 ? "No new cheats in that file" : $"Added {added} cheats from {_cheatSource}");
        }
        catch (Exception error) { _app.Window.ShowToast("Couldn't reach the cheat catalog"); Log.Write("cheats: " + error.Message); }
        _searching = false;
        SaveCheats();
    }

    private async Task AddFileAsync()
    {
        var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
        {
            Title = "Choose a cheat file",
            FileTypeFilter = new[] { new FilePickerFileType("Cheat files") { Patterns = new[] { "*.cht" } } },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        try
        {
            var added = GameCheats.Merge(_cheats, GameCheats.Parse(await File.ReadAllTextAsync(path), _game.System, _game.MediaId));
            _app.Window.ShowToast(added == 0 ? "No cheats this game's core can use in that file" : $"Added {added} cheats");
            SaveCheats();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _app.Window.ShowToast("Couldn't read that file"); }
    }

    private void AddTyped()
    {
        if (GameCheats.Normalize(_game.System, _cheatCode?.Text ?? "") is not string code) { _app.Window.ShowToast("That isn't a code this game's core can use"); return; }
        var name = string.IsNullOrWhiteSpace(_cheatName?.Text) ? $"Cheat {_cheats.Count + 1}" : _cheatName!.Text!.Trim();
        _cheats.Add(new GameCheat { Name = name, Code = code, Enabled = true });
        _cheatName = _cheatCode = null;
        SaveCheats();
    }
}
