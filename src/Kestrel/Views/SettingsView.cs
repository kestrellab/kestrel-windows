using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;
using Kestrel.Sync;
using Achievements = Kestrel.Emulation.Achievements;

namespace Kestrel.Views;

/// Settings, laid out as the iOS Form: grouped sections with a header and a footer, in the iOS wording where the
/// setting is the same and Windows wording where it isn't (library folders instead of imported copies).
public sealed partial class SettingsView : IPage
{
    private readonly AppModel _app;
    private readonly Border _root;
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly List<(FocusRing ring, Action action)> _focusables = new();
    private int _focus;
    private string? _detail;
    /// The page the sheet was opened on (Add games from the + button), so Back closes the sheet from there.
    private readonly string? _openedOn;

    public const string AddGamesPage = "Add files";

    /// The main page's groups, shown one at a time under a row of bubbles (like the library's console chips), so
    /// Settings isn't one long scroll. LB and RB (or [ and ]) move between them.
    private static readonly string[] Categories = { "Display", "Playing", "Library", "Controls", "Data", "About" };
    private string _category = Categories[0];
    private bool Shows(string category) => Searching || _category == category;

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    public SettingsView(AppModel app, string? page = null)
    {
        _app = app;
        _detail = _openedOn = page;
        _root = new Border
        {
            CornerRadius = new CornerRadius(28),
            ClipToBounds = true,
            Width = 720,
            Margin = new Thickness(32),
            Background = new SolidColorBrush(KTheme.Substrate),
            BorderBrush = KTheme.Rim,
            BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow,
        };
        // Cloud Sync's page follows a pass as it runs: the status line live, the page again when it starts and ends.
        var wasSyncing = _app.Syncing;
        void OnSync()
        {
            if (_detail != CloudPage && !CloudPicking) return;
            if (_app.Syncing != wasSyncing) { wasSyncing = _app.Syncing; if (!wasSyncing) _cloudRead = null; Build(); }
            else
            {
                if (_syncLine != null) _syncLine.Text = SyncLineText();
                UpdateProgress();
                UpdateCloudBar();
            }
        }
        _root.AttachedToVisualTree += (_, _) => _app.SyncChanged += OnSync;
        _root.DetachedFromVisualTree += (_, _) => _app.SyncChanged -= OnSync;
        // Settings › Library follows "Fetch all artwork again" as it runs.
        void OnArt() => Dispatcher.UIThread.Post(UpdateArtBatch);
        _root.AttachedToVisualTree += (_, _) => _app.ArtBatchChanged += OnArt;
        _root.DetachedFromVisualTree += (_, _) => _app.ArtBatchChanged -= OnArt;
        // Settings › Manuals follows "find manuals for all games" as it runs.
        void OnManuals() { if (_detail == ManualsPage) Dispatcher.UIThread.Post(UpdateManualSearch); }
        _root.AttachedToVisualTree += (_, _) => ManualSearch.Shared.Changed += OnManuals;
        _root.DetachedFromVisualTree += (_, _) => ManualSearch.Shared.Changed -= OnManuals;
        // Menu music's Preview / Stop preview follows a preview that ends by itself; leaving Settings stops it.
        void OnPreview() => Dispatcher.UIThread.Post(() => { if (_detail == null && _category == "Display" && _capturing == null) Build(); });
        _root.AttachedToVisualTree += (_, _) => _app.Audio.PreviewChanged += OnPreview;
        _root.DetachedFromVisualTree += (_, _) => { _app.Audio.PreviewChanged -= OnPreview; _app.Audio.StopPreview(); };
        Build();
    }

    private TextBlock? _syncLine;
    private ProgressBar? _progressBar;
    private TextBlock? _progressText;
    private Control? _progressRow;

    /// The bar and line under Sync now: this PC's transfer, or with Wi-Fi sync what the phone is sending.
    private void UpdateProgress()
    {
        if (_progressRow == null || _progressBar == null || _progressText == null) return;
        var own = _app.Syncing && _app.SyncFraction != null;
        var phone = Sync.WifiSyncServer.CurrentPhoneProgress;
        _progressRow.IsVisible = own || phone != null;
        _progressBar.IsVisible = own;
        if (own) _progressBar.Value = _app.SyncFraction!.Value * 100;
        _progressText.Text = own ? _app.SyncStatus ?? "" : phone ?? "";
    }

    private Control ProgressRow()
    {
        _progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6, MinHeight = 6 };
        _progressText = KTheme.Body("", 13, opacity: 0.65).With(t => t.TextWrapping = TextWrapping.Wrap);
        _progressRow = new StackPanel { Spacing = 6, Margin = new Thickness(16, 10), Children = { _progressBar, _progressText } };
        UpdateProgress();
        return _progressRow;
    }

    private string SyncLineText() =>
        _app.Syncing ? (_app.SyncFraction is double f ? $"{f:P0}" : _app.SyncStatus ?? "Syncing…")
        : _app.SyncProblem != null ? "Needs attention"
        : _app.LastSync is DateTime last ? "Synced " + last.ToString("t")
        : "Sync now";

    private void Build()
    {
        _focusables.Clear();
        // The sheet's own ground, edge and glow follow a theme picked while it is open.
        _root.Background = new SolidColorBrush(KTheme.Substrate);
        _root.BorderBrush = KTheme.Rim;
        if (_frame != null)
        {
            _frame.BoxShadow = KTheme.SheetShadow;
            _frame.Background = new SolidColorBrush(KTheme.Substrate);
        }
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var title = KTheme.Display(DetailSystem is GameSystem shown ? shown.Name() : CoreSystem is GameSystem cores ? cores.Name() + " cores" : After(_detail, CrashReportPrefix) != null ? "Crash report" : After(_detail, HelpPrefix) != null ? HelpPage : CloudTitle ?? _detail ?? "Settings", 17, FontWeight.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.VerticalAlignment = VerticalAlignment.Center;
        var atTop = _detail == null || _detail == _openedOn;
        var done = KTheme.Body(atTop ? "Done" : "Back", 15, FontWeight.SemiBold).With(t => { t.Foreground = new SolidColorBrush(KTheme.V); t.TextWrapping = TextWrapping.NoWrap; });
        var doneButton = new Border { Child = done, Padding = new Thickness(16, 14), HorizontalAlignment = atTop ? HorizontalAlignment.Right : HorizontalAlignment.Left }
            .Tap(GoBack);
        var bar = new Grid { Height = 52 };
        bar.Children.Add(title);
        bar.Children.Add(doneButton);
        grid.Children.Add(bar);

        var form = new StackPanel { Spacing = 22, Margin = new Thickness(20, 8, 20, 28) };
        if (_detail == null)
        {
            form.Children.Add(SearchBox());
            if (!Searching) form.Children.Add(CategoryChips());
        }
        if (_detail == "Open-source licenses") BuildLicenses(form);
        else if (_detail == CloudPage) BuildCloudSync(form);
        else if (_detail == CloudFromPage) BuildCloudFrom(form);
        else if (_detail == CloudToPage) BuildCloudTo(form);
        else if (CloudFromSystem is string from) BuildCloudFromConsole(form, from);
        else if (CloudToSystem is string to) BuildCloudToConsole(form, to);
        else if (_detail == AddGamesPage) BuildAddGames(form);
        else if (_detail == GameFilesPage) BuildGameFiles(form);
        else if (_detail == CrashReportsPage) BuildCrashReports(form);
        else if (After(_detail, CrashReportPrefix) != null) BuildCrashReport(form);
        else if (_detail == CommunityPage) BuildCommunityServers(form);
        else if (_detail == OnlineGuidePage) BuildOnlineGuide(form);
        else if (_detail == HomeDesignPage) BuildHomeDesign(form);
        else if (_detail == SkinsPage) BuildSkins(form);
        else if (_detail == ControlsPage) BuildControls(form);
        else if (_detail == SystemFilesPage) BuildSystemFiles(form);
        else if (_detail == ManualsPage) BuildManuals(form);
        else if (_detail == ImportSavesPage) BuildImportSaves(form);
        else if (_detail == AchievementsPage) BuildAchievements(form);
        else if (_detail == HelpPage) BuildHelp(form);
        else if (_detail == ReportProblemPage) BuildReportProblem(form);
        else if (After(_detail, HelpPrefix) != null) BuildHelpArticle(form);
        else if (DetailSystem is GameSystem system) BuildConsoleControls(form, system);
        else if (CoreSystem is GameSystem coreSystem) BuildCoreDefault(form, coreSystem);
        else BuildMain(form);
        if (_detail == null && Searching) FilterSettings(form);
        _scroll.Content = form;
        // The scroll view moves from the old page's grid to the new one; a control can only have one parent.
        (_scroll.Parent as Panel)?.Children.Remove(_scroll);
        Grid.SetRow(_scroll, 1);
        grid.Children.Add(_scroll);
        if (CloudPicking)
        {
            var cloudBar = CloudBar();
            Grid.SetRow(cloudBar, 2);
            grid.Children.Add(cloudBar);
        }
        _root.Child = grid;
        _focus = Math.Clamp(_focus, 0, Math.Max(0, _focusables.Count - 1));
        UpdateFocus(scroll: false);
    }

    private void ChooseKidPin(Action then) => _app.Window.ShowSheet(new PinView(_app, choosing: true, pin =>
    {
        _app.Settings.KidPin = KidMode.Hash(pin);
        _app.Settings.Save();
        _app.Window.CloseSheet();
        then();
    }));

    private void TurnOnKidMode()
    {
        if (_app.Settings.KidPin == null) { ChooseKidPin(() => _app.SetKidMode(true)); return; }
        _app.Window.CloseSheet();
        _app.SetKidMode(true);
    }

    // MARK: Main page

    private void BuildMain(StackPanel form)
    {
        var settings = _app.Settings;

        var layout = new ComboBox { ItemsSource = new[] { "Library", "Console grid" }, SelectedIndex = _app.UsesGrid ? 1 : 0, MinWidth = 140 };
        layout.SelectionChanged += (_, _) =>
        {
            var grid = layout.SelectedIndex == 1;
            if (layout.SelectedIndex >= 0 && grid != _app.UsesGrid) _app.SetLayout(grid ? AppSettings.LayoutMode.grid : AppSettings.LayoutMode.touch);
        };
        var hideNames = new ToggleSwitch { IsChecked = settings.HideGameNames, OnContent = null, OffContent = null };
        hideNames.IsCheckedChanged += (_, _) =>
        {
            settings.HideGameNames = hideNames.IsChecked == true;
            settings.Save();
            _app.Window.ShowHome();
        };
        var tvMode = new ToggleSwitch { IsChecked = settings.TvMode, OnContent = null, OffContent = null };
        tvMode.IsCheckedChanged += (_, _) => { if ((tvMode.IsChecked == true) != settings.TvMode) _app.SetTvMode(tvMode.IsChecked == true); };
        var artModes = new[] { ("automatic", "Automatic"), ("box", "Box art"), ("wide", "Wide art"), ("tall", "Tall art") };
        var pageArt = new ComboBox { ItemsSource = artModes.Select(m => m.Item2).ToArray(), MinWidth = 140,
            SelectedIndex = Math.Max(0, Array.FindIndex(artModes, m => m.Item1 == settings.DetailArtMode)) };
        pageArt.SelectionChanged += (_, _) =>
        {
            if (pageArt.SelectedIndex < 0) return;
            settings.DetailArt = artModes[pageArt.SelectedIndex].Item1;
            settings.DetailWideArt = settings.DetailArt == "wide";
            settings.Save();
            if (settings.DetailArt != "box") _app.FetchCovers();
        };
        if (Shows("Display")) form.Children.Add(Section(null,
            "Home layout: Library is Jump back in above your games; Console grid is a tab for each console with big tiles. A controller, the mouse and the keyboard work in both. Home design has the colour theme, the game tiles and Jump back in, with a preview of your home screen before you apply them. Game page artwork: the cover, the wide art or the tall art that leads a game's page; Automatic shows the wide art when the game has a full wide picture and the box art when it doesn't. A game can choose its own in its Artwork menu. Hiding names shows covers only. TV mode fills the screen and draws everything larger, for playing from the sofa; with a controller, choosing a text box opens an on-screen keyboard in either mode.",
            Row("TV mode", tvMode, () => tvMode.IsChecked = !(tvMode.IsChecked == true), Icons.Controller),
            Row("Home layout", layout, () => _app.CycleLayout()),
            Row("Home design", Chevron(KTheme.Palette.Label()), () => { _detail = HomeDesignPage; _focus = 0; Build(); }, Icons.StarFill),
            Row("Game page artwork", pageArt, () => pageArt.SelectedIndex = (pageArt.SelectedIndex + 1) % artModes.Length),
            Row("Hide game names in the grid", hideNames, () => hideNames.IsChecked = !(hideNames.IsChecked == true))));
        if (Shows("Display")) BuildAppIcon(form);

        // Each picker's sample picture shows its effect as it changes (iOS: the preview above the effect lists).
        // "Show game picture" (iOS ScreenEffectPreview): the newest save state's picture of the game played last in
        // each group instead of the sample.
        var handheldGame = EffectGamePicture(ScreenEffects.Handhelds);
        var tvGame = EffectGamePicture(ScreenEffects.TvConsoles);
        var (handheldPreview, handheldOverlay) = _effectGamePicture && handheldGame is { } hg
            ? EffectPreview("Handhelds", hg.picture, hg.picture.PixelSize.Width, hg.picture.PixelSize.Height, hg.system, settings.HandheldEffect)
            : EffectPreview("Handhelds", "EffectSampleHandheld.png", 160, 144, GameSystem.gba, settings.HandheldEffect);
        var (tvPreview, tvOverlay) = _effectGamePicture && tvGame is { } tg
            ? EffectPreview("TV consoles", tg.picture, tg.picture.PixelSize.Width, tg.picture.PixelSize.Height, tg.system, settings.TvEffect)
            : EffectPreview("TV consoles", "EffectSampleTV.png", 256, 224, GameSystem.snes, settings.TvEffect);
        // Each group's own choices (Game Boy green and Soft LCD for handhelds, Arcade CRT for TV consoles).
        ComboBox EffectPicker(Func<ScreenEffect> get, Action<ScreenEffect> set, ScreenEffectOverlay overlay, HashSet<GameSystem> group)
        {
            var choices = ScreenEffects.ChoicesFor(group);
            var picker = new ComboBox { ItemsSource = choices.Select(e => e.Title()).ToArray(), SelectedIndex = Math.Max(0, Array.IndexOf(choices, get())), MinWidth = 140 };
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedIndex < 0 || choices[picker.SelectedIndex] == get()) return;
                set(choices[picker.SelectedIndex]);
                overlay.Effect = choices[picker.SelectedIndex];
                settings.Save();
            };
            return picker;
        }
        var handheldEffect = EffectPicker(() => settings.HandheldEffect, e => settings.HandheldEffect = e, handheldOverlay, ScreenEffects.Handhelds);
        var tvEffect = EffectPicker(() => settings.TvEffect, e => settings.TvEffect = e, tvOverlay, ScreenEffects.TvConsoles);
        // Every game that doesn't choose its own shape in Game settings.
        var aspects = new[] { GamePreferences.AspectMode.original, GamePreferences.AspectMode.standard, GamePreferences.AspectMode.wide, GamePreferences.AspectMode.fill };
        var aspectPicker = new ComboBox
        {
            ItemsSource = aspects.Select(GamePreferences.AspectTitle).ToArray(),
            SelectedIndex = Math.Max(0, Array.IndexOf(aspects, settings.DefaultAspect)), MinWidth = 160,
        };
        aspectPicker.SelectionChanged += (_, _) =>
        {
            if (aspectPicker.SelectedIndex < 0) return;
            settings.DefaultAspect = aspects[aspectPicker.SelectedIndex];
            settings.Save();
        };
        var previews = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(16, 14), Children = { handheldPreview, tvPreview },
        };
        var tracks = Enum.GetValues<MenuTrack>();
        // Kestrel Lab's tracks, then the player's own songs.
        var songs = UserMusic.All();
        var ownSong = songs.FindIndex(song => song.Choice == settings.MenuTrack);
        var trackCount = tracks.Length + songs.Count;
        string TrackSummary(int index) => index < tracks.Length ? tracks[Math.Max(0, index)].Summary() : "Your own song.";
        var track = new ComboBox { ItemsSource = tracks.Select(t => t.Title()).Concat(songs.Select(song => song.Name)).ToArray(), MinWidth = 140, MaxWidth = 260,
            SelectedIndex = ownSong >= 0 ? tracks.Length + ownSong : Math.Max(0, Array.IndexOf(tracks, Enum.TryParse<MenuTrack>(settings.MenuTrack, out var savedTrack) ? savedTrack : MenuTrack.glass)) };
        var trackNote = KTheme.Body(TrackSummary(track.SelectedIndex), 13).With(t => t.Opacity = 0.6);
        track.SelectionChanged += (_, _) =>
        {
            var index = Math.Max(0, track.SelectedIndex);
            settings.MenuTrack = index < tracks.Length ? tracks[index].ToString() : songs[index - tracks.Length].Choice;
            settings.Save();
            trackNote.Text = TrackSummary(index);
            _app.Audio.SetTrack(settings.MenuTrack);
            if (settings.MusicLevel <= 0) _app.Window.ShowToast("Turn the music up in the quick menu to hear it");
        };
        var musicRows = new List<Control>
        {
            Row("Track", track, () => track.SelectedIndex = (track.SelectedIndex + 1) % trackCount, Icons.Music),
            trackNote.Pad(16, 0, 16, 8),
        };
        if (songs.Count < UserMusic.Limit) musicRows.Add(Row("Add a song of your own…", null, () => _ = AddSongAsync(), Icons.Plus));
        // Each song of the player's own: Preview (its first 20 seconds, even with the music level at nothing), Rename
        // and Remove (iOS MenuMusicSettingsView's row, play button and context menu).
        foreach (var song in songs)
        {
            var previewing = _app.Audio.Previewing == song.Id;
            musicRows.Add(Row(previewing ? $"Stop preview of {song.Name}" : $"Preview {song.Name}", null, () => _app.Audio.TogglePreview(song), previewing ? Icons.Close : Icons.Play));
            musicRows.Add(Row($"Rename {song.Name}…", null, () => _ = RenameSongAsync(song), Icons.Pencil));
            musicRows.Add(Row($"Remove {song.Name}", null, () => RemoveSong(song), Icons.Trash));
        }
        if (Shows("Display")) form.Children.Add(Section("Menu music",
            $"Music for the menus: Kestrel Lab's own, or up to {UserMusic.Limit} of your songs (MP3, M4A, WAV, WMA or FLAC), copied into the data folder, so each keeps working if the original moves. Preview plays a song's first 20 seconds, even with the music turned down. It's quiet while a game plays. The level is in the quick menu.",
            musicRows.ToArray()));
        if (Shows("Display")) form.Children.Add(Section("Screen effects",
            "How the picture of older consoles looks: an LCD grid like a handheld's screen, a CRT like a tube TV, or scanlines. The pictures above show each choice. A game can choose its own effect and picture shape in Game settings while it's paused. Later consoles draw at high resolution and aren't offered one. Bezels: a PNG frame around the picture, from your own files in the Bezels folder, named after a game or its console.",
            previews,
            (handheldGame != null || tvGame != null)
                ? Row(_effectGamePicture ? "Show sample picture" : "Show game picture", null, () => { _effectGamePicture = !_effectGamePicture; Build(); }, Icons.Photo)
                : KTheme.Body("Play a game and save its state to preview the effects on its own picture.", 12, opacity: 0.55).With(t => t.TextWrapping = TextWrapping.Wrap).Pad(16, 8, 16, 8),
            Row("Handhelds (Game Boy, DS, PSP…)", handheldEffect, () => handheldEffect.SelectedIndex = (handheldEffect.SelectedIndex + 1) % handheldEffect.ItemCount),
            Row("TV consoles (NES to PlayStation)", tvEffect, () => tvEffect.SelectedIndex = (tvEffect.SelectedIndex + 1) % tvEffect.ItemCount),
            Row("Picture shape for all games", aspectPicker, () => aspectPicker.SelectedIndex = (aspectPicker.SelectedIndex + 1) % aspects.Length),
            Row("Open the Bezels folder", KTheme.Icon(Icons.Folder, 14), () => { Directory.CreateDirectory(BezelPanel.Folder); OpenFolder(BezelPanel.Folder); })));

        // The DS's and 3DS's two screens (the iPhone's DS and 3DS landscape pickers).
        ComboBox LayoutPicker(GameSystem system, Func<string> get, Action<string> set)
        {
            var choices = DualScreens.Choices(system);
            var picker = new ComboBox { ItemsSource = choices.Select(c => c.Title).ToArray(), MinWidth = 160,
                SelectedIndex = Math.Max(0, Array.FindIndex(choices, c => c.Value == get())) };
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedIndex < 0) return;
                set(choices[picker.SelectedIndex].Value);
                settings.Save();
            };
            return picker;
        }
        var dsLayout = LayoutPicker(GameSystem.nds, () => settings.DsScreenLayout, value => settings.DsScreenLayout = value);
        var n3dsLayout = LayoutPicker(GameSystem.n3ds, () => settings.N3dsScreenLayout, value => settings.N3dsScreenLayout = value);
        if (Shows("Display")) form.Children.Add(Section("DS and 3DS screens",
            "How the two screens are arranged: stacked one above the other, the top screen large with the touch screen beside it, both side by side at the same size, or (3DS) the touch screen at the top right of the large top screen. The wide ones suit a wide monitor. The mouse is the stylus wherever the touch screen is. A game can choose its own layout, and swap its screens, in Game settings or the pause menu.",
            Row("DS", dsLayout, () => dsLayout.SelectedIndex = (dsLayout.SelectedIndex + 1) % dsLayout.ItemCount),
            Row("3DS", n3dsLayout, () => n3dsLayout.SelectedIndex = (n3dsLayout.SelectedIndex + 1) % n3dsLayout.ItemCount)));
        if (Shows("Display")) form.Children.Add(Section(null,
            "Your own Delta skins (.deltaskin and .manicskin files): a frame round the game, chosen for each console. Add them here, with Add files, or by dropping them on the window.",
            Row(SkinsPage, Chevron(SkinSummary()), () => { _detail = SkinsPage; _focus = 0; Build(); }, Icons.Photo)));

        var covers = new ToggleSwitch { IsChecked = settings.FetchCovers, OnContent = null, OffContent = null };
        covers.IsCheckedChanged += (_, _) =>
        {
            settings.FetchCovers = covers.IsChecked == true;
            settings.Save();
            if (settings.FetchCovers) _app.FetchCovers();
        };
        var languages = Enum.GetValues<GameLanguage>();
        var language = new ComboBox
        {
            ItemsSource = new[] { "Automatic" }.Concat(languages.Select(l => l.Title())).ToArray(),
            SelectedIndex = settings.GameLanguage is { } chosen ? Array.IndexOf(languages, chosen) + 1 : 0, MinWidth = 160,
        };
        language.SelectionChanged += (_, _) =>
        {
            if (language.SelectedIndex < 0) return;
            settings.GameLanguage = language.SelectedIndex == 0 ? null : languages[language.SelectedIndex - 1];
            settings.Save();
        };
        var fps = new ToggleSwitch { IsChecked = settings.ShowFrameRate, OnContent = null, OffContent = null };
        fps.IsCheckedChanged += (_, _) => { settings.ShowFrameRate = fps.IsChecked == true; settings.Save(); };
        var glow = new ToggleSwitch { IsChecked = settings.AmbientGlow, OnContent = null, OffContent = null };
        glow.IsCheckedChanged += (_, _) => { settings.AmbientGlow = glow.IsChecked == true; settings.Save(); };
        var smooth = new ToggleSwitch { IsChecked = settings.FollowDisplay, OnContent = null, OffContent = null };
        smooth.IsCheckedChanged += (_, _) => { settings.FollowDisplay = smooth.IsChecked == true; settings.Save(); };
        var clock = new ToggleSwitch { IsChecked = settings.ShowClock, OnContent = null, OffContent = null };
        var profiles = new[] { ("balanced", "Balanced"), ("quality", "Quality"), ("performance", "Performance") };
        var profile = new ComboBox { ItemsSource = profiles.Select(p => p.Item2).ToArray(), MinWidth = 160,
            SelectedIndex = Math.Max(0, Array.FindIndex(profiles, p => p.Item1 == settings.PerformanceProfile)) };
        profile.SelectionChanged += (_, _) =>
        {
            if (profile.SelectedIndex < 0) return;
            settings.PerformanceProfile = profiles[profile.SelectedIndex].Item1;
            settings.Save();
        };
        var aheads = new[] { (0, "Off"), (1, "1 frame"), (2, "2 frames") };
        var runAhead = new ComboBox { ItemsSource = aheads.Select(a => a.Item2).ToArray(), MinWidth = 160,
            SelectedIndex = Math.Clamp(settings.RunAheadFrames, 0, 2) };
        runAhead.SelectionChanged += (_, _) =>
        {
            if (runAhead.SelectedIndex < 0) return;
            settings.RunAheadFrames = aheads[runAhead.SelectedIndex].Item1;
            settings.Save();
        };
        var speeds = Emulation.EmulatorSession.FastForwardChoices;
        var fastSpeed = new ComboBox { ItemsSource = speeds.Select(x => $"{x}x").ToArray(), MinWidth = 160,
            SelectedIndex = Math.Max(0, Array.IndexOf(speeds, settings.FastForwardSpeed)) };
        fastSpeed.SelectionChanged += (_, _) =>
        {
            if (fastSpeed.SelectedIndex < 0) return;
            settings.FastForwardSpeed = speeds[fastSpeed.SelectedIndex];
            settings.Save();
        };
        var latencies = new[] { (60, "Automatic"), (40, "Low (40 ms)"), (90, "High (90 ms)"), (130, "Very high (130 ms)") };
        var latency = new ComboBox { ItemsSource = latencies.Select(l => l.Item2).ToArray(), MinWidth = 160,
            SelectedIndex = Math.Max(0, Array.FindIndex(latencies, l => l.Item1 == settings.SoundLatencyMs)) };
        latency.SelectionChanged += (_, _) =>
        {
            if (latency.SelectedIndex < 0) return;
            settings.SoundLatencyMs = latencies[latency.SelectedIndex].Item1;
            settings.Save();
        };
        clock.IsCheckedChanged += (_, _) => { settings.ShowClock = clock.IsChecked == true; settings.Save(); };
        var windowed = new ToggleSwitch { IsChecked = settings.WindowedGames, OnContent = null, OffContent = null };
        windowed.IsCheckedChanged += (_, _) => { settings.WindowedGames = windowed.IsChecked == true; settings.Save(); };
        if (Shows("Playing")) form.Children.Add(Section("Playing",
            "Play in a window opens games in a window instead of full screen; F11 switches while playing. Game language is the console language games are told to use (DS, GameCube, Wii, Wii U, Switch, 3DS, PSP, PS Vita, PS3, Dreamcast, Saturn, Neo Geo Pocket, WonderSwan); games that include it switch to it, others keep their own. Automatic follows Windows' display language. A game can choose its own in Game settings. Performance profile: for 3D consoles with a resolution choice (N64, Dreamcast, GameCube, Wii, PS2, PSP, 3DS), Quality renders one step sharper and Performance at the console's own resolution; a game's own Resolution in Game settings wins, and a game can have its own profile and sound delay there. Run-ahead shows the game a frame or two ahead, so a button press shows sooner (2D consoles, PlayStation and DS; it steps down by itself if a game is too heavy for it). Sound delay: raise it if sound crackles; lower it for sound that follows the buttons sooner (from the next game started). Smooth frame pacing shows frames at even intervals, for smoother scrolling on 120 Hz, 144 Hz and variable refresh rate monitors (from the next game started).",
            Row("Game language", language, () => language.SelectedIndex = (language.SelectedIndex + 1) % (languages.Length + 1)),
            Row("Performance profile", profile, () => profile.SelectedIndex = (profile.SelectedIndex + 1) % profiles.Length),
            Row("Run-ahead", runAhead, () => runAhead.SelectedIndex = (runAhead.SelectedIndex + 1) % aheads.Length),
            Row("Fast-forward speed", fastSpeed, () => fastSpeed.SelectedIndex = (fastSpeed.SelectedIndex + 1) % speeds.Length),
            Row("Sound delay", latency, () => latency.SelectedIndex = (latency.SelectedIndex + 1) % latencies.Length),
            Row("Play in a window", windowed, () => windowed.IsChecked = !(windowed.IsChecked == true)),
            Row("Smooth frame pacing", smooth, () => smooth.IsChecked = !(smooth.IsChecked == true)),
            Row("Show the frame rate while playing", fps, () => fps.IsChecked = !(fps.IsChecked == true)),
            Row("Show the time while playing", clock, () => clock.IsChecked = !(clock.IsChecked == true)),
            Row("Ambient glow beside the picture", glow, () => glow.IsChecked = !(glow.IsChecked == true))));

        // Recordings (F9, or Record in the pause menu).
        if (Shows("Playing"))
        {
            var videos = string.IsNullOrWhiteSpace(settings.RecordingFolder) ? null : settings.RecordingFolder;
            var rows = new List<Control>
            {
                Row("Save recordings in", Chevron(videos == null ? "Kestrel Lab's data folder" : ShortFolder(videos)), ChooseRecordingFolder, Icons.Video),
                Row("Open the recordings folder", KTheme.Icon(Icons.Folder, 14), () =>
                {
                    try { OpenFolder(videos == null ? AppPaths.Recordings : AppPaths.Ensure(videos)); }
                    catch (Exception) { _app.Window.ShowToast("That folder can't be opened. Is its drive connected?"); }
                }),
            };
            if (videos != null) rows.Add(Row("Use Kestrel Lab's data folder again", null, () => { settings.RecordingFolder = null; settings.Save(); Build(); }));
            form.Children.Add(Section("Recordings",
                "Press F9 while playing, or choose Record in the pause menu, to record a game's picture and sound as a video; the same again stops it. A minute takes roughly 60 to 150 MB, and it stops by itself, keeping the video, when the drive is almost full. Games that open in their own emulator (Xbox 360, PS3, Switch, Wii U, Vita) aren't recorded.",
                rows.ToArray()));
        }

        // Discord: the game being played shows on the player's Discord profile (title, console, time played; never file names).
        if (Shows("Playing") && Emulation.DiscordPresence.Available)
        {
            var discord = new ToggleSwitch { IsChecked = settings.DiscordPresence, OnContent = null, OffContent = null };
            discord.IsCheckedChanged += (_, _) =>
            {
                settings.DiscordPresence = discord.IsChecked == true;
                settings.Save();
                var playing = _app.Playing is Guid id ? _app.Library.Games.FirstOrDefault(g => g.Id == id) : null;
                if (!settings.DiscordPresence) Emulation.DiscordPresence.Stopped();
                else if (playing != null) Emulation.DiscordPresence.Playing(playing);
            };
            form.Children.Add(Section("Discord",
                "Shows \"Playing Kestrel Lab\" with the game's title, its console and how long you've played on your Discord profile, while Discord is open on this PC. File names are never sent.",
                Row("Show what I'm playing on Discord", discord, () => discord.IsChecked = !(discord.IsChecked == true), Icons.Sparkle)));
        }

        var coreSystems = Emulation.CoreChoice.Systems;
        // Online: nothing here reaches Nintendo or Sony.
        if (Shows("Playing"))
        {
            var onlineRows = new List<Control>();
            if (Netplay.LobbyClient.Available)
            {
                onlineRows.Add(Row("Join a friend's game…", Chevron(""), () => _ = JoinOnlineAsync(), Icons.Wifi));
                var name = new TextBox { Text = settings.NetplayName, MinWidth = 190, MaxLength = 40, Watermark = "Your name" };
                name.LostFocus += (_, _) =>
                {
                    var text = name.Text?.Trim() ?? "";
                    if (text.Length == 0 || text == settings.NetplayName) return;
                    settings.NetplayName = text;
                    settings.Save();
                };
                onlineRows.Add(Row("Your name online", name, () => name.Focus()));
            }
            var communityOn = Emulation.OnlinePlay.Current.NoticeAccepted ? Enum.GetValues<Emulation.OnlinePlay.Console>().Count(Emulation.OnlinePlay.EnabledForAll) : 0;
            onlineRows.Add(Row("Community servers: DS, Wii, PSP, Dreamcast, GameCube and Switch", Chevron(communityOn == 0 ? "Off" : $"{communityOn} on"),
                () => { _detail = CommunityPage; _focus = 0; Build(); }, Icons.Wifi));
            onlineRows.Add(Row(OnlineGuidePage, Chevron(""), () => OpenGuide("friend"), Icons.Info));
            form.Children.Add(Section("Online",
                (Netplay.LobbyClient.Available ? "Kestrel netplay: in a game, pause and choose Play online to get a code; a friend with their own copy of the game chooses Join a friend's game and enters it. Up to 4 players, for NES, SNES, Mega Drive, Game Boy, GBA, PlayStation, DS and the other consoles run-ahead works on, and for Nintendo 64, Saturn, GameCube and Arcade. Players connect directly, or through Kestrel Lab's relay when a router won't allow that; no port forwarding. A joiner's own saves are never touched. " : "")
                + "DS, Wii, PSP, Dreamcast, GameCube and Switch games can use their own online or wireless modes through servers run by volunteers.",
                onlineRows.ToArray()));
        }

        if (Shows("Playing") && coreSystems.Count > 0) form.Children.Add(Section("Emulator cores",
            "Consoles with more than one engine. Games use the console's choice unless they choose their own in Game settings › Core, while paused. Save states made on one core don't load on another.",
            coreSystems.Select(system => Row(system.Name(), Chevron(Emulation.CoreChoice.DefaultTitle(system)),
                () => { _detail = CoresPrefix + system.RawValue(); _focus = 0; Build(); }, Icons.Controller)).ToArray()));
        var grouped = new ToggleSwitch { IsChecked = settings.GroupVersions, OnContent = null, OffContent = null };
        grouped.IsCheckedChanged += (_, _) => { settings.GroupVersions = grouped.IsChecked == true; settings.Save(); _app.Library.NotifyChanged(); };
        if (Shows("Library")) form.Children.Add(Section(null,
            "A game you have from several regions or in several revisions is shown once; its page switches between them. Each keeps its own saves.",
            Row("Group versions of a game", grouped, () => grouped.IsChecked = !(grouped.IsChecked == true))));

        var taskbar = new ToggleSwitch { IsChecked = settings.TaskbarRecent, OnContent = null, OffContent = null };
        taskbar.IsCheckedChanged += (_, _) => { settings.TaskbarRecent = taskbar.IsChecked == true; settings.Save(); JumpList.Update(settings, _app.Library); };
        if (Shows("Library")) form.Children.Add(Section(null,
            "Right-click Kestrel Lab's taskbar button for the games you played last.",
            Row("Recent games in the taskbar menu", taskbar, () => taskbar.IsChecked = !(taskbar.IsChecked == true))));

        // Fetch all artwork again: its progress with Stop while it runs, and what it did after.
        _artLine = KTheme.Body("", 13, opacity: 0.7).With(t => t.TextWrapping = TextWrapping.Wrap);
        _artBar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, MinHeight = 6 };
        var artStatus = UI.VStack(6, _artBar, _artLine).Pad(16, 10, 16, 12);
        _artRunning = _app.ArtBatchRunning;
        Control artAgain = _app.ArtBatchRunning
            ? Row("Stop", null, _app.StopArtBatch, Icons.Close)
            : Row("Fetch all artwork again", null, () => { _app.FetchAllArtAgain(); Build(); }, Icons.Sync);
        if (Shows("Library")) form.Children.Add(Section("Box art",
            "Covers are looked up by the game's name in the libretro-thumbnails collection on GitHub, and wide, portrait and banner art on SteamGridDB; only the name is sent. Your own picture wins: put a PNG or JPG with the same name beside the game, or in the Covers folder in the data folder. Fetching again keeps artwork you picked yourself; a game's Artwork menu can reset it to automatic.",
            Row("Find box art online", covers, () => covers.IsChecked = !(covers.IsChecked == true)),
            Row("Fetch box art now", null, () => _app.FetchCovers(now: true), Icons.Photo),
            artAgain, artStatus,
            Row("Open the Covers folder", KTheme.Icon(Icons.Folder, 14), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CoverArt.Folder) { UseShellExecute = true }))));
        UpdateArtBatch();

        var resume = new ToggleSwitch { IsChecked = settings.ResumeGames, OnContent = null, OffContent = null };
        resume.IsCheckedChanged += (_, _) => { settings.ResumeGames = resume.IsChecked == true; settings.Save(); };
        var autoLabel = Chevron(AppSettings.AutoSaveLabel(settings.AutoSaveSeconds));
        if (Shows("Playing")) form.Children.Add(Section("Saves",
            "While you play, the game is saved by itself; the newest of these are kept for each game, beside your own saves in Load state. Big saves (GameCube, Wii, PS2) stop at 1 GB a game. Resume where you left off saves a game as you exit it and goes on from its newest save when it starts; Undo load in the pause menu starts it fresh. RetroAchievements hardcore doesn't load saves.",
            Row("Resume where you left off", resume, () => resume.IsChecked = !(resume.IsChecked == true), Icons.History),
            Row("Automatic saves", autoLabel, () =>
            {
                var choices = AppSettings.AutoSaveChoices;
                settings.AutoSaveSeconds = choices[(Array.IndexOf(choices, settings.AutoSaveSeconds) + 1) % choices.Length];
                settings.Save();
                Build();
            }, Icons.Clock),
            Row("Automatic saves kept", Chevron(settings.AutoSavesKept.ToString()), () =>
            {
                var choices = AppSettings.AutoSavesKeptChoices;
                settings.AutoSavesKept = choices[(Array.IndexOf(choices, settings.AutoSavesKept) + 1) % choices.Length];
                settings.Save();
                Build();
            }, Icons.SaveState)));
        if (Shows("Playing")) form.Children.Add(Section(null,
            "A copy of a game's own save is kept each time you close it, so you can go back to an earlier one from the game's page. This is how many are kept for each game; ones you name are always kept.",
            Row("Save history", Chevron(settings.SaveVersionsKept > 0 ? settings.SaveVersionsKept.ToString() : "Off"), () =>
            {
                var choices = AppSettings.SaveVersionsKeptChoices;
                settings.SaveVersionsKept = choices[(Array.IndexOf(choices, settings.SaveVersionsKept) + 1) % choices.Length];
                settings.Save();
                Build();
            }, Icons.History)));

        if (Shows("Library"))
        {
        var folderRows = new List<Control>();
        foreach (var folder in settings.LibraryFolders.ToList())
        {
            var remove = KTheme.Body("Remove", 13, FontWeight.SemiBold).With(t => { t.Foreground = new SolidColorBrush(KTheme.Rose); t.TextWrapping = TextWrapping.NoWrap; });
            folderRows.Add(Row(folder, remove, () =>
            {
                settings.LibraryFolders.Remove(folder);
                settings.Save();
                _app.Library.Games.RemoveAll(game => game.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
                _app.Library.NotifyChanged();
                Build();
            }, Icons.Folder));
        }
        folderRows.Add(Row("Add files", Chevron(""), () => { _detail = AddGamesPage; _focus = 0; Build(); }, Icons.Tray));
        folderRows.Add(Row("Look for new games", null, () => _ = _app.RescanAsync(report: true), Icons.Sync));
        folderRows.Add(Row(_verifyAll != null ? $"Verifying games… {_verifyDone} of {_verifyTotal} · Cancel" : "Verify games", Chevron(""), () =>
        {
            if (_verifyAll != null) { _verifyAll.Cancel(); return; }
            _ = VerifyAllAsync();
        }, Icons.Check));
        form.Children.Add(Section("Library",
            "Kestrel Lab plays games where they are and never copies them. It looks for new games in these folders each time it opens.",
            folderRows.ToArray()));
        }

        if (Shows("Library"))
        {
            var kiosk = new ToggleSwitch { IsChecked = settings.KidKiosk, OnContent = null, OffContent = null };
            kiosk.IsCheckedChanged += (_, _) => { settings.KidKiosk = kiosk.IsChecked == true; settings.Save(); };
            var kidRows = new List<Control>
            {
                Row("Turn on kid mode", Chevron(""), TurnOnKidMode, Icons.Key),
                Row("Games shown", Chevron(KidMode.GamesTitle(settings, _app.Library)), () =>
                {
                    var choices = new[] { "", KidMode.Favorites }.Concat(_app.Library.Collections.Select(c => c.Id.ToString())).ToList();
                    settings.KidGames = choices[(choices.IndexOf(settings.KidGames) + 1) % choices.Count];
                    settings.Save();
                    Build();
                }, Icons.List),
                Row("Full screen, and stays open", kiosk, () => kiosk.IsChecked = !(kiosk.IsChecked == true)),
            };
            if (settings.KidPin != null) kidRows.Add(Row("Change the PIN", Chevron(""), () => ChooseKidPin(() => _app.Window.ShowToast("The PIN is changed")), Icons.Key));
            form.Children.Add(Section("Kid mode",
                "For handing the PC to a child: games can be played, and Settings, adding and removing games, cheats and online play ask for a PIN or are off. The PIN turns kid mode off. Full screen, and stays open: closing Kestrel Lab asks for the PIN too; Windows itself isn't locked, so Alt+Tab and the Windows key still work. Forgot the PIN? Close Kestrel Lab and set \"KidMode\" to false in settings.json in the data folder.",
                kidRows.ToArray()));
        }

        if (Shows("Controls")) form.Children.Add(Section(null, "What each controller button and keyboard key does, for each console.",
            Row("Controls", Chevron(""), () => { _detail = ControlsPage; _focus = 0; Build(); }, Icons.Controller)));

        if (Shows("Data")) form.Children.Add(Section(null, null,
            Row("Cloud Sync", Chevron(settings.SyncFolder != null ? "Folder" : settings.EffectiveSyncFolder != null ? "iCloud Drive" : "Off"), () => { _detail = "Cloud Sync"; _focus = 0; Build(); }, Icons.Cloud)));

        if (Shows("Playing") && Achievements.Available) form.Children.Add(Section(null, "Earn achievements in your games with your own RetroAchievements account.",
            Row("RetroAchievements", Chevron(Achievements.CurrentAccount?.DisplayName ?? (Achievements.SigningIn ? "Signing in…" : "Not signed in")),
                () => { _detail = AchievementsPage; _focus = 0; Build(); }, Icons.StarFill)));

        if (Shows("Library")) form.Children.Add(Section(null, "Find game manuals online, from ScreenScraper.",
            Row("Manuals", Chevron(ScreenScraper.IsReady ? "Ready" : "Not set up"), () => { _detail = ManualsPage; _focus = 0; Build(); }, Icons.Document)));

        if (Shows("Data")) form.Children.Add(Section(null, "Keys, BIOS and firmware from your own consoles. Most games don't need them.",
            Row("System files", Chevron(SystemFile.All.Count(f => f.Installed.Count > 0) is var n && n > 0 ? $"{n} added" : ""), () => { _detail = SystemFilesPage; _focus = 0; Build(); }, Icons.Key)));

        if (Shows("Data")) form.Children.Add(Section(null,
            "Where Kestrel Lab keeps your saves, save states, settings and system files. Changing it moves them there. Your games stay where they are.",
            Row("Data folder", Chevron(ShortPath(AppPaths.Root)), () => _ = ChooseDataFolder(), Icons.Drive),
            Row("Show data folder", Chevron(""), () => OpenFolder(AppPaths.Root), Icons.Folder)));

        var withStates = new ToggleSwitch { IsChecked = settings.BackupIncludesStates, OnContent = null, OffContent = null };
        withStates.IsCheckedChanged += (_, _) => { settings.BackupIncludesStates = withStates.IsChecked == true; settings.Save(); };
        if (Shows("Data")) form.Children.Add(Section("Save backup",
            "One ZIP file with the saves of every game and console, Switch included. Games, BIOS, firmware and keys are never in it. It restores on another PC or on your iPhone (game saves; console memory cards stay on PCs). Restoring replaces the same saves here; your current saves are backed up first, as \"Before restore\". Save states can make the file much larger.",
            Row("Include save states", withStates, () => withStates.IsChecked = !(withStates.IsChecked == true)),
            Row(_backingUp ? "Backing up…" : "Back up all saves", null, () => _ = BackUpAsync(), Icons.Tray),
            Row("Restore from a backup…", null, () => _ = RestoreBackupAsync(), Icons.Folder),
            Row("Show backups", Chevron(SaveBackup.Existing().Count is var n && n > 0 ? $"{n}" : ""), () => OpenFolder(SaveBackup.Folder), Icons.Folder)));
        if (Shows("Data")) form.Children.Add(Section(null,
            "Saves made by other emulators (RetroArch, Dolphin, PPSSPP, DuckStation, melonDS, Citra, Ryujinx and others), from files, a folder or a .zip.",
            Row(ImportSavesPage, Chevron(""), () => { _detail = ImportSavesPage; _focus = 0; Build(); }, Icons.Tray)));

        var padKind = _app.Pad.IsConnected ? _app.Pad.Kind : PadKind.xbox;
        if (Shows("Controls")) form.Children.Add(Section("Controller",
            _app.Pad.IsConnected ? $"{_app.Pad.Name}, read as a {padKind.Title()}." : "No controller connected; shown for an Xbox controller.",
            Labeled("Move", "D-pad or left stick"), Labeled("Open", padKind.Name(PadAction.confirm)), Labeled("Back", padKind.Name(PadAction.back)),
            Labeled("Favorite", padKind.Name(PadAction.favorite)), Labeled("Game options", padKind.Name(PadAction.secondary)),
            Labeled("Switch tab", padKind.Has(PadAction.tabs) ? padKind.Name(PadAction.tabs) : "Not on this controller"),
            Labeled("Quick menu", padKind.Name(PadAction.menu)), Labeled("Pause a game", $"Hold {padKind.Name(PadAction.menu)}, or Home")));
        var rumble = new ToggleSwitch { IsChecked = settings.Rumble, OnContent = null, OffContent = null };
        var strength = new Slider { Minimum = 0.1, Maximum = 1, Value = Math.Clamp(settings.RumbleStrength, 0.1, 1), Width = 180, IsEnabled = settings.Rumble };
        rumble.IsCheckedChanged += (_, _) => { settings.Rumble = rumble.IsChecked == true; strength.IsEnabled = settings.Rumble; settings.Save(); _app.ApplyPlaySettings(); };
        strength.ValueChanged += (_, _) => { settings.RumbleStrength = Math.Round(strength.Value, 2); settings.Save(); _app.ApplyPlaySettings(); };
        if (Shows("Controls")) form.Children.Add(Section("Rumble",
            "Games that rumble (Nintendo 64, PlayStation, GameCube, Wii, Dreamcast, Switch and others) shake your controller. Strength scales every motor. A game can turn it off in its Game settings › Controller.",
            Row("Controller rumble", rumble, () => rumble.IsChecked = !(rumble.IsChecked == true)),
            Row("Strength", strength, () => { })));

        // Wii motion: each Wii game turns it on in its pause card (Game settings > Motion controls).
        var combo = new ComboBox { ItemsSource = AppSettings.RecenterCombos, SelectedIndex = Math.Max(0, Array.IndexOf(AppSettings.RecenterCombos, settings.RecenterCombo)), MinWidth = 140 };
        combo.SelectionChanged += (_, _) => { settings.RecenterCombo = AppSettings.RecenterCombos[Math.Max(0, combo.SelectedIndex)]; settings.Save(); _app.ApplyMotionSettings(); };
        var recenterKey = new ComboBox { ItemsSource = AppSettings.RecenterKeys, SelectedIndex = Math.Max(0, Array.IndexOf(AppSettings.RecenterKeys, settings.RecenterKey)), MinWidth = 140 };
        recenterKey.SelectionChanged += (_, _) => { settings.RecenterKey = AppSettings.RecenterKeys[Math.Max(0, recenterKey.SelectedIndex)]; settings.Save(); };
        var dsu = new TextBox { Text = $"{settings.DsuHost}:{settings.DsuPort}", MinWidth = 170 };
        dsu.LostFocus += (_, _) =>
        {
            var text = dsu.Text?.Trim() ?? "";
            var colon = text.LastIndexOf(':');
            var host = colon > 0 ? text[..colon] : text;
            var port = colon > 0 && int.TryParse(text[(colon + 1)..], out var dsuPort) && dsuPort is > 0 and < 65536 ? dsuPort : 26760;
            if (host.Length == 0) host = "127.0.0.1";
            settings.DsuHost = host;
            settings.DsuPort = port;
            settings.Save();
            dsu.Text = $"{host}:{port}";
            _app.ApplyMotionSettings();
        };
        var motionPlus = new ToggleSwitch { IsChecked = settings.WiiMotionPlus, OnContent = null, OffContent = null };
        motionPlus.IsCheckedChanged += (_, _) => { settings.WiiMotionPlus = motionPlus.IsChecked == true; settings.Save(); };
        var stickSwing = new ToggleSwitch { IsChecked = settings.WiiStickSwing, OnContent = null, OffContent = null };
        stickSwing.IsCheckedChanged += (_, _) => { settings.WiiStickSwing = stickSwing.IsChecked == true; settings.Save(); };
        // Phones as controllers (PhonePadServer): a QR code to open the touch controller in a phone's browser, or the
        // Kestrel Lab iPhone app's controller mode, which finds this PC by itself.
        var phones = new ToggleSwitch { IsChecked = settings.PhoneControllers, OnContent = null, OffContent = null };
        phones.IsCheckedChanged += (_, _) =>
        {
            settings.PhoneControllers = phones.IsChecked == true;
            settings.Save();
            if (settings.PhoneControllers && Controller.PhonePadServer.Start(_app.Pad) == null)
                _app.Window.ShowToast("Couldn't start: another program is using port " + Controller.PhonePadServer.Port);
            if (!settings.PhoneControllers) Controller.PhonePadServer.Stop();
            Build();
        };
        var phoneRows = new List<Control> { Row("Let phones join as controllers", phones, () => phones.IsChecked = !(phones.IsChecked == true), Icons.Controller) };
        if (Controller.PhonePadServer.Running is { } padServer)
        {
            phoneRows.Add(Labeled("Code", padServer.Code));
            if (padServer.Link is string link)
            {
                phoneRows.Add(Labeled("Address", link.Split('?')[0]));
                try
                {
                    var png = new QRCoder.PngByteQRCode(QRCoder.QRCodeGenerator.GenerateQrCode(link, QRCoder.QRCodeGenerator.ECCLevel.M)).GetGraphic(8);
                    phoneRows.Add(new Border
                    {
                        Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(16, 6, 16, 10),
                        Child = new Image { Source = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(png)), Width = 200, Height = 200 },
                    });
                }
                catch (Exception error) { Log.Write("qr: " + error.Message); }
            }
            else phoneRows.Add(KTheme.Body("This PC isn't on a home network right now.", 13, opacity: 0.7).Pad(16, 4, 16, 8));
        }
        if (Shows("Controls")) form.Children.Add(Section("Phones as controllers",
            "Play with your phone as a controller, up to four phones. Scan the code with your phone's camera to open a touch controller in its browser, or in the Kestrel Lab iPhone app choose Use as a controller: it finds this PC by itself. Either asks for the code shown here, which is new each time this is turned on. The phone and this PC must be on the same home network; the first time, Windows may ask to let Kestrel Lab use the network: allow it on private networks.",
            phoneRows.ToArray()));
        if (Shows("Controls")) form.Children.Add(Section("Wii controllers",
            "Each Wii game starts with the controller it suits (Remote and Nunchuk, a sideways Remote, or a Classic Controller); choose another, or a real Wii Remote, in its pause card: Game settings › Wii controller. These are the defaults for every Wii game; a game can choose its own there.",
            Row("MotionPlus on the Remote", motionPlus, () => motionPlus.IsChecked = !(motionPlus.IsChecked == true)),
            Row("Swing the Remote with the right stick", stickSwing, () => stickSwing.IsChecked = !(stickSwing.IsChecked == true))));
        if (Shows("Controls")) form.Children.Add(Section("Wii motion",
            "Tilt, shake, swing and aim in Wii games with a controller's gyro (DualSense, DualShock 4, Switch Pro, Joy-Con) or a DSU server (a phone app, DS4Windows, BetterJoy). Turn it on per game in its pause card: Game settings › Motion controls. To recenter, point at the middle of the screen and press Recenter.",
            Row("Recenter on the controller", combo, () => combo.SelectedIndex = (combo.SelectedIndex + 1) % AppSettings.RecenterCombos.Length),
            Row("Recenter on the keyboard", recenterKey, () => recenterKey.SelectedIndex = (recenterKey.SelectedIndex + 1) % AppSettings.RecenterKeys.Length),
            Row("DSU server", dsu, () => dsu.Focus())));

        if (Shows("Controls")) form.Children.Add(Section("Keyboard", "Player 1 can also play on the keyboard.",
            Labeled("Move", "Arrow keys"), Labeled("Open", "Return or Space"), Labeled("Back", "Escape"),
            Labeled("Switch tab", "[ and ]"), Labeled("Quick menu", "M"),
            Labeled("In a game", "Arrows, Z = B, X = A, A = Y, S = X, Q / W = L / R, Return = Start, Right Shift = Select"),
            Labeled("Pause a game", "Escape")));

        var updates = new ToggleSwitch { IsChecked = settings.CheckForUpdates, OnContent = null, OffContent = null };
        updates.IsCheckedChanged += (_, _) =>
        {
            settings.CheckForUpdates = updates.IsChecked == true;
            settings.Save();
            if (settings.CheckForUpdates) _ = _app.CheckForUpdatesAsync(quiet: true);
        };
        // Help and feedback (the iPhone's ContactDeveloperSection): an email with the details a reply needs, which the
        // player reviews and sends themselves; their logs can go with it by hand.
        if (Shows("About")) form.Children.Add(Section(null, "Answers to common questions, in groups and with a search: adding games, system files, slow games and crashes, 3DS, Vita and Wii U, saves, controllers, online play and reporting.",
            Row(HelpPage, Chevron(""), () => OpenHelp(), Icons.Info)));
        var helpRows = new List<Control>
        {
            Row("Send feedback", Chevron(""), () => Open(DeveloperContact.MailTo(false, _app)), Icons.Sparkle),
            Row("Report a problem", Chevron(""), () => OpenReportProblem(), Icons.Info),
            Row("Copy the details", Chevron(""), () => { _ = _app.Window.Clipboard?.SetTextAsync(DeveloperContact.Details(_app)); ShowCopied(); }, Icons.Document),
            Row(CrashReportsPage, Chevron(Emulation.CrashReports.All().Count is var kept && kept > 0 ? kept.ToString() : "None"), () => { _detail = CrashReportsPage; _focus = 0; Build(); }, Icons.Info),
            Row("Open the Logs folder", KTheme.Icon(Icons.Folder, 14), () => OpenFolder(AppPaths.Logs)),
        };
        // touchHLE (old iPhone games) keeps its own log; it's added to crash reports and problem reports for its games.
        if (File.Exists(Emulation.CrashReports.TouchHleLogFile))
        {
            helpRows.Add(Row("Open the touchHLE log", KTheme.Icon(Icons.Document, 14), () => Open(Emulation.CrashReports.TouchHleLogFile)));
            helpRows.Add(Row("Copy the touchHLE log", Chevron(""), () => { _ = _app.Window.Clipboard?.SetTextAsync(ProblemReportMail.TouchHleLog() ?? ""); ShowCopied(); }, Icons.Document));
        }
        if (Shows("About")) form.Children.Add(Section("Help and feedback",
            "Send feedback opens an email to the developer in your mail program with your Kestrel Lab version, Windows version, language, controllers and how many games each console has: no game titles, file names or account details. Report a problem asks for the console, game and error and attaches the recent log. Nothing is sent until you send it.",
            helpRows.ToArray()));

        if (Shows("About")) form.Children.Add(Section("About",
            "The update check asks this project's GitHub releases for the newest build and sends nothing else. Update now downloads it, closes Kestrel Lab, puts the new version in place of this one and opens it again; games, saves and settings stay. Kestrel Lab plays games you own. It is free software under the GNU GPL, version 3, based on Texel, and never charges. Its PokeDaisy core: " + Emulation.PokeDaisy.Attribution + ".",
            Labeled("Version", AppVersion.Full),
            Labeled("Archives", Archives.FormatsText),
            Row("Check for updates when Kestrel Lab opens", updates, () => updates.IsChecked = !(updates.IsChecked == true), Icons.Sync),
            UpdateCheck.Available is { } release
                ? Row(_app.Updating ? $"Updating to build {release.Build}…" : $"Update now to build {release.Build}", Chevron(""), () => _ = _app.InstallUpdateAsync(release), Icons.Tray)
                : Row("Check now", Chevron(""), () => _ = AfterwardsRebuild(_app.CheckForUpdatesAsync(quiet: false)), Icons.Sync),
            Row("What's New", Chevron(AppVersion.Display), () => _app.Window.ShowSheet(new WhatsNewView(_app)), Icons.StarFill),
            Row("Welcome tour", Chevron(""), () => _app.Window.ShowSheet(new OnboardingView(_app)), Icons.Sparkle),
            Row("Open-source licenses", Chevron(""), () => { _detail = "Open-source licenses"; _focus = 0; Build(); }, Icons.Document),
            Row("Source code", Chevron("GitHub"), () => Open("https://github.com/kestrellab/kestrel-windows"), Icons.Code)));
    }

    private static System.Threading.CancellationTokenSource? _verifyAll;
    private static int _verifyDone, _verifyTotal;

    /// Checks every game file against No-Intro and Redump in the background, then says how many matched.
    private async System.Threading.Tasks.Task VerifyAllAsync()
    {
        var games = _app.Library.Games.Where(g => GameVerification.Covers(g.System)).ToList();
        if (games.Count == 0) { _app.Window.ShowToast("None of your games can be checked yet"); return; }
        _verifyAll = new System.Threading.CancellationTokenSource();
        _verifyDone = 0;
        _verifyTotal = games.Count;
        var shown = DateTime.MinValue;
        Build();
        var progress = new Progress<(int done, int total)>(p =>
        {
            _verifyDone = p.done;
            _verifyTotal = p.total;
            if (DateTime.UtcNow - shown < TimeSpan.FromSeconds(1)) return;
            shown = DateTime.UtcNow;
            Build();
        });
        var cancelled = false;
        try { await GameVerification.VerifyAllAsync(games, progress, _verifyAll.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        catch (Exception error) { Log.Write("verify all: " + error.Message); }
        _verifyAll = null;
        var results = games.Select(GameVerification.For).ToList();
        int matched = results.Count(r => r?.Status == VerifyStatus.verified), unlisted = results.Count(r => r?.Status == VerifyStatus.notInDatabase);
        _app.Window.ShowToast((cancelled ? "Stopped. " : "") + $"{matched} verified, {unlisted} not in the databases, {games.Count - matched - unlisted} couldn't be checked");
        Build();
        if (!cancelled)
        {
            try { await _app.OfferMovesAsync(games.Where(g => GameVerification.For(g)?.Status == VerifyStatus.notInDatabase).ToList()); }
            catch (Exception error) { Log.Write("move games: " + error.Message); }
        }
    }

    /// A folder for a row: its drive and last name ("D:\\…\\Clips").
    private static string ShortFolder(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\'));
        return folder.Length <= 34 || name.Length == 0 ? folder : Path.GetPathRoot(folder) + "\u2026\\" + name;
    }

    private async void ChooseRecordingFolder()
    {
        var folders = await Pick.FoldersAsync(_app.Window, new FolderPickerOpenOptions { Title = "Choose where recordings are saved" });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not string picked) return;
        _app.Settings.RecordingFolder = picked;
        _app.Settings.Save();
        Build();
    }

    private async System.Threading.Tasks.Task ChooseDataFolder()
    {
        var folders = await Pick.FoldersAsync(_app.Window, new FolderPickerOpenOptions { Title = "Choose where Kestrel Lab keeps its data" });
        var picked = folders.FirstOrDefault()?.TryGetLocalPath();
        if (picked == null) return;
        _app.Settings.Save();
        _app.Library.Save();
        var target = AppPaths.DataFolderFor(picked);
        string message;
        var adopted = false;
        try { message = await System.Threading.Tasks.Task.Run(() => AppPaths.MoveTo(target, out adopted)); }
        catch (Exception error)
        {
            Log.Write("data folder: " + error);
            message = "Couldn't move your data: " + error.Message;
        }
        if (adopted)
        {
            // Start again on the data found there.
            SingleInstance.Release();
            if (Environment.ProcessPath is string exe) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
            (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            return;
        }
        SingleInstance.Follow();
        // Write this session's library and settings to the folder now in use.
        _app.Settings.Save();
        _app.Library.Save();
        _app.Window.ShowToast(message);
        Build();
    }

    /// "E:\Games\Kestrel Lab" stays whole; a long path keeps its drive and last two folders.
    private static string ShortPath(string path)
    {
        var parts = path.TrimEnd('\\').Split('\\');
        return parts.Length <= 4 ? path : $"{parts[0]}\\…\\{parts[^2]}\\{parts[^1]}";
    }

    // MARK: Add games

    public const string SystemFilesPage = "System files";
    public const string ManualsPage = "Manuals";
    public const string AchievementsPage = "RetroAchievements";

    /// Settings › RetroAchievements (the iPhone's RetroAchievements settings): sign in with the player's own account
    /// (the password goes to retroachievements.org once and is never kept; the token is, encrypted for this Windows user),
    /// the account's points, sign out, and hardcore.
    private void BuildAchievements(StackPanel form)
    {
        var account = Achievements.CurrentAccount;
        if (account == null)
        {
            TextBox Field(string watermark, bool secret) => new TextBox { Watermark = watermark, MinWidth = 220, PasswordChar = secret ? '•' : '\0' };
            var user = Field("Username", false);
            var password = Field("Password", true);
            async System.Threading.Tasks.Task SignIn()
            {
                var name = (user.Text ?? "").Trim();
                if (name.Length == 0 || string.IsNullOrEmpty(password.Text)) { _app.Window.ShowToast("Type your RetroAchievements username and password"); return; }
                _app.Window.ShowToast("Signing in…");
                var problem = await Achievements.SignInAsync(name, password.Text ?? "");
                password.Text = "";
                _app.Window.ShowToast(problem ?? $"Signed in as {Achievements.CurrentAccount?.DisplayName ?? name}");
                Build();
            }
            password.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = SignIn(); };
            form.Children.Add(Section("Your account",
                "Sign in with your own free account from retroachievements.org. Your password is sent to RetroAchievements once to sign in and isn't kept; the sign-in it gives back stays on this PC, encrypted for your Windows user. Achievements start from the next game you open.",
                Row("Username", user, () => user.Focus()),
                Row("Password", password, () => password.Focus()),
                Row(Achievements.SigningIn ? "Signing in…" : "Sign in", null, () => _ = SignIn(), Icons.Key),
                Row("Create an account", Chevron("retroachievements.org"), () => Open("https://retroachievements.org/createaccount.php"), Icons.Info)));
        }
        else
        {
            form.Children.Add(Section("Your account", null,
                Labeled("Signed in as", account.DisplayName),
                Labeled("Points", $"{account.SoftcorePoints:N0} softcore · {account.HardcorePoints:N0} hardcore"),
                Row("Your profile", Chevron("retroachievements.org"), () => Open("https://retroachievements.org/user/" + Uri.EscapeDataString(account.User)), Icons.Info),
                Row("Sign out", null, () => { Achievements.SignOut(); _app.Window.ShowToast("Signed out of RetroAchievements"); Build(); }, Icons.Close)));
        }

        var hardcore = new ToggleSwitch { IsChecked = Achievements.IsHardcore, OnContent = null, OffContent = null };
        hardcore.IsCheckedChanged += (_, _) =>
        {
            var on = hardcore.IsChecked == true;
            if (on == Achievements.IsHardcore) return;
            Achievements.SetHardcore(on);
            if (on && _app.Playing != null) _app.Window.ShowToast("Hardcore is on: the game you're playing starts again");
        };
        form.Children.Add(Section("Hardcore",
            "Hardcore unlocks count double on your profile. While it's on, save states can be saved but not loaded, and rewind and cheats are off in games RetroAchievements knows. Turning it on during a game starts that game again.",
            Row("Hardcore mode", hardcore, () => hardcore.IsChecked = !(hardcore.IsChecked == true), Icons.StarFill)));

        var badges = new ToggleSwitch { IsChecked = _app.Settings.ShowChallengeBadges, OnContent = null, OffContent = null };
        badges.IsCheckedChanged += (_, _) => { _app.Settings.ShowChallengeBadges = badges.IsChecked == true; _app.Settings.Save(); };
        form.Children.Add(Section(null,
            "Badges for achievements the game is tracking right now, shown at the top of the screen until you earn or fail them.",
            Row("Show challenge badges", badges, () => badges.IsChecked = !(badges.IsChecked == true), Icons.StarFill)));

        form.Children.Add(Section("Consoles",
            $"RetroAchievements has sets for games on {Achievements.SupportedSystems.Count} of the consoles here: " + string.Join(", ", Achievements.SupportedSystems.Select(s => s.Name())) + ". Arcade games are checked by their MAME set name. The PC-hosted emulators (Xbox 360, PS3, Wii U, Vita and others) have none."));
    }

    private TextBlock? _artLine;
    private ProgressBar? _artBar;
    private bool _artRunning;

    private void UpdateArtBatch()
    {
        if (_artLine == null || _artBar == null) return;
        _artBar.IsVisible = _app.ArtBatchRunning;
        _artBar.Value = _app.ArtBatchTotal > 0 ? (double)_app.ArtBatchDone / _app.ArtBatchTotal : 0;
        _artLine.Text = _app.ArtBatchRunning ? $"Looking for artwork · {_app.ArtBatchDone} of {_app.ArtBatchTotal}" : _app.ArtBatchReport ?? "";
        _artLine.IsVisible = _artLine.Text.Length > 0;
        // Started or finished: the row turns into Stop, or back.
        if (_artRunning != _app.ArtBatchRunning) { _artRunning = _app.ArtBatchRunning; if (_detail == null && Shows("Library")) Build(); }
    }

    private TextBlock? _manualLine;
    private ProgressBar? _manualBar;

    /// Settings › Manuals (iOS ManualSettingsView): whether online search is ready, finding every game's manual with
    /// progress, the player's optional ScreenScraper account, and the developer login for a build without one.
    private void BuildManuals(StackPanel form)
    {
        var search = ManualSearch.Shared;
        // Your manuals (the iPhone's overview): how many games have one, the files in the folder, and the folder.
        var library = _app.Library.Games.ToList();
        var matched = library.Count(g => Manuals.Find(g) != null);
        form.Children.Add(Section("Your manuals",
            "Put manuals in the Manuals folder of Kestrel Lab's data folder: PDF files, CBZ archives of scanned pages, or pictures. Each goes with the game whose name it matches (\"Super Mario 64 (USA).pdf\" goes with Super Mario 64). A game's page can choose any file instead. Open a manual from the game's page or from the pause menu while playing; PDFs open in Kestrel Lab's reader, at the page you were on.",
            Labeled("Games with a manual", $"{matched} of {library.Count}"),
            Labeled("Files in the folder", $"{Manuals.FileCount()}"),
            Row("Open the Manuals folder", KTheme.Icon(Icons.Folder, 14), () => OpenFolder(Manuals.Folder), Icons.Folder)));

        // Get all missing manuals (the iPhone's ManualBatchSheet): the consoles to look up, roughly how much space it may
        // take, then the run with Stop.
        var games = ManualSearch.Candidates(_app.Library.Games);
        var chosen = games.Where(g => !_manualSkipped.Contains(g.System)).ToList();
        _manualLine = KTheme.Body("", 13, opacity: 0.7).With(t => t.TextWrapping = TextWrapping.Wrap);
        _manualBar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, MinHeight = 6 };
        var status = UI.VStack(6, _manualBar, _manualLine).Pad(16, 10, 16, 12);
        var searchRows = new List<Control> { Row("Online search", Chevron(ScreenScraper.IsReady ? "Ready" : "Not set up"), () => { }, Icons.Document) };
        if (search.IsRunning) searchRows.Add(Row("Stop", null, search.Cancel, Icons.Close));
        else if (games.Count == 0)
            searchRows.Add(Labeled("Get all missing manuals", "Every game has a manual or was looked up"));
        else
        {
            foreach (var group in games.GroupBy(g => g.System).OrderBy(g => g.Key.Name(), StringComparer.CurrentCultureIgnoreCase))
            {
                var system = group.Key;
                var on = new ToggleSwitch { IsChecked = !_manualSkipped.Contains(system), OnContent = null, OffContent = null };
                on.IsCheckedChanged += (_, _) =>
                {
                    if (on.IsChecked == true) _manualSkipped.Remove(system); else _manualSkipped.Add(system);
                    Build();
                };
                var count = group.Count();
                searchRows.Add(Row($"{system.Name()} · {count} game{(count == 1 ? "" : "s")}", on, () => on.IsChecked = !(on.IsChecked == true)));
            }
            searchRows.Add(Row($"Look up {chosen.Count} game{(chosen.Count == 1 ? "" : "s")}", null, () =>
            {
                if (!ScreenScraper.IsReady || chosen.Count == 0) return;
                _ = search.RunAsync(chosen);
                Build();
            }, Icons.Search));
        }
        searchRows.Add(status);
        form.Children.Add(Section("Get all missing manuals",
            ScreenScraper.IsReady
                ? (games.Count > 0 && !search.IsRunning ? ManualEstimate(chosen.Count) + " " : "")
                  + "Looks up each game without a manual on ScreenScraper by its console, file name, size and checksum, and nothing else. One game at a time, within ScreenScraper's daily allowance; games it has no manual for aren't asked again for 30 days. A game's page also has Find manual online."
                : "This copy of Kestrel Lab was built without the ScreenScraper developer login. Add one below to search online.",
            searchRows.ToArray()));
        UpdateManualSearch();

        // Downloaded from ScreenScraper: the space they take, and removing them (the player's own manuals stay).
        var downloaded = Manuals.DownloadedBytes();
        form.Children.Add(Section("Downloaded from ScreenScraper",
            "Manuals fetched from ScreenScraper are kept in Manuals › Downloaded. Removing them never touches manuals you added yourself, and they can be fetched again later.",
            Labeled("Downloaded manuals use", Game.FormatBytes(downloaded)),
            Row("Remove downloaded manuals", null, async () =>
            {
                if (downloaded == 0 || search.IsRunning) return;
                if (!await TextPrompt.ConfirmAsync(_app.Window, "Remove downloaded manuals?",
                        "Removes the manuals fetched from ScreenScraper from this PC. Manuals you added yourself stay. You can fetch them again later.",
                        "Remove downloaded manuals", "Cancel")) return;
                var removed = await Task.Run(() => Manuals.RemoveDownloaded());
                _app.Window.ShowToast(removed == 1 ? "Removed 1 downloaded manual" : $"Removed {removed} downloaded manuals");
                Build();
            }, Icons.Trash)));

        var auto = new ToggleSwitch { IsChecked = _app.Settings.AutoDownloadManuals, OnContent = null, OffContent = null };
        auto.IsCheckedChanged += (_, _) => { _app.Settings.AutoDownloadManuals = auto.IsChecked == true; _app.Settings.Save(); };
        form.Children.Add(Section(null,
            "When a game is added, look up its manual online by itself, one game at a time, never while you're playing.",
            Row("Download manuals automatically", auto, () => auto.IsChecked = !(auto.IsChecked == true), Icons.Tray)));

        TextBox Field(string watermark, string text, bool secret) => new TextBox { Watermark = watermark, Text = text, MinWidth = 220, PasswordChar = secret ? '•' : '\0' };
        var account = ScreenScraper.Account;
        var user = Field("Username", account?.User ?? "", false);
        var password = Field("Password", account?.Password ?? "", true);
        form.Children.Add(Section("ScreenScraper account (optional)",
            "Manual search works without an account. Your own free account from screenscraper.fr gives you your own daily allowance, so searches keep working when the shared one runs out. The login stays on this PC, encrypted for your Windows user.",
            Row("Username", user, () => user.Focus()),
            Row("Password", password, () => password.Focus()),
            Row(account != null ? "Save login (saved)" : "Save login", null, () =>
            {
                var login = new ScreenScraper.Login((user.Text ?? "").Trim(), password.Text ?? "");
                ScreenScraper.SaveAccount(login.IsComplete ? login : null);
                _app.Window.ShowToast(login.IsComplete ? "Login saved" : "Login removed");
                Build();
            }, Icons.Key)));

        if (ScreenScraper.BundledDeveloper == null)
        {
            var developer = ScreenScraper.Developer;
            var id = Field("Developer ID", developer?.User ?? "", false);
            var secret = Field("Developer password", developer?.Password ?? "", true);
            form.Children.Add(Section("Developer login",
                "ScreenScraper's API needs the developer login it gives a program's developer. Official builds include it.",
                Row("Developer ID", id, () => id.Focus()),
                Row("Developer password", secret, () => secret.Focus()),
                Row("Save developer login", null, () =>
                {
                    var login = new ScreenScraper.Login((id.Text ?? "").Trim(), secret.Text ?? "");
                    ScreenScraper.SaveDeveloper(login.IsComplete ? login : null);
                    Build();
                }, Icons.Key)));
        }
    }

    private void UpdateManualSearch()
    {
        if (_manualLine == null || _manualBar == null) return;
        var search = ManualSearch.Shared;
        _manualBar.IsVisible = search.IsRunning;
        _manualBar.Value = search.Total > 0 ? (double)search.Done / search.Total : 0;
        _manualLine.Text = search.IsRunning
            ? $"{search.Done} of {search.Total} looked up · {search.Found} found" + (search.Current != null ? $" · {search.Current}" : "")
                + $" · about {Math.Max(1, (int)Math.Ceiling((search.Total - search.Done) * 2.5 / 60))} min left"
            : search.Report ?? "";
        _manualLine.IsVisible = _manualLine.Text.Length > 0;
        if (!search.IsRunning && _detail == ManualsPage && _manualStop) { _manualStop = false; Build(); }
        _manualStop = search.IsRunning;
    }

    private bool _manualStop;
    /// Consoles unticked in Get all missing manuals.
    private readonly HashSet<GameSystem> _manualSkipped = new();

    /// "About N games → roughly X–Y" from the usual 2–20 MB a manual (iOS ManualBatch.estimate).
    private static string ManualEstimate(int games) =>
        $"Manuals are usually 2–20 MB each; about {games} game{(games == 1 ? "" : "s")} → roughly {Game.FormatBytes(games * 2_000_000L)}–{Game.FormatBytes(games * 20_000_000L)} (less, since not every game has one).";

    /// The iPhone's System files page: what each console can use, whether it's added, and Add / Replace / Remove.
    private bool _confirmSwitchCache;

    private void BuildSystemFiles(StackPanel form)
    {
        form.Children.Add(KTheme.Body("Kestrel Lab never includes or downloads these files. Dump them from consoles you own, then add them here. PlayStation 3, Switch, Saturn, PC Engine CD, Neo Geo, NAOMI and most computers' games need theirs; consoles marked Optional or Recommended run without.", 13, opacity: 0.65)
            .With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(4, 0, 4, 4); }));
        string? previous = null;
        foreach (var file in SystemFile.All)
        {
            var installed = file.Installed;
            var heading = file.Id == "pceCD" ? "PC Engine CD" : file.System.Name();
            var rows = new List<Control>
            {
                Row(file.Title, Chevron(installed.Count > 0 ? "Added · " + string.Join(", ", installed) : file.Required ? "Needed" : file.Recommended ? "Recommended" : "Optional"), () => _ = AddSystemFile(file), Icons.Key),
                Row(installed.Count > 0 ? "Replace…" : "Add…", null, () => _ = AddSystemFile(file), Icons.Plus),
            };
            // Switch firmware is often a folder of .nca files rather than a ZIP.
            if (file.Id == "switchFirmware") rows.Insert(2, Row("Add a folder…", null, () => _ = AddSystemFile(file, folder: true), Icons.Folder));
            if (installed.Count > 0) rows.Add(Row("Remove", null, () => { file.Remove(); Build(); }, Icons.Close));
            // A console with two kinds of file (3DS keys and seeds) is headed once.
            form.Children.Add(Section(heading == previous ? null : heading, file.Detail, rows.ToArray()));
            previous = heading;
        }
        BuildWiiSystem(form);
        // Switch: every game's saved graphics pipelines (the iPhone's "Clear Switch graphics cache").
        var switchCache = Emulation.SwitchHost.GraphicsCacheSize(null);
        form.Children.Add(Section("Switch graphics cache", "Saved graphics pipelines, kept per game so games start without stutter. Clear them if a game stutters every time it starts; each game rebuilds its own once. A game's own is on its page.",
            Row(_confirmSwitchCache ? $"Delete the Switch graphics cache of every game ({Models.Game.FormatBytes(switchCache)})? Choose again" : "Clear Switch graphics cache",
                Chevron(switchCache > 0 ? Models.Game.FormatBytes(switchCache) : "Empty"), () =>
                {
                    if (switchCache == 0) { _app.Window.ShowToast("There is no Switch graphics cache yet"); return; }
                    if (!_confirmSwitchCache) { _confirmSwitchCache = true; Build(); return; }
                    _confirmSwitchCache = false;
                    try
                    {
                        Emulation.SwitchHost.ClearGraphicsCache(null);
                        _app.Window.ShowToast($"Cleared {Models.Game.FormatBytes(switchCache)}. Each game stutters once more while it rebuilds its own.");
                    }
                    catch (Exception error) { _app.Window.ShowToast(error.Message); }
                    Build();
                }, Icons.Trash)));
        // PS Vita: a package whose licence isn't a file (work.bin) installs with its zRIF typed in.
        form.Children.Add(Section("PS Vita", "Packages install through Vita3K with their licence: add the .pkg with its work.bin, .rif or a .zrif/.txt holding the zRIF. For a package without one, choose it here and type the zRIF from your own console.",
            Row("Install a package with its zRIF…", Chevron(""), () => _ = InstallVitaPackageAsync(), Icons.Key)));
        form.Children.Add(Section("Other consoles", null, SystemFile.NothingNeeded.Select(n => (Control)KTheme.Body(
                (n.system == GameSystem.gamecube ? "GameCube and Wii" : n.system.Name()) + ": " + n.note, 13, opacity: 0.75)
            .With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(16, 10); })).ToArray()));
        form.Children.Add(Section(null, null, Row("Open the System folder", Chevron(""), () => OpenFolder(AppPaths.SystemFiles), Icons.Folder)));
    }

    private async System.Threading.Tasks.Task AddSongAsync()
    {
        var picked = await Pick.FilesAsync(_app.Window, new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Add a song for the menus",
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Songs") { Patterns = UserMusic.Extensions.Select(ext => "*." + ext).ToArray() } },
        });
        if (picked.Select(p => p.TryGetLocalPath()).OfType<string>().FirstOrDefault() is not string path) return;
        try
        {
            var song = await System.Threading.Tasks.Task.Run(() => UserMusic.Add(path));
            _app.Settings.MenuTrack = song.Choice;
            _app.Settings.Save();
            _app.Audio.SetTrack(song.Choice);
            _app.Window.ShowToast(_app.Settings.MusicLevel > 0 ? $"{song.Name} is the menu music now" : $"Added {song.Name}. Turn the music up in the quick menu to hear it");
        }
        catch (Exception error) { _app.Window.ShowToast(error.Message); }
        Build();
    }

    private async System.Threading.Tasks.Task RenameSongAsync(UserSong song)
    {
        var name = await TextPrompt.AskAsync(_app.Window, "Rename song", "Name", song.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        UserMusic.Rename(song, name);
        Build();
    }

    private void RemoveSong(UserSong song)
    {
        if (_app.Audio.Previewing == song.Id) _app.Audio.StopPreview();
        UserMusic.Remove(song);
        if (_app.Settings.MenuTrack == song.Choice)
        {
            _app.Settings.MenuTrack = nameof(MenuTrack.glass);
            _app.Settings.Save();
            _app.Audio.SetTrack(MenuTrack.glass);
        }
        _app.Window.ShowToast($"Removed {song.Name}");
        Build();
    }

    private async System.Threading.Tasks.Task JoinOnlineAsync()
    {
        var code = await TextPrompt.AskAsync(_app.Window, "Join a friend's game", "Your friend's room code", "");
        if (string.IsNullOrWhiteSpace(code)) return;
        await _app.JoinOnlineAsync(code);
    }

    // MARK: Wii system storage (the iPhone's WiiSystemSection)

    private static string? _nandProgress;
    private static bool _nandBusy, _nandReplaceSaves, _nandReplaceMiis;
    private static bool? _canOpenMii;

    /// Settings › System files › Wii: the player's own Wii's system storage (a BootMii nand.bin and keys.bin, or an
    /// extracted NAND folder) goes into Kestrel Lab's Wii, and the Mii Channel opens from it.
    private void BuildWiiSystem(StackPanel form)
    {
        if (_canOpenMii == null && Emulation.WiiNand.MiiChannelInstalled)
        {
            _canOpenMii = false;
            _ = System.Threading.Tasks.Task.Run(() => Emulation.WiiNand.CanOpenMiiChannel).ContinueWith(t =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { _canOpenMii = t.IsCompletedSuccessfully && t.Result; Build(); }));
        }
        var saves = new ToggleSwitch { IsChecked = _nandReplaceSaves, OnContent = null, OffContent = null };
        saves.IsCheckedChanged += (_, _) => _nandReplaceSaves = saves.IsChecked == true;
        var miis = new ToggleSwitch { IsChecked = _nandReplaceMiis, OnContent = null, OffContent = null };
        miis.IsCheckedChanged += (_, _) => _nandReplaceMiis = miis.IsChecked == true;
        var rows = new List<Control>();
        if (_nandBusy) rows.Add(Labeled("Importing", _nandProgress ?? "…"));
        else
        {
            rows.Add(Row("Import nand.bin and keys.bin…", null, () => _ = ImportNandAsync(folder: false), Icons.Plus));
            rows.Add(Row("Import a NAND folder…", null, () => _ = ImportNandAsync(folder: true), Icons.Folder));
        }
        rows.Add(Row("Replace saves already here", saves, () => saves.IsChecked = !(saves.IsChecked == true)));
        rows.Add(Row("Replace Miis already here", miis, () => miis.IsChecked = !(miis.IsChecked == true)));
        if (!_nandBusy && _nandProgress != null) rows.Add(KTheme.Body(_nandProgress, 13, opacity: 0.75).With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(16, 8); }));
        if (Emulation.WiiNand.MiiChannelInstalled)
            rows.Add(_canOpenMii == true ? Row("Open the Mii Channel", Chevron(""), () => _ = _app.PlayAsync(Emulation.WiiNand.MiiChannelGame()), Icons.Play)
                : Labeled("Mii Channel", _canOpenMii == null ? "Checking…" : "Found; this copy's Wii core can't open it yet"));
        if (Directory.Exists(Emulation.WiiNand.ImportBackups)) rows.Add(Row("Open the import backups folder", KTheme.Icon(Icons.Folder, 14), () => OpenFolder(Emulation.WiiNand.ImportBackups)));
        form.Children.Add(Section("Wii system storage",
            "Your own Wii's system storage, from a BootMii backup (nand.bin with keys.bin) or an extracted NAND folder: your Miis, saves, channels and settings. Saves and Miis already in Kestrel Lab are kept unless you choose to replace them; anything replaced is backed up first. Not while a Wii or GameCube game is running.",
            rows.ToArray()));
    }

    private async System.Threading.Tasks.Task ImportNandAsync(bool folder)
    {
        if (_app.Playing is Guid playing && _app.Library.Games.FirstOrDefault(g => g.Id == playing) is { System: GameSystem.wii or GameSystem.gamecube })
        {
            _app.Window.ShowToast("Close the Wii or GameCube game first");
            return;
        }
        var picked = folder
            ? (await Pick.FoldersAsync(_app.Window, new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Choose your Wii's NAND folder" })).Select(p => p.TryGetLocalPath())
            : (await Pick.FilesAsync(_app.Window, new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Choose nand.bin and keys.bin", AllowMultiple = true })).Select(p => p.TryGetLocalPath());
        var paths = picked.OfType<string>().ToList();
        if (paths.Count == 0) return;
        _nandBusy = true;
        _nandProgress = "Starting…";
        Build();
        var progress = new Progress<string>(line => { _nandProgress = line; Build(); });
        var result = await Emulation.WiiNand.Import(paths, new Emulation.WiiNandImportOptions(ReplaceSaves: _nandReplaceSaves, ReplaceMiis: _nandReplaceMiis), progress);
        _nandBusy = false;
        _nandProgress = result.Summary + (result.Problems.Count > 0 ? " " + string.Join(" ", result.Problems.Take(5)) : "");
        _canOpenMii = null;
        Build();
    }

    private async System.Threading.Tasks.Task AddSystemFile(SystemFile file, bool folder = false)
    {
        var title = $"Add the {file.System.Name()} {file.Title}";
        var picked = folder
            ? (await Pick.FoldersAsync(_app.Window, new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = title }))
                .Select(p => p.TryGetLocalPath())
            : (await Pick.FilesAsync(_app.Window, new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = file.AllowsMultiple,
            })).Select(p => p.TryGetLocalPath());
        var paths = picked.OfType<string>().ToList();
        if (paths.Count == 0) return;
        try
        {
            if (file.Id == "ps3Firmware") _app.Window.ShowToast("Installing the PS3 system software…");
            if (file.Id == "vitaFirmware") _app.Window.ShowToast("Installing the PS Vita system software…");
            if (file.Id == "switchFirmware") _app.Window.ShowToast("Installing the Switch firmware…");
            foreach (var path in paths) await System.Threading.Tasks.Task.Run(() => file.Install(path));
            _app.Window.ShowToast($"{file.System.Name()} {file.Title.Split(' ')[0]} added");
        }
        catch (Exception error) { _app.Window.ShowToast(error.Message); }
        Build();
    }

    private void BuildAddGames(StackPanel form)
    {
        _scanText = null;
        _builtForScan = _app.ScanningDrive;
        form.Children.Add(DropZone());
        form.Children.Add(Section(null,
            "Drop files or folders above, or pick them here. Each file is read for what it is: games are played from where they are and never copied; BIOS files and keys go where their console looks; manuals go to the game they're named after; in-game saves (.srm, .sav, GameCube .gci and the like) and save states go to their game, the old save kept as a backup; an HD texture pack (a folder or .zip named with the game's ID, like GM4E01, ULUS10041 or a 3DS or Switch title ID) goes to its game, a folder linked rather than copied. PS2 packs aren't supported by the PC's PS2 core yet. Folders of games are checked for new games each time Kestrel Lab opens.",
            Row("Add files", Chevron(""), () => _ = AfterwardsRebuild(_app.AddFilesAsync()), Icons.Document),
            Row("Add a folder", Chevron(""), () => _ = AfterwardsRebuild(_app.AddFolderAsync()), Icons.Folder)));
        form.Children.Add(Section(null,
            "Mr. Boom, Jump 'n Bump, Craft, 2048 and DICE's discrete-logic games (Pong, Breakout and more) are free software built into Kestrel Lab. This adds them to the library.",
            Row("Add the free games", Chevron(""), () => _ = AfterwardsRebuild(_app.AddFreeGamesAsync()), Icons.Sparkle)));
        form.Children.Add(Section(null, "The file types each console's games come in, and which need a BIOS or keys from your own console.",
            Row(GameFilesPage, Chevron(""), () => { _detail = GameFilesPage; _focus = 0; Build(); }, Icons.Info)));

        var rows = new List<Control>();
        foreach (var drive in Drives())
        {
            var root = drive.RootDirectory.FullName;
            var scanning = string.Equals(_app.ScanningDrive, root, StringComparison.OrdinalIgnoreCase);
            var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? DriveKind(drive) : drive.VolumeLabel;
            var detail = scanning ? ScanText() : SizeText(drive);
            var chevron = Chevron(detail);
            if (scanning) _scanText = (chevron as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault();
            rows.Add(Row($"{label} ({root.TrimEnd('\\')})", chevron, () =>
            {
                if (_app.ScanningDrive == null) _ = _app.ScanDriveAsync(root);
            }, Icons.Drive));
        }
        if (_app.ScanningDrive != null) rows.Add(Row("Stop looking", null, _app.StopDriveScan, Icons.Close));
        if (rows.Count == 0) rows.Add(Labeled("No drives found", ""));
        form.Children.Add(Section("Scan a drive",
            "Looks once through the whole drive, except Windows, installed programs and app data, and adds every game it recognises. A large drive takes a few minutes; you can keep using Kestrel Lab meanwhile.",
            rows.ToArray()));
    }

    /// Where files and folders can be dropped (the whole window takes drops too).
    private Control DropZone()
    {
        var text = UI.VStack(6,
            KTheme.Icon(Icons.Tray, 28).With(i => i.HorizontalAlignment = HorizontalAlignment.Center),
            KTheme.Display("Drop files or folders here", 17, FontWeight.SemiBold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
            KTheme.Body("Games, BIOS and keys, manuals, saves, save states and HD texture packs", 12.5, opacity: 0.6).With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        var zone = new Border
        {
            Child = text, Padding = new Thickness(16, 26), Margin = new Thickness(0, 0, 0, 14), CornerRadius = new CornerRadius(14),
            Background = KTheme.Tint(0.035), BorderThickness = new Thickness(2), BorderBrush = KTheme.Tint(0.16),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        DragDrop.SetAllowDrop(zone, true);
        zone.AddHandler(DragDrop.DragEnterEvent, (_, e) => { zone.BorderBrush = new SolidColorBrush(KTheme.V); zone.Background = KTheme.Tint(0.09); });
        zone.AddHandler(DragDrop.DragLeaveEvent, (_, e) => { zone.BorderBrush = KTheme.Tint(0.16); zone.Background = KTheme.Tint(0.035); });
        zone.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            zone.BorderBrush = KTheme.Tint(0.16);
            zone.Background = KTheme.Tint(0.035);
            e.Handled = true;
            if (MainWindow.DroppedPaths(e) is { Count: > 0 } paths) _ = AfterwardsRebuild(_app.ImportAsync(paths));
        });
        zone.Tap(() => _ = AfterwardsRebuild(_app.AddFilesAsync()));
        return zone;
    }

    private async System.Threading.Tasks.Task AfterwardsRebuild(System.Threading.Tasks.Task task)
    {
        await task;
        Build();
    }

    private static IEnumerable<DriveInfo> Drives() => DriveInfo.GetDrives().Where(drive =>
    {
        try { return drive.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network && drive.IsReady; }
        catch (IOException) { return false; }
    });

    private static string DriveKind(DriveInfo drive) => drive.DriveType switch
    {
        DriveType.Removable => "USB drive",
        DriveType.Network => "Network drive",
        _ => "Local disk",
    };

    private static string SizeText(DriveInfo drive)
    {
        try { return $"{Gigabytes(drive.TotalSize - drive.TotalFreeSpace)} of {Gigabytes(drive.TotalSize)} used"; }
        catch (IOException) { return ""; }
    }

    private static string Gigabytes(long bytes) => bytes >= 1L << 40 ? $"{bytes / (double)(1L << 40):0.#} TB" : $"{bytes / (double)(1L << 30):0} GB";

    private void GoBack()
    {
        // Back out of a search first, then out of Settings.
        if (_detail == null && Searching && _search != null) { _search.Text = ""; return; }
        if (_detail == HelpPage && _helpQuery.Trim().Length > 0 && _helpSearch != null) { _helpSearch.Text = ""; return; }
        StopCapture();
        if (_detail == HomeDesignPage) DropDraft();
        if (_detail == null || _detail == _openedOn) _app.Window.CloseSheet();
        else if (After(_detail, CrashReportPrefix) != null) { _detail = CrashReportsPage; _focus = 0; Build(); }
        else if (After(_detail, HelpPrefix) != null) OpenHelp();
        else if (_detail == ReportProblemPage && _report?.Crash is { } fromCrash) { _detail = CrashReportPage(fromCrash); _focus = 0; Build(); }
        else if (_detail == OnlineGuidePage && _guideFrom != null) { _detail = _guideFrom; _focus = 0; Build(); }
        else if (CloudParent is string parent) GoTo(parent);
        else if (_detail == GameFilesPage) { _detail = AddGamesPage; _focus = 0; Build(); }
        else { _detail = DetailSystem != null ? ControlsPage : null; _focus = 0; Build(); }
    }

    /// Goes to a page the way a row does ("Settings" is the main page). For --open's page walks.
    public void Navigate(string page)
    {
        _detail = page == "Settings" ? null : page == "Add games" ? AddGamesPage : page;
        _focus = 0;
        Build();
    }

    // MARK: Controls

    private const string ControlsPage = "Controls";
    private TextBox? _consoleSearch;
    private const string ConsolePrefix = "Controls:";
    private const string CoresPrefix = "Cores:";

    private GameSystem? CoreSystem => _detail != null && _detail.StartsWith(CoresPrefix, StringComparison.Ordinal)
        ? GameSystems.FromRawValue(_detail[CoresPrefix.Length..]) : null;

    /// One console's cores (the iPhone's CoreDefaultList): Automatic where the pick depends on the BIOS or the file, then
    /// each core, the chosen one ticked. Games without a core of their own follow the choice.
    private void BuildCoreDefault(StackPanel form, GameSystem system)
    {
        var automatic = Emulation.CoreChoice.AutomaticSummary(system);
        var entries = new List<(string? core, string title, string summary)>();
        if (automatic != null) entries.Add((null, "Automatic", automatic));
        entries.AddRange(Emulation.CoreChoice.Options(system).Select(option => ((string?)option.Core, option.Name, option.Summary)));
        var chosen = Emulation.CoreChoice.SystemDefault(system) ?? entries.FirstOrDefault().core;
        var rows = entries.Select(entry =>
        {
            var tick = entry.core == chosen ? KTheme.Icon(Icons.Check, 16, new SolidColorBrush(KTheme.V)) : null;
            var text = UI.VStack(2, KTheme.Body(entry.title, 15),
                KTheme.Body(entry.summary, 12.5, opacity: 0.6).With(t => t.TextWrapping = TextWrapping.Wrap));
            text.Margin = new Thickness(0, 8);
            return Row(entry.title, tick, () => { Emulation.CoreChoice.SetSystemDefault(system, entry.core); Build(); }, content: text);
        }).ToArray();
        form.Children.Add(Section(system.Name(),
            Emulation.CoreChoice.SwitchNote(system) + " Games use this core unless they choose their own in Game settings › Core.", rows));
    }
    /// The button whose key is being chosen, while waiting for a key.
    private int? _capturing;

    private GameSystem? DetailSystem => _detail != null && _detail.StartsWith(ConsolePrefix, StringComparison.Ordinal)
        ? GameSystems.FromRawValue(_detail[ConsolePrefix.Length..]) : null;

    private async Task InstallVitaPackageAsync()
    {
        var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
        {
            Title = "PS Vita package",
            FileTypeFilter = new[] { new FilePickerFileType("PS Vita packages") { Patterns = new[] { "*.pkg" } } },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        if (!Emulation.VitaPackages.IsPackage(path)) { _app.Window.ShowToast("That isn't a PS Vita package"); return; }
        await _app.InstallVitaWithZrifAsync(path);
    }

    private static string _controlsSearch = "";

    // MARK: Appearance (the iPhone's Settings › Appearance: colour themes and app icons)

    private static readonly string[] AppIcons = { "Classic", "Neon", "Dusk", "Crimson", "Sakura", "Emerald", "Arctic", "Onyx", "Daybreak" };

    private void BuildColourTheme(StackPanel form)
    {
        var palettes = Enum.GetValues<ThemePalette>();
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(8) };
        foreach (var palette in palettes)
        {
            var colors = palette.Colors();
            var selected = palette == KTheme.Palette;
            var swatch = new Border
            {
                Height = 48, CornerRadius = new CornerRadius(16),
                Background = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative),
                    (KTheme.Hex(colors.Violet), 0), (KTheme.Hex(colors.U), 0.5), (KTheme.Hex(colors.V), 1)),
                BorderBrush = selected ? Brushes.White : KTheme.Tint(0.15), BorderThickness = new Thickness(selected ? 2.5 : 1),
                // The chosen one: a white edge, a check in a dark circle at its corner and a glow in its colour.
                Child = selected ? new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = KTheme.Black(0.55),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 6),
                    Child = KTheme.Icon(Icons.Check, 12, Brushes.White).With(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.VerticalAlignment = VerticalAlignment.Center; }),
                } : null,
            };
            if (selected) swatch.BoxShadow = new BoxShadows(new BoxShadow { Blur = 26, Color = KTheme.Hex(colors.U).Opacity(0.65) });
            var tile = UI.VStack(6, swatch, KTheme.Body(palette.Label(), 13.5, selected ? FontWeight.Bold : FontWeight.SemiBold, selected ? 1 : 0.6).With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            tile.Margin = new Thickness(6);
            tile.Cursor = new Cursor(StandardCursorType.Hand);
            tile.Tap(() => SetPalette(palette));
            grid.Children.Add(tile);
        }
        var next = palettes[(Array.IndexOf(palettes, KTheme.Palette) + 1) % palettes.Length];
        form.Children.Add(Section("Colour theme", "Colours for the whole app, as on the iPhone. Saved on this PC only.",
            grid, Row("Theme", Chevron(KTheme.Palette.Label()), () => SetPalette(next), Icons.StarFill)));
    }

    /// The window's icon (Settings › Display).
    private void BuildAppIcon(StackPanel form)
    {
        var settings = _app.Settings;
        var follows = new ToggleSwitch { IsChecked = settings.IconFollowsTheme, OnContent = null, OffContent = null };
        follows.IsCheckedChanged += (_, _) =>
        {
            settings.IconFollowsTheme = follows.IsChecked == true;
            settings.Save();
            _app.Window.ApplyTheme();
            Build();
        };
        var icons = new UniformGrid { Columns = 5, Margin = new Thickness(6) };
        var current = settings.IconFollowsTheme ? KTheme.Palette.IconName() : settings.AppIcon;
        foreach (var name in AppIcons)
        {
            var selected = name == current;
            var picture = new Image { Source = MainWindow.IconBitmap(name), Width = 56, Height = 56 };
            // The picture is clipped to its own rounded square (the theme icons fill their corners), and the selection is a
            // ring around it with a small gap, so it sits evenly round every icon.
            var clip = new Border { Child = picture, CornerRadius = new CornerRadius(13), ClipToBounds = true };
            var frame = new Border
            {
                Child = clip, CornerRadius = new CornerRadius(17), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Center,
                BorderBrush = selected ? Brushes.White : Brushes.Transparent, BorderThickness = new Thickness(2),
            };
            var tile = UI.VStack(4, frame, KTheme.Body(name, 11.5, FontWeight.SemiBold, selected ? 1 : 0.7).With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            tile.Margin = new Thickness(4);
            tile.Cursor = new Cursor(StandardCursorType.Hand);
            tile.Tap(() =>
            {
                // Picking an icon by hand stops it following the theme.
                settings.AppIcon = name;
                settings.IconFollowsTheme = false;
                settings.Save();
                _app.Window.ApplyTheme();
                Build();
            });
            icons.Children.Add(tile);
        }
        form.Children.Add(Section("App icon", "The icon on the window and the taskbar. The file's own icon in Explorer stays the classic one.",
            icons, Row("Icon follows the colour theme", follows, () => follows.IsChecked = !(follows.IsChecked == true))));
    }

    private void SetPalette(ThemePalette palette)
    {
        _app.Settings.ColorTheme = palette.ToString();
        _app.Window.ApplyTheme();
        Build();
    }

    private void BuildControls(StackPanel form)
    {
        // The consoles this build plays first, then the rest that have a button list, in tab order.
        var systems = GameSystems.TabOrder.Where(system => system.PadButtons().Length > 0)
            .OrderBy(system => Emulation.CoreCatalog.CanPlay(system) ? 0 : 1).ToList();
        var playable = systems.Where(Emulation.CoreCatalog.CanPlay).ToList();
        var later = systems.Except(playable).ToList();
        // A search box: the rows stay and are hidden or shown, so the box keeps its focus while typing.
        var rows = new List<(GameSystem system, Control row)>();
        Control ConsoleRow(GameSystem system)
        {
            var row = Row(system.Name(), Chevron(_app.Controls.ActiveName(system)),
                () => { _detail = ConsolePrefix + system.RawValue(); _focus = 0; Build(); }, Icons.Controller);
            rows.Add((system, row));
            return row;
        }
        // The console being played first: no hunting through the list.
        var current = _app.Library.Games.FirstOrDefault(g => g.Id == _app.Playing)?.System;
        if (current is GameSystem now && systems.Contains(now))
            form.Children.Add(Section("Playing now", null,
                Row(now.Name(), Chevron(_app.Controls.ActiveName(now)),
                    () => { _detail = ConsolePrefix + now.RawValue(); _focus = 0; Build(); }, Icons.Controller)));
        var search = new TextBox { Watermark = "Search consoles (N64, GameCube, SNES…)", Text = _controlsSearch, Margin = new Thickness(4, 0, 4, 8) };
        _consoleSearch = search;
        form.Children.Add(search);
        var playableSection = Section("Consoles in this build",
            "The d-pad and sticks keep their jobs. Start is Start; hold it to open the pause menu. Escape pauses.",
            playable.Select(ConsoleRow).ToArray());
        form.Children.Add(playableSection);
        Control? laterSection = later.Count > 0 ? Section("Coming with their cores", null, later.Select(ConsoleRow).ToArray()) : null;
        if (laterSection != null) form.Children.Add(laterSection);
        void Filter()
        {
            _controlsSearch = search.Text?.Trim() ?? "";
            var words = _controlsSearch.Replace(" ", "");
            foreach (var (system, row) in rows)
                row.IsVisible = words.Length == 0 || system.Name().Replace(" ", "").Contains(words, StringComparison.OrdinalIgnoreCase)
                    || system.Tag().Contains(words, StringComparison.OrdinalIgnoreCase)
                    || system.RawValue().Contains(words, StringComparison.OrdinalIgnoreCase);
            playableSection.IsVisible = rows.Any(r => playable.Contains(r.system) && r.row.IsVisible);
            if (laterSection != null) laterSection.IsVisible = rows.Any(r => later.Contains(r.system) && r.row.IsVisible);
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
    }

    private void BuildConsoleControls(StackPanel form, GameSystem system)
    {
        var controls = _app.Controls;
        var keys = controls.Keys(system);
        var inUse = controls.ConsoleProfile(system);
        // The console's own controller, drawn, with what presses each button on the controller in hand.
        var diagramKind = _app.Pad.IsConnected ? _app.Pad.Kind : PadKind.xbox;
        form.Children.Add(Section($"{system.Name()} controller", null, PadDiagram.Build(system, controls, diagramKind).Pad(0, 10, 0, 10)));

        // The console's profiles and the one it uses (iOS MappingListView).
        Control? Tick(bool on) => on ? KTheme.Icon(Icons.Check, 16, new SolidColorBrush(KTheme.V)) : null;
        void UseProfile(ControlProfiles.Named? profile)
        {
            controls.Use(system, profile);
            controls.Save();
            Build();
        }
        var profileRows = new List<Control>
        {
            Row("Standard layout", Tick(inUse == null), () => UseProfile(null), content: Titled("Standard layout", "Buttons by position")),
        };
        foreach (var profile in controls.ProfilesFor(system))
            profileRows.Add(Row(profile.Name, Tick(inUse?.Id == profile.Id), () => UseProfile(profile),
                content: Titled(profile.Name, ControlProfiles.IsStandard(profile) ? "No changes yet" : "Custom")));
        profileRows.Add(Row("New profile", null, () =>
        {
            var made = controls.Add(system);
            controls.Use(system, made);
            controls.Save();
            _app.Window.ShowToast($"{system.Name()} games now use {made.Name}");
            Build();
        }, Icons.Plus));
        form.Children.Add(Section("Profiles",
            "A profile changes what each controller button does on one console. The console uses the profile with the checkmark; a game can also use its own (its page's Controls, or its pause menu's Controller layout).",
            profileRows.ToArray()));
        if (inUse != null)
        {
            var nameBox = new TextBox { Text = inUse.Name, MinWidth = 200, MaxWidth = 280 };
            nameBox.TextChanged += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(nameBox.Text) || nameBox.Text.Trim() == inUse.Name) return;
                inUse.Name = nameBox.Text.Trim();
                controls.Save();
            };
            // Return shows the new name in the list (not on losing focus: rebuilding then would lose the click).
            nameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Build(); } };
            form.Children.Add(Section(inUse.Name, null,
                Row("Name", nameBox, () => nameBox.Focus(), Icons.Pencil),
                Row("Delete this profile", null, () => _ = DeleteProfileAsync(system, inUse), Icons.Trash)));
        }

        var keyRows = new List<Control>();
        foreach (var (id, name) in ControlMappings.Directions.Concat(system.PadButtons()))
        {
            var assigned = keys.Where(pair => pair.Value == id).Select(pair => ControlMappings.KeyName(pair.Key)).ToList();
            var text = _capturing == id ? "Press a key…" : assigned.Count == 0 ? "None" : string.Join(", ", assigned);
            keyRows.Add(Row(name, Chevron(text), () => StartCapture(system, id), null));
        }

        var options = new List<(int? id, string name)> { (null, "Nothing") };
        options.AddRange(system.PadButtons().Select(button => ((int?)button.id, button.name)));
        var padRows = new List<Control>();
        // Named for the controller in hand (player 1's): its own labels, with the A button first on Nintendo pads.
        var kind = _app.Pad.IsConnected ? _app.Pad.Kind : PadKind.xbox;
        var sources = kind.ConfirmsWithA()
            ? new[] { PadSource.east, PadSource.south, PadSource.north, PadSource.west }.Concat(ControlMappings.Sources.Skip(4)).ToArray()
            : ControlMappings.Sources;
        foreach (var source in sources)
        {
            var current = controls.Target(system, source);
            var picker = new ComboBox { ItemsSource = options.Select(option => option.name).ToList(), MinWidth = 150 };
            picker.SelectedIndex = Math.Max(0, options.FindIndex(option => option.id == current));
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedIndex < 0 || options[picker.SelectedIndex].id == controls.Target(system, source)) return;
                controls.SetTarget(system, source, options[picker.SelectedIndex].id);
                controls.Save();
                Dispatcher.UIThread.Post(Build);
            };
            // With a controller, A steps through the choices.
            padRows.Add(Row(source.Label(kind), picker, () => picker.SelectedIndex = (picker.SelectedIndex + 1) % options.Count, null));
        }
        form.Children.Add(Section("Controller",
            (_app.Pad.IsConnected ? $"{_app.Pad.Name}, read as a {kind.Title()}. " : "No controller connected; shown for an Xbox controller. ")
            + $"Controller button → {system.Name()} button. Buttons go by what's printed on them: A is A on a Nintendo or GameCube controller; on Xbox and PlayStation pads the bottom button is the {system.ButtonName(PadSource.south.StandardTarget(system))} button as standard. Wii Remotes paired over Bluetooth work too: upright for Wii games, sideways for the rest. "
            + (inUse != null ? $"Changes go into {inUse.Name}." : "A change makes a profile for this console."),
            padRows.ToArray()));

        // Press to assign (iOS ControllerButtonsSheet): a console button, then the controller button that presses it.
        var assignRows = system.PadButtons().Select(button =>
        {
            var pressedBy = controls.SourcesFor(system, button.id).Select(source => source.Label(kind)).ToList();
            var text = _capturingPad == button.id ? "Press a button…" : pressedBy.Count == 0 ? "—" : string.Join(", ", pressedBy);
            return Row(button.name, Chevron(text), () => StartPadCapture(system, button.id), null);
        }).ToArray();
        form.Children.Add(Section($"{system.Name()} button · pressed by",
            _capturingPad is int waiting ? $"Press the controller button for {system.ButtonName(waiting)}. Escape cancels."
                : "Choose a button, then press the controller button that should press it. The button that pressed it before takes the old job. The d-pad and sticks keep their jobs.",
            assignRows));

        form.Children.Add(Section("Keyboard",
            "Pick a button, then press its key. Escape cancels; Delete clears the key. A key does one job, so giving it to a button takes it from another. Keys are the same with every profile.",
            keyRows.ToArray()));

        form.Children.Add(Section(null, null, Row(inUse is { Pad.Count: > 0 } ? $"Reset {inUse.Name} and the keys to standard" : "Back to standard", null, () =>
        {
            controls.Reset(system);
            controls.Save();
            Build();
            _app.Window.ShowToast($"{system.Name()} controls are back to standard");
        }, Icons.Restart)));
    }

    private async Task DeleteProfileAsync(GameSystem system, ControlProfiles.Named profile)
    {
        if (!await TextPrompt.ConfirmAsync(_app.Window, $"Delete {profile.Name}?",
                $"{system.Name()} games go back to the standard layout; a game that chose this profile goes back to the console's.", "Delete", "Cancel")) return;
        _app.Controls.Delete(profile);
        _app.Controls.Save();
        _focus = 0;
        Build();
    }

    /// The console button waiting for a controller button press, and when the wait ends.
    private int? _capturingPad;
    private DispatcherTimer? _padCaptureTimer;

    private void StartPadCapture(GameSystem system, int button)
    {
        StopCapture();
        _capturingPad = button;
        _app.Pad.CaptureSource = source =>
        {
            if (_capturingPad != button) return;
            StopCapture();
            _app.Controls.Capture(system, source, button);
            _app.Controls.Save();
            Build();
        };
        _app.Window.KeyCapture = key =>
        {
            if (key != Key.Escape) return false;
            StopCapture();
            Build();
            return true;
        };
        _padCaptureTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _padCaptureTimer.Tick += (_, _) => { StopCapture(); Build(); };
        _padCaptureTimer.Start();
        Build();
    }

    private void StartCapture(GameSystem system, int button)
    {
        StopCapture();
        _capturing = button;
        _app.Window.KeyCapture = key =>
        {
            if (key == Key.Escape) { StopCapture(); Build(); return true; }
            if (ControlMappings.IsReservedKey(key)) return true;
            _app.Controls.SetKey(system, button, key is Key.Delete or Key.Back ? null : key);
            _app.Controls.Save();
            StopCapture();
            Build();
            return true;
        };
        Build();
    }

    private void StopCapture()
    {
        _capturing = null;
        _capturingPad = null;
        _padCaptureTimer?.Stop();
        _padCaptureTimer = null;
        _app.Pad.CaptureSource = null;
        _app.Window.KeyCapture = null;
    }

    /// The scanning drive's progress text, updated in place: rebuilding the page while the player clicks (Stop
    /// looking) would swap the row under the pointer and lose the click.
    private TextBlock? _scanText;
    private string? _builtForScan;

    private string ScanText() => $"Looking… {_app.ScanProgress * 100:0}% · {_app.ScanFound} found";

    private void OnScanChanged()
    {
        if (_detail != AddGamesPage) return;
        if (_builtForScan == _app.ScanningDrive && _scanText != null && _app.ScanningDrive != null)
        {
            _scanText.Text = ScanText();
            return;
        }
        Build();
    }

    // MARK: Cloud Sync (read-only in this version)

    private void BuildCloudSync(StackPanel form)
    {
        var settings = _app.Settings;
        var icloud = SyncLibrary.FindICloudLibrary();
        var usingICloud = settings.SyncFolder == null;
        var icloudStatus = icloud != null ? (usingICloud ? "In use" : "Use") : "Not found";
        form.Children.Add(Section(null,
            icloud != null
                ? "Kestrel Lab found the iPhone app's iCloud folder in iCloud Drive (" + icloud + ")."
                : "To sync with iCloud like the iPhone app, install iCloud for Windows and turn on iCloud Drive, and on your iPhone choose a folder in iCloud Drive for Cloud Sync. Kestrel Lab then finds its Kestrel Lab Sync folder by itself; press iCloud Drive to look again.",
            Row("iCloud Drive", Chevron(icloudStatus), () =>
            {
                // Looks again each time, and says what it found.
                var found = SyncLibrary.FindICloudLibrary();
                if (found == null) { _app.Window.ShowToast(SyncLibrary.ICloudProblem()); Build(); return; }
                settings.SyncFolder = null;
                settings.Save();
                _app.Window.ShowToast("Using iCloud Drive: " + found);
                Build();
            }, Icons.Cloud)));
        form.Children.Add(Section(null,
            "Or choose the folder your iPhone syncs to with OneDrive, Dropbox or Google Drive, as their Windows apps mirror it. Kestrel Lab uses the Kestrel Lab Sync folder there.",
            Row(settings.SyncFolder ?? "Choose another folder", Chevron(settings.SyncFolder == null ? "" : "Change"), () => _ = ChooseSyncFolder(), Icons.Folder)));
        form.Children.Add(Section("Google Drive",
            "Add games straight from Google Drive, without Google Drive for desktop: connect once, tick folders, and Kestrel Lab finds the games in them. Only the games you pick download, into the data folder.",
            Row(Sync.GoogleDrive.Connected ? "Browse Google Drive" : "Connect Google Drive",
                Chevron(Sync.GoogleDrive.Connected ? Sync.GoogleDrive.Email ?? "Connected" : ""), () => _app.Window.ShowSheet(new GoogleDriveView(_app)), Icons.Cloud)));
        // Where each cloud folder is, and how to keep it off C: (it fills easily).
        var providers = Sync.CloudFiles.Find();
        if (providers.Count > 0)
        {
            var notes = providers.Where(p => p.OnSystemDrive).Select(p => p.HowToMove).Distinct().ToList();
            var dataOnC = string.Equals(Path.GetPathRoot(AppPaths.Root), Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);
            if (dataOnC) notes.Add("Kestrel Lab's own data folder is on C: too; Settings › Data folder can move it.");
            form.Children.Add(Section("Cloud folders on this PC",
                notes.Count == 0 ? "None of them is on C:." : "On C:, which fills easily. " + string.Join(" ", notes),
                providers.Select(p => Row(p.Name, Chevron(p.SyncFolder != null ? $"{p.Drive} · has Kestrel Lab Sync" : p.Drive), () =>
                {
                    if (p.SyncFolder == null) { _app.Window.ShowToast($"No Kestrel Lab Sync folder in {p.Name} ({p.Folder}) yet."); return; }
                    settings.SyncFolder = p.SyncFolder;
                    settings.Save();
                    _app.Window.ShowToast($"Using {p.Name}: {p.SyncFolder}");
                    Build();
                }, Icons.Cloud)).ToArray()));
        }
        BuildWifiSync(form);
        var folder = settings.EffectiveSyncFolder;
        if (folder == null) return;
        // Google shows an app only the files that app added, so what Google Drive for desktop uploads stays unseen there.
        if (providers.Any(p => p.Name == "Google Drive" && folder.StartsWith(p.Folder, StringComparison.OrdinalIgnoreCase)))
            form.Children.Add(Section("Google Drive sync folder", "This sync folder is in Google Drive. If your iPhone signs in to Google Drive in Cloud Sync, this PC gets the iPhone's games and saves, but the iPhone can't see what this PC adds. To sync both ways, use Wi-Fi sync or iCloud Drive."));
        var syncRoot = SyncLibrary.Root(folder);
        if (string.Equals(Path.GetPathRoot(Path.GetFullPath(syncRoot)), Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase)
            && Sync.CloudFiles.HasPlaceholders(syncRoot))
            form.Children.Add(Section(null,
                "The sync folder is on C:. Its files only need to be names there: Kestrel Lab reads what it needs and frees it again. This gives back anything the cloud app downloaded by itself; nothing leaves the cloud.",
                Row("Free up space on C:", Chevron(""), async () =>
                {
                    var freed = await System.Threading.Tasks.Task.Run(() => Sync.CloudFiles.FreeFolder(syncRoot));
                    _app.Window.ShowToast(freed > 0 ? $"Freed {Game.FormatBytes(freed)} on C:" : "Nothing to free: the sync folder's files are only names on C:");
                }, Icons.Drive)));
        BuildSyncBothWays(form);

        SyncLibrary? library = null;
        try { library = SyncLibrary.Read(folder); }
        catch (Exception error) { form.Children.Add(Section(null, null, Labeled("Couldn't read the sync folder", error.Message))); }
        // One list: the devices with a list in the folder and the phones paired for Wi-Fi sync, each once.
        var wifi = string.Equals(Path.GetFullPath(syncRoot), Path.GetFullPath(Sync.WifiSyncServer.Folder), StringComparison.OrdinalIgnoreCase);
        var catalogs = (library?.Catalogs ?? new()).ToDictionary(c => c.Catalog.Writer);
        var known = new Dictionary<Guid, Sync.SyncDevice>();
        try { known = Sync.SyncDevice.Read(library == null ? "" : syncRoot, Sync.WifiSyncServer.Phones(), wifi); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("devices: " + error.Message); }
        var devices = known.Values.Where(d => d.Paired == true || catalogs.ContainsKey(d.Id))
            .OrderBy(d => d.Id == settings.SyncDeviceId ? 0 : 1).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(d => DeviceRow(d, catalogs.GetValueOrDefault(d.Id))).ToArray();
        form.Children.Add(Section("Devices",
            "Every device that syncs with this PC. If one shows up twice, the one that last synced longer ago is the old one: remove it so its games aren't listed twice."
                + (library == null || library.Problems.Count == 0 ? "" : " " + string.Join(" ", library.Problems)),
            devices.Length == 0 ? new[] { Labeled("No devices have synced to this folder yet", "") } : devices));
        if (library == null) return;

        form.Children.Add(Section("Choose what to sync",
            "Pick system files and games console by console. Games are matched by the file's contents, as on iPhone, and downloads go into your data folder.",
            Row(CloudFromPage, Chevron(Counted(library.Games.Count, "game", "games")), () => GoTo(CloudFromPage), Icons.Cloud),
            Row(CloudToPage, Chevron(settings.SyncSendGames.Count is var n && n > 0 ? n + " marked" : ""), () => GoTo(CloudToPage), Icons.Controller)));
    }

    /// A device that syncs with this PC. Remove (not on this PC's own) unpairs a phone and takes its list out of the
    /// folder at the sync that follows, together.
    private Control DeviceRow(Sync.SyncDevice device, DeviceCatalog? list)
    {
        var (id, name) = (device.Id, device.Name);
        var paired = device.Paired == true;
        var games = list?.Catalog.Games.Count ?? 0;
        var detail = list == null ? "" : $"{Counted(games, "game", "games")} · {Counted(list.Catalog.Saves.Sum(s => s.Value.Count), "save", "saves")}";
        if (id == _app.Settings.SyncDeviceId) return Labeled(name + " (this PC)", detail);
        if (!paired && _app.Settings.SyncForget.Contains(id)) return Labeled(name, "Goes at the next sync");
        // Only a two-way sync writes to the folder, so without it a list can't be taken out.
        var takesList = list != null && _app.Settings.SyncBothWays;
        if (!paired && !takesList) return Labeled(name, detail + "\n" + device.Dates);
        return Row(name, Chevron(detail.Length == 0 ? "Remove" : detail + " · Remove"), async () =>
        {
            if (_app.Syncing) { _app.Window.ShowToast("Wait for the sync to finish"); return; }
            var message = device.Dates + ".\n\n"
                + (paired ? "It can't sync with this PC over Wi-Fi until you pair it again. " : "")
                + (takesList ? $"Its list of {Counted(games, "game", "games")} leaves the sync folder. " : list != null ? "Its list of games stays in the sync folder while Sync saves both ways is off. " : "")
                + "Your game files and the saves on this PC stay."
                + (paired ? "" : " If it syncs again, it comes back.");
            if (!await TextPrompt.ConfirmAsync(_app.Window, $"Remove {name}?", message, "Remove", "Cancel")) return;
            foreach (var phone in Sync.WifiSyncServer.Phones().Where(p => Guid.TryParse(p.Id, out var other) && other == id)) Sync.WifiSyncServer.Forget(phone.Id);
            if (takesList) _app.ForgetDevice(id);
            _app.Window.ShowToast($"Removed {name}");
            Build();
        }, content: Titled(name, device.Dates));
    }

    private bool _backingUp;

    private async Task BackUpAsync()
    {
        if (_backingUp) return;
        _backingUp = true;
        Build();
        try
        {
            var games = _app.Library.Games.ToList();
            var states = _app.Settings.BackupIncludesStates;
            var path = await Task.Run(() => SaveBackup.Create(games, states));
            _app.Window.ShowToast("Saved " + Path.GetFileName(path) + " in Save Backups");
        }
        catch (Exception error) { Log.Write("save backup: " + error); _app.Window.ShowToast(error is SaveBackup.Problem ? error.Message : "The backup couldn't be written: " + error.Message); }
        finally { _backingUp = false; Build(); }
    }

    private async Task RestoreBackupAsync()
    {
        if (_app.Playing != null) { _app.Window.ShowToast("Close the game first: it writes its save when it closes"); return; }
        var files = await Pick.FilesAsync(_app.Window, new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Restore saves from a backup",
            SuggestedStartLocation = await _app.Window.StorageProvider.TryGetFolderFromPathAsync(SaveBackup.Folder),
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Save backup") { Patterns = new[] { "*.zip" } } },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        try
        {
            var games = _app.Library.Games.ToList();
            var result = await Task.Run(() => SaveBackup.Restore(path, games));
            var note = result.Games == 1 ? "Restored the saves of 1 game" : $"Restored the saves of {result.Games} games";
            if (result.SkippedGames.Count > 0) note += $"; {result.SkippedGames.Count} not in your library were left out";
            _app.Window.ShowToast(note);
        }
        catch (Exception error) { Log.Write("save restore: " + error); _app.Window.ShowToast(error is SaveBackup.Problem ? error.Message : "The backup couldn't be restored: " + error.Message); }
        Build();
    }

    // Two-way sync: this PC's battery saves and states go to the sync folder, and the other devices' come here.
    private void BuildSyncBothWays(StackPanel form)
    {
        var settings = _app.Settings;
        var on = new ToggleSwitch { IsChecked = settings.SyncBothWays, OnContent = null, OffContent = null };
        on.IsCheckedChanged += (_, _) =>
        {
            settings.SyncBothWays = on.IsChecked == true;
            settings.Save();
            if (settings.SyncBothWays) _app.SyncNow();
            Build();
        };
        var rows = new List<Control> { Row("Sync saves both ways", on, () => on.IsChecked = !(on.IsChecked == true), Icons.Cloud) };
        if (settings.SyncBothWays)
        {
            _syncLine = KTheme.Body(SyncLineText(), 14, opacity: 0.55).With(t => { t.TextWrapping = TextWrapping.NoWrap; t.VerticalAlignment = VerticalAlignment.Center; });
            rows.Add(Row("Sync now", _syncLine, () => _app.SyncNow(), Icons.Cloud));
            rows.Add(ProgressRow());
            if (_app.Syncing) rows.Add(Row("Stop sync", Chevron(""), () => _app.StopSync(), Icons.Close));
            if (_app.SyncProblem != null) rows.Add(Labeled("Couldn't sync", _app.SyncProblem));
            // A device whose list has gone from the folder (one no longer used, or an earlier pairing): go on without it.
            if (_app.SyncMissingDevice is { } missing && !_app.Syncing)
                rows.Add(Row("Carry on without that device", Chevron(missing.Name ?? ""), async () =>
                {
                    if (await TextPrompt.ConfirmAsync(_app.Window, "Carry on without that device?",
                            "Choose this for a device you no longer use, or an earlier pairing of one. Saves only that device had may not arrive here. Your games and saves on this PC stay. If it syncs again, it comes back.",
                            "Carry on", "Cancel"))
                        _app.ForgetDevice(missing.Id);
                }, Icons.Sync));
            // The record of each sync, to attach to a message when one stops: shown in File Explorer.
            if (Sync.SyncLog.Exists)
                rows.Add(Row("Send sync log", Chevron(""), () =>
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Sync.SyncLog.File}\"") { UseShellExecute = true }), Icons.Document));
        }
        form.Children.Add(Section("Sync both ways",
            "Battery saves and save states of games that are in the cloud library go up from this PC, and the ones your other devices made come down, matched by the game file's contents. It syncs when Kestrel Lab opens and after you play. If two devices changed the same save, you choose which to keep below.",
            rows.ToArray()));
        foreach (var conflict in _app.SyncConflicts)
        {
            var versions = conflict.Versions.Select(version => Row(
                $"Keep {version.DeviceName}'s", Chevron(version.Files.Count == 0 ? "Deleted" : version.Date.ToLocalTime().ToString("g")),
                () => _app.SyncNow(new Sync.SyncChoice(conflict, version.Id)), Icons.Cloud)).ToArray();
            form.Children.Add(Section(conflict.Title + " · " + Sync.SyncEngine.SlotTitle(conflict.Slot), "Changed on two devices. The other version stays in the sync folder until no device uses it.", versions));
        }
    }

    // Wi-Fi sync: this PC serves a sync folder that paired iPhones use like a cloud folder.
    private void BuildWifiSync(StackPanel form)
    {
        var settings = _app.Settings;
        if (settings.WifiSync && Sync.WifiSyncServer.VpnIsOn)
            form.Children.Add(KTheme.Body("A VPN is on. It can make Wi-Fi sync many times slower or stop it. Turn it off on this PC and the phone while they sync.", 14, FontWeight.SemiBold)
                .With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(16, 0); }));
        var on = new ToggleSwitch { IsChecked = settings.WifiSync, OnContent = null, OffContent = null };
        on.IsCheckedChanged += (_, _) =>
        {
            settings.WifiSync = on.IsChecked == true;
            settings.Save();
            try
            {
                if (settings.WifiSync) { Sync.WifiSyncServer.NoteLists(settings.SyncDeviceId); Sync.WifiSyncServer.Start(); } else Sync.WifiSyncServer.Stop();
            }
            catch (Exception error)
            {
                settings.WifiSync = false;
                settings.Save();
                _app.Window.ShowToast("Couldn't start Wi-Fi sync: " + error.Message);
            }
            Build();
        };
        var rows = new List<Control> { Row("Wi-Fi sync with iPhone", on, () => on.IsChecked = !(on.IsChecked == true), Icons.Cloud) };
        var server = Sync.WifiSyncServer.Running;
        if (settings.WifiSync && server != null)
        {
            rows.Add(Row(server.Code is string code ? "Pairing code: " + code : "Pair a phone", Chevron(server.Code != null ? "Valid 5 minutes" : ""), () =>
            {
                server.NewCode();
                Build();
            }, Icons.Key));
        }
        form.Children.Add(Section("Wi-Fi sync",
            "Syncs with the iPhone app over your home network, no cloud account needed. Turn it on, press Pair a phone, and type the code on the iPhone in Settings › Cloud Sync › Your PC (Wi-Fi). Paired phones are listed under Devices below. The folder it serves is " + Sync.WifiSyncServer.Folder + ". Windows may ask to let Kestrel Lab through the firewall on private networks.",
            rows.ToArray()));
    }

    private async System.Threading.Tasks.Task ChooseSyncFolder()
    {
        var folders = await Pick.FoldersAsync(_app.Window, new FolderPickerOpenOptions { Title = "Choose sync folder" });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        _app.Settings.SyncFolder = path;
        _app.Settings.Save();
        Build();
    }

    // MARK: Licenses

    private void BuildLicenses(StackPanel form)
    {
        var notice = Path.Combine(AppContext.BaseDirectory, "about", "NOTICE.txt");
        var text = File.Exists(notice) ? File.ReadAllText(notice) : "NOTICE.txt is missing from this copy of Kestrel Lab.";
        var body = KTheme.Body(text, 12, opacity: 0.85);
        body.FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");
        form.Children.Add(KTheme.GlassCard(body.Pad(16, 14, 16, 14), 14));
    }

    // MARK: Building blocks

    /// The main page's group bubbles; the chosen one is filled.
    private Control CategoryChips()
    {
        var chips = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var category in Categories)
        {
            // Each tab with its icon, as on the iPhone.
            var glyph = category switch
            {
                "Display" => Icons.Sparkle, "Playing" => Icons.Play, "Library" => Icons.Grid, "Controls" => Icons.Controller,
                "Data" => Icons.Drive, _ => Icons.Info,
            };
            var label = UI.HStack(7, KTheme.Icon(glyph, 13), KTheme.Display(category, 14, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
            label.VerticalAlignment = VerticalAlignment.Center;
            var chip = KTheme.Capsule(label, category == _category ? KTheme.Brand : KTheme.Tint(0.1), 36, 16);
            if (category == _category) chip.Glowing(); else chip.Glass();
            chip.Tap(() => ShowCategory(category));
            chip.Margin = new Thickness(4);
            chip.Cursor = new Cursor(StandardCursorType.Hand);
            chips.Children.Add(chip);
        }
        return chips;
    }

    private void ShowCategory(string category)
    {
        if (category == _category) return;
        _category = category;
        _focus = 0;
        Build();
        _scroll.Offset = default;
    }

    private static readonly Dictionary<string, Bitmap> EffectSamples = new();

    /// A sample picture (original pixel art made for Kestrel Lab, the iPhone app's) with a screen effect over it, as it
    /// looks over a game of that kind of console.
    private static (Control view, ScreenEffectOverlay overlay) EffectPreview(string caption, string file, int width, int height, GameSystem system, ScreenEffect effect)
    {
        if (!EffectSamples.TryGetValue(file, out var bitmap))
            EffectSamples[file] = bitmap = new Bitmap(AssetLoader.Open(new Uri("avares://KestrelLab/Assets/" + file)));
        return EffectPreview(caption, bitmap, width, height, system, effect);
    }

    /// The effect previews show a game's own picture instead of the samples (Show game picture).
    private static bool _effectGamePicture;

    /// The picture of the newest save state (manual or automatic) of the game played last in `group`, as iOS
    /// ScreenEffectSamples.gamePicture; null when none of those games has a saved picture.
    private (Bitmap picture, GameSystem system)? EffectGamePicture(HashSet<GameSystem> group)
    {
        try
        {
            foreach (var game in _app.Library.Games.Where(g => g.LastPlayedAt != null && group.Contains(g.System)).OrderByDescending(g => g.LastPlayedAt).Take(6))
            {
                // Only games that have saved: Slots makes the folder it looks in.
                if (!Directory.Exists(Path.Combine(AppPaths.States, game.Id.ToString().ToUpperInvariant()))) continue;
                foreach (var slot in Emulation.SaveStateStore.Timeline(game.Id).Take(4))
                {
                    if (!File.Exists(slot.ThumbnailPath)) continue;
                    var picture = new Bitmap(slot.ThumbnailPath);
                    if (picture.PixelSize.Width > 0 && picture.PixelSize.Height > 0) return (picture, game.System);
                }
            }
        }
        catch (Exception error) { Log.Write("effect preview: " + error.Message); }
        return null;
    }

    private static (Control view, ScreenEffectOverlay overlay) EffectPreview(string caption, Bitmap bitmap, int width, int height, GameSystem system, ScreenEffect effect)
    {
        // 210 high, as the iPhone's; a game's own wide picture is kept within 300 wide.
        var shown = Math.Min(210.0, 300.0 * height / width);
        var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
        var overlay = new ScreenEffectOverlay { Effect = effect };
        overlay.SetSource(width, height, system);
        var screen = new Grid { Width = Math.Round(width * shown / height), Height = shown, Children = { image, overlay } };
        var framed = new Border { Child = screen, CornerRadius = new CornerRadius(10), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center };
        var label = KTheme.Body(caption, 12, opacity: 0.55).With(t => t.HorizontalAlignment = HorizontalAlignment.Center);
        return (UI.VStack(8, framed, label), overlay);
    }

    private static Control Section(string? header, string? footer, params Control[] rows)
    {
        var card = new StackPanel();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0) card.Children.Add(new Border { Height = 1, Background = KTheme.Tint(0.08), Margin = new Thickness(16, 0, 0, 0) });
            card.Children.Add(rows[i]);
        }
        var stack = new StackPanel { Spacing = 6, Tag = new SectionText(header, footer, rows) };
        if (header != null) stack.Children.Add(KTheme.Body(header.ToUpperInvariant(), 12, FontWeight.SemiBold, 0.55).Pad(16, 0, 16, 0));
        if (rows.Length > 0) stack.Children.Add(new Border { Child = card, CornerRadius = new CornerRadius(14) }.Glass()); // not clipped: the focused row's glow spills out
        if (footer != null) stack.Children.Add(KTheme.Body(footer, 12, opacity: 0.55).Pad(16, 0, 16, 0));
        return stack;
    }

    private Control Row(string title, Control? accessory, Action action, string? glyph = null, Control? content = null)
    {
        var dock = new DockPanel { MinHeight = 44, Margin = new Thickness(16, 0) };
        if (accessory != null)
        {
            accessory.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(accessory, Dock.Right);
            dock.Children.Add(accessory);
        }
        var label = KTheme.Body(title, 15);
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.VerticalAlignment = VerticalAlignment.Center;
        // The iOS settings tint each row's icon teal (.tealIcon).
        dock.Children.Add(content ?? (glyph == null ? label : UI.HStack(12, KTheme.Icon(glyph, 16, new SolidColorBrush(KTheme.V)), label)));
        var ring = new FocusRing(dock, 14, 1.0, 2) { Tag = title, Invoke = action };
        // Narrator: the row is a button named by its title; a switch, picker or field in it is named the same.
        ring.Named(title);
        if (accessory is ToggleSwitch or ComboBox or Slider or TextBox or CheckBox) accessory.Named(title);
        _focusables.Add((ring, action));
        ring.Tapped += (_, e) =>
        {
            // Let switches, check boxes, pickers and fields take their own clicks: a click on one is not also the
            // row's (a check box in a row was ticked by its click, then unticked again by the row's).
            if (e.Source is Visual source && accessory != null && (source == accessory || accessory.IsVisualAncestorOf(source)) && OwnClick(source, accessory)) return;
            _focus = Math.Max(0, _focusables.FindIndex(f => f.ring == ring));
            action();
        };
        ring.Cursor = new Cursor(StandardCursorType.Hand);
        return ring;
    }

    /// Whether a click at `source` belongs to a control inside the row's accessory, up to the accessory itself.
    private static bool OwnClick(Visual source, Control accessory)
    {
        for (Visual? at = source; at != null; at = at.GetVisualParent())
        {
            if (at is Avalonia.Controls.Primitives.ToggleButton or ToggleSwitch or ComboBox or TextBox or Slider or Button) return true;
            if (at == accessory) break;
        }
        return false;
    }

    /// A row's content with a smaller second line.
    private static Control Titled(string title, string detail)
    {
        var text = UI.VStack(2, KTheme.Body(title, 15).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis), KTheme.Body(detail, 12.5, opacity: 0.6));
        text.Margin = new Thickness(0, 8);
        return text;
    }

    private static Control Labeled(string title, string value)
    {
        var dock = new DockPanel { MinHeight = 44, Margin = new Thickness(16, 8), Tag = title };
        var right = KTheme.Body(value, 14, opacity: 0.55);
        right.TextAlignment = TextAlignment.Right;
        right.MaxWidth = 380;
        right.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        var label = KTheme.Body(title, 15);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 12, 0);
        dock.Children.Add(label);
        return dock;
    }

    private static Control Chevron(string value) => UI.HStack(8,
        KTheme.Body(value, 14, opacity: 0.55).With(t => { t.TextWrapping = TextWrapping.NoWrap; t.VerticalAlignment = VerticalAlignment.Center; }),
        KTheme.Body("›", 18, opacity: 0.4).With(t => t.VerticalAlignment = VerticalAlignment.Center));

    private static void OpenFolder(string folder) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    private static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    // MARK: Controller

    private void UpdateFocus(bool scroll = true)
    {
        for (var i = 0; i < _focusables.Count; i++) _focusables[i].ring.Focused = i == _focus && _app.Pad.IsConnected;
        if (scroll && _focus < _focusables.Count) UI.ScrollToCenter(_scroll, _focusables[_focus].ring);
    }

    public void Activate()
    {
        _app.Pad.Push("settings", Handle);
        _app.ScanChanged += OnScanChanged;
        _app.Pad.ConnectionChanged += OnPadChanged;
    }

    /// A controller plugged in or out: the Controls page names buttons for the one in hand.
    private void OnPadChanged()
    {
        if (_capturing == null && _capturingPad == null) Build();
    }

    public void Deactivate()
    {
        StopCapture();
        _app.Pad.Pop("settings");
        _app.ScanChanged -= OnScanChanged;
        _app.Pad.ConnectionChanged -= OnPadChanged;
    }

    public void Refresh() => Build();

    private void PadSearch()
    {
        var box = _detail == null ? _search : _detail == HelpPage ? _helpSearch : _detail == ControlsPage ? _consoleSearch : _detail == GameFilesPage ? _filesSearchBox : CloudPicking ? _cloudSearchBox : null;
        if (box?.IsEffectivelyVisible != true) return;
        box.Focus();
        PadKeyboard.Open(box);
    }

    private void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.up: _focus = Math.Max(0, _focus - 1); UpdateFocus(); break;
            case PadCommand.down: _focus = Math.Min(_focusables.Count - 1, _focus + 1); UpdateFocus(); break;
            case PadCommand.confirm: if (_focus < _focusables.Count) _focusables[_focus].action(); break;
            case PadCommand.back: GoBack(); break;
            // The search box on the pages that have one: the settings, the consoles and the cloud's games.
            case PadCommand.secondary: PadSearch(); break;
            case PadCommand.nextTab when CloudPicking: _focus = _cloudBarFocus + 1; UpdateFocus(); break;
            case PadCommand.previousTab or PadCommand.nextTab when _detail == null && !Searching:
                var at = Array.IndexOf(Categories, _category) + (command == PadCommand.nextTab ? 1 : -1);
                ShowCategory(Categories[(at + Categories.Length) % Categories.Length]);
                break;
        }
    }

    private void ShowCopied() => _app.Window.ShowToast("Copied: paste it into your message");
}

/// The developer's address and a report's details (the iPhone's DeveloperContact and DiagnosticReport). Counts only.
public static class DeveloperContact
{
    public const string Email = "breaklinedev@gmail.com";

    public static string Details(AppModel app)
    {
        var counts = app.Library.Games.GroupBy(g => g.System).OrderByDescending(g => g.Count()).Select(g => $"{g.Key.Tag()} {g.Count()}");
        var pads = app.Pad.Seats.Select(s => s.Name).Where(n => n.Length > 0).ToList();
        string free;
        try { free = Game.FormatBytes(new DriveInfo(Path.GetPathRoot(AppPaths.Root)!).AvailableFreeSpace); } catch (Exception) { free = "?"; }
        var memory = Game.FormatBytes(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        return string.Join("\n", new[]
        {
            "Kestrel Lab " + AppVersion.Full,
            $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture} · {Environment.ProcessorCount} threads · {memory} memory",
            $"Language {System.Globalization.CultureInfo.CurrentUICulture.Name} · region {System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName}",
            "Games: " + (app.Library.Games.Count == 0 ? "none" : string.Join(", ", counts)),
            "Controllers: " + (pads.Count == 0 ? "none" : string.Join(", ", pads)),
            $"Free space {free}",
        });
    }

    /// A crash report's email: its summary, cut to what a mail link can carry.
    public static string MailTo(Emulation.CrashReport report)
    {
        var summary = report.Summary.Length > 1500 ? report.Summary[..1500] + "\n…" : report.Summary;
        var body = "Anything to add? What were you doing when it happened?\n\n\n\n— Crash report —\n" + summary;
        return $"mailto:{Email}?subject={Uri.EscapeDataString(report.Subject)}&body={Uri.EscapeDataString(body)}";
    }

    public static string MailTo(bool problem, AppModel app)
    {
        var subject = problem ? $"Kestrel Lab for Windows problem report ({AppVersion.Full})" : $"Kestrel Lab for Windows feedback ({AppVersion.Full})";
        var opening = problem ? "What happened, and what were you doing just before? Which game and console?" : "Your idea or suggestion:";
        var body = opening + "\n\n\n\n— Details, to help with the reply —\n" + Details(app);
        return $"mailto:{Email}?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}";
    }

}
