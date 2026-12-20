using Avalonia.VisualTree;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// A game's page, laid out as the iOS GameDetailView is in landscape: the cover and quick actions on the left; the
/// system pill, title, detail pills, Play and the game's buttons on the right.
public sealed partial class GameDetailView : IPage
{
    private readonly AppModel _app;
    private readonly Game _game;
    private readonly Border _root;
    private readonly List<(FocusRing ring, Action action)> _focusables = new();
    private int _focus;

    private Border? _frame;
    public Control View => _frame ??= KTheme.Lifted(_root);

    public GameDetailView(AppModel app, Game game)
    {
        _app = app;
        _game = game;
        _root = new Border
        {
            CornerRadius = new CornerRadius(28),
            ClipToBounds = true,
            MaxWidth = 1100,
            MaxHeight = 760,
            Margin = new Thickness(32),
            BorderBrush = KTheme.Tint(0.16),
            BorderThickness = new Thickness(1),
            BoxShadow = KTheme.SheetShadow,
        };
        // Shrink's progress: its own cell's words while it runs, the whole page when it starts or ends.
        var shrinking = _app.Shrinking == game.Id;
        void OnShrink()
        {
            var now = _app.Shrinking == _game.Id;
            if (now != shrinking) { shrinking = now; Rebuild(); }
            else if (now && _shrinkLabel != null) _shrinkLabel.Text = ShrinkText;
        }
        _root.AttachedToVisualTree += (_, _) => _app.ShrinkChanged += OnShrink;
        _root.DetachedFromVisualTree += (_, _) => _app.ShrinkChanged -= OnShrink;
        Build();
    }

    private TextBlock? _shrinkLabel;
    private string ShrinkText => $"Shrinking… {_app.ShrinkProgress * 100:0}% (stop)";

    private void Build()
    {
        _focusables.Clear();
        var game = _game;
        var background = new Grid();
        // The game's colours behind everything (iOS blurs the artwork there).
        background.Children.Add(new Border { Background = new SolidColorBrush(KTheme.Graphite) });
        background.Children.Add(new Border { Background = game.System.Gradient(), Opacity = 0.35 });
        background.Children.Add(new Border { Background = KTheme.Vertical((KTheme.Graphite.Opacity(0.55), 0), (KTheme.Graphite.Opacity(0.85), 1)) });

        // MARK: Left: the cover and the secondary row.
        // The frame takes the picture's own shape (a SteamGridDB cover is 2:3, a Switch case taller), so a cover never sits
        // between tinted bands; the console's box shape when there's no picture.
        // Settings › Display › Game page artwork: the wide art instead, at its own shape.
        // Automatic: the wide art when the game has a full wide picture (a landscape image, not a cover), else the box art.
        // A game's own Cover style (its Artwork menu) wins over Settings'.
        var style = CoverStyle;
        var wideArt = style switch
        {
            "wide" => true,
            "automatic" => CoverArt.LoadWide(game) is { PixelSize: { Width: > 0, Height: > 0 } wideSize } && (double)wideSize.Width / wideSize.Height >= 1.5,
            _ => false,
        };
        var tallArt = style == "tall";
        var aspect = wideArt ? ArtKind.wide.AspectRatio() : (tallArt ? CoverArt.LoadTall(game) : CoverArt.Load(game)) is { PixelSize: { Width: > 0, Height: > 0 } size }
            ? Math.Clamp((double)size.Width / size.Height, 0.5, 1.6)
            : tallArt ? ArtKind.portrait.AspectRatio() : ArtKind.box.AspectRatio(game.System);
        var coverWidth = wideArt ? 520 : Math.Min(400 * aspect, 440);
        var cover = new Border
        {
            Width = coverWidth, Height = coverWidth / aspect,
            CornerRadius = new CornerRadius(14), ClipToBounds = true,
            Child = new GameArtwork(game, showsTitle: true, showsSystemTag: false, wide: wideArt, exact: true, tall: tallArt),
            BorderBrush = KTheme.Tint(0.18), BorderThickness = new Thickness(1),
            BoxShadow = KTheme.Shadow(Colors.Black.Opacity(0.5), 24, 12),
        };
        var secondary = new UniformGrid { Rows = 1, Margin = new Thickness(-6, 0) };
        if (!_app.Locked)
        {
            secondary.Children.Add(Focusable(SecondaryTile(game.IsFavorite ? "Favorited" : "Favorite", game.IsFavorite ? Icons.StarFill : Icons.Star),
                () => { _app.Library.ToggleFavorite(game); Rebuild(); }, 18, 1.04).Pad(6, 0, 6, 0));
            secondary.Children.Add(Focusable(SecondaryTile("Show file", Icons.Folder), ShowFile, 18, 1.04).Pad(6, 0, 6, 0));
            secondary.Children.Add(Focusable(SecondaryTile("Remove", Icons.Trash), Remove, 18, 1.04).Pad(6, 0, 6, 0));
        }
        var left = UI.VStack(12, cover, secondary);
        left.Width = Math.Max(coverWidth, 280);
        // At the top: the buttons beside it can be several screens long.
        left.VerticalAlignment = VerticalAlignment.Top;

        // MARK: Right: title, details, Play, buttons.
        var pill = KTheme.Capsule(UI.HStack(4,
                KTheme.Body(game.System.Name().ToUpperInvariant(), 12, FontWeight.Heavy).With(t => { t.TextWrapping = TextWrapping.NoWrap; t.LetterSpacing = 1.2; t.VerticalAlignment = VerticalAlignment.Center; }),
                KTheme.Icon(Icons.ChevronUpDown, 8)),
            KTheme.Brand, 24, 9);
        pill.HorizontalAlignment = HorizontalAlignment.Left;
        var title = KTheme.Display(game.DisplayTitle, 26);
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxLines = 3;
        var titleBlock = UI.VStack(6, pill, title);

        var chips = new WrapPanel();
        void Chip(string glyph, string text)
        {
            var label = UI.HStack(6, KTheme.Icon(glyph, 12, KTheme.Tint(0.85)), KTheme.Body(text, 12, FontWeight.Medium, 0.85).With(t => t.TextWrapping = TextWrapping.NoWrap));
            chips.Children.Add(new Border
            {
                Child = label, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(14),
                Background = KTheme.Tint(0.1), Margin = new Thickness(0, 0, 6, 6),
            });
        }
        Chip(Icons.Clock, game.LastPlayedAt is DateTime played ? $"Played {Relative(played)}" : "Not played yet");
        if (game.System.SupportsSaveStates())
        {
            var saves = SaveStateStore.Slots(game.Id).Count;
            Chip(Icons.SaveState, saves == 0 ? "No saves" : saves == 1 ? "1 save" : $"{saves} saves");
        }
        if (game.TotalPlaySeconds > 0) Chip(Icons.Hourglass, $"{Game.PlaytimeText(game.TotalPlaySeconds)} played");
        Chip(Icons.Drive, game.SizeText);
        if (game.MoreDiscs is { Count: > 0 } discs) Chip(Icons.Disc, $"{discs.Count + 1} discs");
        if (game.FactsText is string facts) Chip(Icons.Info, facts);
        if (!string.IsNullOrEmpty(game.Developer)) Chip(Icons.Code, game.Developer!);
        Chip(Icons.Calendar, $"Added {game.AddedAt.ToLocalTime():MMM d, yyyy}");
        // Checked against No-Intro or Redump (GameVerification): a check when it matches, "Unverified" when it isn't listed.
        var verified = GameVerification.For(game);
        if (verified is { Status: VerifyStatus.verified or VerifyStatus.notInDatabase })
        {
            Chip(verified.Status == VerifyStatus.verified ? Icons.Check : Icons.Info, verified.Status == VerifyStatus.verified ? "Verified" : "Unverified");
            ToolTip.SetTip(chips.Children[^1], GameVerification.Describe(verified));
        }

        var playable = CoreCatalog.CanPlay(game.System);
        var playLabel = UI.HStack(8, KTheme.Icon(Icons.Play, 16), KTheme.Display("Play", 18).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        playLabel.HorizontalAlignment = HorizontalAlignment.Center;
        playLabel.VerticalAlignment = VerticalAlignment.Center;
        var playButton = new Border
        {
            Child = playLabel, MinHeight = 56, CornerRadius = new CornerRadius(18),
            Background = KTheme.Brand, Opacity = playable ? 1 : 0.5,
        };
        if (playable) playButton.Glowing();
        var play = Focusable(playButton, () => _ = _app.PlayAsync(game), 18, 1.03);
        _focus = _focusables.Count - 1;

        var cells = new UniformGrid { Columns = 2, Margin = new Thickness(-5) };
        // The game page's buttons in sections (not in kid mode, which has a few): a small heading over each one's grid.
        var sections = new List<(string Title, UniformGrid Grid)>();
        UniformGrid Section(string title)
        {
            var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-5) };
            sections.Add((title, grid));
            return grid;
        }
        if (_app.Locked)
        {
            // Kid mode: playing, its achievements and its manual.
            if (Emulation.Achievements.Available && Emulation.Achievements.ConsoleId(game.System) != null)
                cells.Children.Add(Focusable(Cell("Achievements", Icons.StarFill), () =>
                    _app.Window.ShowSheet(new AchievementsView(game, () => _app.Window.ShowSheet(new GameDetailView(_app, _game)), _app)), 18, 1.03).Pad(5, 5, 5, 5));
            if (Manuals.Find(game) != null)
                cells.Children.Add(Focusable(Cell("Manual", Icons.Document), OpenManual, 18, 1.03).Pad(5, 5, 5, 5));
        }
        else
        {
            var external = Emulation.ExternalEmulator.For(game.System);
            // In sections, each under a small heading: what playing it needs, its saves, its place in the library,
            // how it looks, and its file.
            cells = Section("Play");
            // First, where it's seen: "Play online with a friend" (the iPhone's game page has it near the top too).
            AddPlayOnlineCell(cells, game);
            if (GameSettingsView.Supports(game))
                cells.Children.Add(Focusable(Cell(GameCheats.For(game.Id).Count(c => c.Enabled) is > 0 and var on ? $"Game settings · {on} cheat{(on == 1 ? "" : "s")} on" : "Game settings", Icons.Sliders),
                    () => _app.Window.ShowSheet(new GameSettingsView(_app, _game)), 18, 1.03).Pad(5, 5, 5, 5));
            // The console's buttons and keys (iOS: the game page's Controls row). Xbox 360 and PS3 games use their
            // emulator's own controller settings.
            // Its menu picks the profile this game uses (iOS controlsMenu), or opens the console's controls.
            if (external == null || external.InProcess)
            {
                Control? controlsCell = null;
                controlsCell = Focusable(Cell($"Controls · {_app.Controls.ActiveName(game.System, game.Id)}", Icons.Controller), () =>
                {
                    var menu = ControlsMenu(_app, game);
                    if (ControllerManager.UsingPad)
                    {
                        _ = PadList.MenuAsync(_app.Window, "Controls", menu).ContinueWith(_ => Dispatcher.UIThread.Post(Rebuild));
                        return;
                    }
                    menu.Closed += (_, _) => Dispatcher.UIThread.Post(Rebuild);
                    menu.Open(controlsCell!);
                }, 18, 1.03);
                cells.Children.Add(controlsCell.Pad(5, 5, 5, 5));
            }
            // RetroAchievements (the iPhone's game page row): what the game had the last time it was played signed in.
            if (Emulation.Achievements.Available && Emulation.Achievements.ConsoleId(game.System) != null)
            {
                var record = Emulation.Achievements.Record(game.Id);
                var achievementsTitle = record is { Achievements.Count: > 0 } r ? $"Achievements · {r.Achievements.Count(a => a.Unlocked)} of {r.Achievements.Count}" : "Achievements";
                cells.Children.Add(Focusable(Cell(achievementsTitle, Icons.StarFill), () =>
                    _app.Window.ShowSheet(new AchievementsView(game, () => _app.Window.ShowSheet(new GameDetailView(_app, _game)), _app)), 18, 1.03).Pad(5, 5, 5, 5));
            }
            // Online through community servers (Settings › Playing › Online): this game's own choice.
            if (Emulation.OnlinePlay.ConsoleOf(game.System) != null)
                cells.Children.Add(Focusable(Cell(Emulation.OnlinePlay.IsOn(game.System, game.Id) ? "Community servers · on" : "Community servers · off", Icons.Wifi), () => _ = ChooseOnlineAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            // The same game from another region or of another revision: each keeps its own saves and settings.
            if (_app.Settings.GroupVersions && DiscSets.Versions(game, _app.Library.Games) is { Count: > 1 } editions)
            {
                var at = editions.IndexOf(game);
                cells.Children.Add(Focusable(Cell($"{DiscSets.VersionLabel(game)} · version {at + 1} of {editions.Count}", Icons.Sync),
                    () => _app.Window.ShowSheet(new GameDetailView(_app, editions[(at + 1) % editions.Count])), 18, 1.03).Pad(5, 5, 5, 5));
            }
            cells = Section("Saves");
            // Every save state, from this PC and the others, to start the game from (Texel 1.0.6's Saves screen); a state
            // file can be imported there too.
            if (game.System.SupportsSaveStates() && SaveStateStore.Timeline(game.Id).Count is var states)
                cells.Children.Add(Focusable(Cell(states > 0 ? $"Save states · {states}" : "Save states", Icons.SaveState), () => _app.Window.ShowSheet(new GameSavesView(_app, _game)), 18, 1.03).Pad(5, 5, 5, 5));
            var versions = SaveVault.Versions(game.Id).Count;
            cells.Children.Add(Focusable(Cell(versions == 0 ? "Save history" : $"Save history · {versions}", Icons.History), () => _app.Window.ShowSheet(new SaveHistoryView(_app, _game)), 18, 1.03).Pad(5, 5, 5, 5));
            // Exporting, importing and the folder, in one list (they were five cells with look-alike names).
            cells.Children.Add(Focusable(Cell("Export or import saves", Icons.Drive), () => _ = MoveSavesAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            // Switch: this game's saved graphics pipelines (the iPhone's "Clear this game's graphics cache").
            if (game.System == GameSystem.nintendoSwitch)
                cells.Children.Add(Focusable(Cell(_confirmCache ? $"Delete this game's graphics cache ({Game.FormatBytes(_cacheSize)})? Choose again" : "Clear this game's graphics cache", Icons.Trash),
                    () => _ = ClearGraphicsCacheAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            // Memory cards and console save files: PS2 cards, Dreamcast VMUs, GameCube card saves, a 3DS save (GameSaveFilesView).
            if (GameSaveFilesView.Supports(game.System))
                cells.Children.Add(Focusable(Cell(GameSaveFilesView.CellTitle(game.System), Icons.Drive), () => _app.Window.ShowSheet(new GameSaveFilesView(_app, _game)), 18, 1.03).Pad(5, 5, 5, 5));
            cells = Section("Library");
            // Collections (the iPhone's CollectionMenu on the game page) and the game's year, genre and players.
            var inLists = _app.Library.Collections.Count(c => c.GameIds.Contains(game.Id));
            Control? listsCell = null;
            listsCell = Focusable(Cell(inLists == 0 ? "Add to a collection" : inLists == 1 ? "In 1 collection" : $"In {inLists} collections", Icons.List), () =>
            {
                var source = HomeView.CollectionsItem(_app, game);
                var entries = source.Items.Cast<object>().ToList();
                source.Items.Clear();
                var menu = new ContextMenu();
                foreach (var entry in entries) menu.Items.Add(entry);
                menu.Closed += (_, _) => _app.Window.ShowSheet(new GameDetailView(_app, _game));
                menu.Open(listsCell!);
            }, 18, 1.03);
            cells.Children.Add(listsCell.Pad(5, 5, 5, 5));
            cells.Children.Add(Focusable(Cell("Desktop shortcut", Icons.Play), () =>
            {
                try { DesktopShortcut.Create(_game); _app.Window.ShowToast("On your desktop: it opens this game"); }
                catch (Exception error) { Models.Log.Write("shortcut: " + error.Message); _app.Window.ShowToast("Couldn't make the shortcut"); }
            }, 18, 1.03).Pad(5, 5, 5, 5));
            if (SteamShortcuts.Available)
            {
                var waiting = _app.Settings.SteamPending.TryGetValue(game.Id, out _);
                cells.Children.Add(Focusable(Cell(waiting ? "Waiting for Steam to exit" : SteamShortcuts.Has(game.Id) ? "Remove from Steam" : "Add to Steam", Icons.Controller), () =>
                {
                    _app.ToggleSteam(_game);
                    _app.Window.ShowSheet(new GameDetailView(_app, _game));
                }, 18, 1.03).Pad(5, 5, 5, 5));
            }
            cells.Children.Add(Focusable(Cell("Rename", Icons.Pencil), () => _ = RenameAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            cells.Children.Add(Focusable(Cell("Year, genre, developer", Icons.Info), () => _ = EditFactsAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            // Not for a game kept as a folder (PS3, PS Vita): those are always what they are.
            if (File.Exists(game.Path) && game.System is not (GameSystem.ps3 or GameSystem.vita))
                cells.Children.Add(Focusable(Cell("Change console", Icons.Controller), () => _ = ChangeConsoleAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            cells = Section("Look and manual");
            // The Artwork menu (the iPhone's artworkMenu): change any shape, this game's Cover style, back to automatic.
            cells.Children.Add(Focusable(Cell(_resettingArt ? "Resetting the artwork…" : "Artwork", Icons.Photo), () => _ = ArtworkMenuAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            cells.Children.Add(CoverArt.PathFor(game) != null
                ? Focusable(Cell("Plain cover", Icons.Close), UsePlainCover, 18, 1.03).Pad(5, 5, 5, 5)
                : Focusable(Cell("Find box art", Icons.Search), () => _app.Window.ShowSheet(new CoverPickerView(_app, _game, ArtKind.box)), 18, 1.03).Pad(5, 5, 5, 5));
            // The game's manual: opens in the reader, or picks one to add (the iPhone's Manual menu).
            if (Manuals.Find(game) != null)
            {
                cells.Children.Add(Focusable(Cell("Manual", Icons.Document), OpenManual, 18, 1.03).Pad(5, 5, 5, 5));
                cells.Children.Add(Focusable(Cell("Choose another manual…", Icons.Folder), () => _ = AddManualAsync(), 18, 1.03).Pad(5, 5, 5, 5));
                if (Manuals.Chosen(game) != null)
                    cells.Children.Add(Focusable(Cell("Match by name instead", Icons.Restart), MatchManualByName, 18, 1.03).Pad(5, 5, 5, 5));
                if (Manuals.HasCopy(game))
                    cells.Children.Add(Focusable(Cell("Remove manual", Icons.Close), () => { Manuals.Remove(game); Rebuild(); }, 18, 1.03).Pad(5, 5, 5, 5));
            }
            else
            {
                if (ScreenScraper.IsReady && ScreenScraper.SystemId(game.System, game.Path) != null)
                    cells.Children.Add(_findingManual
                        ? Focusable(Cell("Looking for the manual…", Icons.Search), () => { }, 18, 1.03).Pad(5, 5, 5, 5)
                        : Focusable(Cell("Find manual online", Icons.Search), () => _ = FindManualAsync(), 18, 1.03).Pad(5, 5, 5, 5));
                cells.Children.Add(Focusable(Cell("Add manual", Icons.Document), () => _ = AddManualAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            }
            // HD texture packs (iOS: Add HD texture pack): a folder is linked, a .zip unpacked.
            if (TexturePacks.Supports(game.System))
            {
                if (TexturePacks.HasPack(game))
                    cells.Children.Add(Focusable(Cell("Remove HD textures", Icons.Close), () =>
                    {
                        try { TexturePacks.Remove(game); _app.Window.ShowToast("HD texture pack removed"); }
                        catch (Exception error) { _app.Window.ShowToast("Couldn't remove it: " + error.Message); }
                        Rebuild();
                    }, 18, 1.03).Pad(5, 5, 5, 5));
                else if (_choosingPack)
                {
                    // One question, then one picker: a pack comes as a folder or as a .zip.
                    cells.Children.Add(Focusable(Cell("Pack folder", Icons.Folder), () => { _choosingPack = false; _ = AddTexturePackAsync(zip: false); }, 18, 1.03).Pad(5, 5, 5, 5));
                    cells.Children.Add(Focusable(Cell("Pack .zip file", Icons.Document), () => { _choosingPack = false; _ = AddTexturePackAsync(zip: true); }, 18, 1.03).Pad(5, 5, 5, 5));
                    cells.Children.Add(Focusable(Cell("Cancel", Icons.Close), () => { _choosingPack = false; Rebuild(); }, 18, 1.03).Pad(5, 5, 5, 5));
                }
                else cells.Children.Add(Focusable(Cell("Add HD textures", Icons.Photo), () => { _choosingPack = true; Rebuild(); }, 18, 1.03).Pad(5, 5, 5, 5));
            }
            cells = Section("Game file");
            cells.Children.Add(Focusable(Cell("Game file", Icons.Folder), ShowFile, 18, 1.03).Pad(5, 5, 5, 5));
            if (GameVerification.Covers(game.System))
                cells.Children.Add(Focusable(Cell(_verifying ? "Checking the file…" : verified == null ? "Verify game file" : "Check the file again", Icons.Check),
                    () => _ = VerifyAsync(), 18, 1.03).Pad(5, 5, 5, 5));
            // How does it run? (iOS CompatibilityCard): the frame rate last measured and a report email.
            cells.Children.Add(Focusable(Cell(CompatibilityReportView.CellTitle(game), Icons.Speed), () => _app.Window.ShowSheet(new CompatibilityReportView(_app, game)), 18, 1.03).Pad(5, 5, 5, 5));
            // Disc images their console's core also reads compressed.
            if (_app.Shrinking == game.Id)
            {
                var cell = Cell(ShrinkText, Icons.Drive);
                _shrinkLabel = LabelOf(cell, ShrinkText);
                cells.Children.Add(Focusable(cell, _app.StopShrinking, 18, 1.03).Pad(5, 5, 5, 5));
            }
            else if (Emulation.DiscShrink.For(game).Plan is { } shrink)
                cells.Children.Add(Focusable(Cell($"Shrink to {shrink.Name}", Icons.Drive), () => _ = _app.ShrinkAsync(game), 18, 1.03).Pad(5, 5, 5, 5));
            // Consoles whose updates, DLC and saves are files of their own: they go where the emulator looks.
            if (game.System is GameSystem.xbox360 or GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 or GameSystem.ps3 or GameSystem.wiiu or GameSystem.n3ds)
                cells.Children.Add(Focusable(Cell(game.System == GameSystem.xbox360 ? "Add updates, DLC or saves" : "Add updates or DLC", Icons.Plus),
                    () => _ = AddContentAsync(), 18, 1.03).Pad(5, 5, 5, 5));
        }

        var notice = playable ? null : KTheme.Body(CoreCatalog.Unplayable(game.System), 13, opacity: 0.65);
        // An arcade set without all its ROMs, its parent or its disc: said here, read off the window's thread.
        if (game.System == GameSystem.arcade && notice == null)
        {
            var missing = notice = KTheme.Body("", 13, opacity: 0.75);
            missing.TextWrapping = TextWrapping.Wrap;
            missing.IsVisible = false;
            _ = Task.Run(() => ArcadeSets.Missing(game)).ContinueWith(task => Dispatcher.UIThread.Post(() =>
            {
                if (task.Status != TaskStatus.RanToCompletion || task.Result is not string text) return;
                missing.Text = text;
                missing.IsVisible = true;
            }));
        }
        var setup = SetupNotice(game, playable);
        Control buttons = cells;
        if (sections.Count > 0)
        {
            var list = UI.VStack(6);
            foreach (var (heading, group) in sections.Where(x => x.Grid.Children.Count > 0))
            {
                list.Children.Add(KTheme.Body(heading.ToUpperInvariant(), 11, FontWeight.Heavy, opacity: 0.6)
                    .With(t => { t.LetterSpacing = 1.2; t.Margin = new Thickness(4, list.Children.Count == 0 ? 2 : 14, 0, 2); }));
                list.Children.Add(group);
            }
            buttons = list;
        }
        var right = UI.VStack(12, titleBlock, chips, play, notice, setup, buttons);
        right.MaxWidth = 520;
        right.VerticalAlignment = VerticalAlignment.Center;

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(24, 56, 24, 24) };
        Grid.SetColumn(right, 1);
        right.Margin = new Thickness(24, 0, 0, 0);
        columns.Children.Add(left);
        columns.Children.Add(right);
        var scroll = _scroll = new ScrollViewer { Content = columns, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        background.Children.Add(scroll);

        // A close button, top left (the landscape sheet has one on iOS).
        var close = new Border
        {
            Child = KTheme.Icon(Icons.Close, 15), Width = 38, Height = 38, CornerRadius = new CornerRadius(19),
            Background = KTheme.Tint(0.14), BorderBrush = KTheme.Tint(0.2), BorderThickness = new Thickness(1),
        };
        var closeRing = Focusable(close, () => _app.Window.CloseSheet(), 19, 1.07);
        closeRing.HorizontalAlignment = HorizontalAlignment.Left;
        closeRing.VerticalAlignment = VerticalAlignment.Top;
        closeRing.Margin = new Thickness(14, 12, 0, 0);
        background.Children.Add(closeRing);

        _root.Child = background;
        SetFocus(_focus);
    }

    /// The text block showing `text` somewhere inside a cell.
    private static TextBlock? LabelOf(Control control, string text) => control switch
    {
        TextBlock block => block.Text == text ? block : null,
        Panel panel => panel.Children.Select(c => LabelOf(c, text)).FirstOrDefault(found => found != null),
        Decorator { Child: { } child } => LabelOf(child, text),
        ContentControl { Content: Control content } => LabelOf(content, text),
        _ => null,
    };

    /// The game page's Controls menu: "Use the <console> profile" or one of the console's profiles for this game
    /// (iOS controlsMenu), and the console's controls in Settings.
    public static ContextMenu ControlsMenu(AppModel app, Game game)
    {
        var controls = app.Controls;
        var chosen = controls.GameChoice(game.System, game.Id);
        var menu = new ContextMenu();
        var follow = new MenuItem { Header = $"Use the {game.System.Name()} profile", ToggleType = MenuItemToggleType.CheckBox, IsChecked = chosen == null };
        follow.Click += (_, _) => ControlProfiles.ChooseForGame(game.Id, null);
        menu.Items.Add(follow);
        foreach (var profile in controls.ProfilesFor(game.System))
        {
            var picked = profile;
            var item = new MenuItem { Header = profile.Name, ToggleType = MenuItemToggleType.CheckBox, IsChecked = chosen?.Id == profile.Id };
            item.Click += (_, _) => ControlProfiles.ChooseForGame(game.Id, picked);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var edit = new MenuItem { Header = $"{game.System.Name()} controls…" };
        edit.Click += (_, _) =>
        {
            var settings = new SettingsView(app, null);
            app.Window.ShowSheet(settings);
            settings.Navigate("Controls:" + game.System.RawValue());
        };
        menu.Items.Add(edit);
        return menu;
    }

    private void Rebuild()
    {
        var focus = _focus;
        var at = _scroll?.Offset ?? default;
        Build();
        SetFocus(focus);
        // The page stays where it was scrolled to, once the new one has its size.
        var scroll = _scroll;
        if (at.Y > 0) Dispatcher.UIThread.Post(() => { if (scroll != null) scroll.Offset = at; }, DispatcherPriority.Loaded);
    }

    private FocusRing Focusable(Control content, Action action, double radius, double scale)
    {
        var ring = new FocusRing(content, radius, scale, 3);
        var index = _focusables.Count;
        ring.Tap(() => { SetFocus(index); action(); });
        ring.Invoke = action;
        _focusables.Add((ring, action));
        return ring;
    }

    private static Control SecondaryTile(string title, string glyph)
    {
        var stack = UI.VStack(6, KTheme.Icon(glyph, 18), KTheme.Body(title, 12).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextWrapping = TextWrapping.NoWrap; }));
        stack.VerticalAlignment = VerticalAlignment.Center;
        var card = KTheme.GlassCard(stack, 18);
        card.MinHeight = 64;
        return card;
    }

    private static Control Cell(string title, string glyph)
    {
        var row = UI.HStack(10, KTheme.Icon(glyph, 17), KTheme.Body(title, 14, FontWeight.SemiBold).With(t => { t.TextWrapping = TextWrapping.NoWrap; t.VerticalAlignment = VerticalAlignment.Center; }));
        row.VerticalAlignment = VerticalAlignment.Center;
        row.Margin = new Thickness(16, 0);
        var card = KTheme.GlassCard(row, 18);
        card.MinHeight = 52;
        return card;
    }

    private static string Relative(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return "now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min. ago";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} hr. ago";
        if (span.TotalDays < 2) return "yesterday";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} days ago";
        return utc.ToLocalTime().ToString("MMM d");
    }

    private void ShowFile()
    {
        if (!File.Exists(_game.Path)) { _app.Window.ShowToast("The game's file isn't where it was added from"); return; }
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_game.Path}\"") { UseShellExecute = true });
    }


    private bool _findingManual;

    /// Looks the game up on ScreenScraper (iOS "Find manual online"); the cell says so while it runs.
    private bool _verifying;

    /// Checks the game file against No-Intro or Redump and says what it found.
    private async Task VerifyAsync()
    {
        if (_verifying) return;
        _verifying = true;
        Rebuild();
        try
        {
            var result = await GameVerification.VerifyAsync(_game);
            if (result.Status != VerifyStatus.notInDatabase || !await _app.OfferMovesAsync(new[] { _game }))
                _app.Window.ShowToast(GameVerification.Describe(result));
        }
        catch (Exception error) { _app.Window.ShowToast("Couldn't check it: " + error.Message); }
        _verifying = false;
        Rebuild();
    }

    private async Task FindManualAsync()
    {
        if (_findingManual) return;
        _findingManual = true;
        Rebuild();
        var (pdf, region, problem) = await ScreenScraper.ManualAsync(_game);
        _findingManual = false;
        if (pdf != null)
        {
            await Task.Run(() => Manuals.SaveDownloaded(_game, pdf));
            _app.Window.ShowToast(region.Length > 0 ? $"Manual found ({region.ToUpperInvariant()})" : "Manual found");
        }
        else _app.Window.ShowToast(problem?.Message ?? "No manual found.");
        Rebuild();
    }

    /// Title updates, DLC and (Xbox 360) save packages for this game: read like any added file, so each goes where its
    /// emulator looks (Xenia's content folder, Ryujinx's add-ons, RPCS3's install) rather than into the library.
    private async Task AddContentAsync()
    {
        // The Wii U's are folders (code, content and meta).
        if (_game.System == GameSystem.wiiu)
        {
            var folders = await Pick.FoldersAsync(_app.Window, new FolderPickerOpenOptions { Title = $"Update or DLC folder for {_game.DisplayTitle}" });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is not string folder) return;
            if ((await Task.Run(() => Emulation.WiiUContent.FindIn(folder))).Count == 0)
            {
                _app.Window.ShowToast("That folder isn't a Wii U update or DLC (its code, content and meta folders)");
                return;
            }
            await _app.ImportAsync(new[] { folder });
            Rebuild();
            return;
        }
        var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
        {
            Title = $"Updates and DLC for {_game.DisplayTitle}",
            AllowMultiple = true,
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0) return;
        await _app.ImportAsync(paths);
        Rebuild();
    }

    private async Task ChooseOnlineAsync()
    {
        if (Emulation.OnlinePlay.ConsoleOf(_game.System) is not { } console) return;
        var all = Emulation.OnlinePlay.Current.NoticeAccepted && Emulation.OnlinePlay.EnabledForAll(console);
        var chosen = Emulation.OnlinePlay.GameChoice(_game.Id) switch { null => 0, true => 1, _ => 2 };
        var picked = await PadList.ChooseAsync(_app.Window, Emulation.OnlinePlay.FeatureName(console),
            new[] { $"As in Settings ({(all ? "on" : "off")})", "On for this game", "Off for this game" }, chosen, _game.DisplayTitle);
        if (picked < 0) return;
        if ((picked == 1 || (picked == 0 && all)) && !await SettingsView.AcceptOnlineNoticeAsync(_app.Window)) return;
        Emulation.OnlinePlay.SetGameChoice(_game.Id, picked == 0 ? null : picked == 1);
        Rebuild();
    }

    private async Task ChangeConsoleAsync()
    {
        if (await _app.ChangeConsoleAsync(_game)) _app.Window.ShowSheet(new GameDetailView(_app, _game));
    }

    private void OpenManual() => ManualReaderView.Open(_app, _game, () => _app.Window.ShowSheet(new GameDetailView(_app, _game)));

    /// Forgets the manual chosen for the game: the downloaded one, or a file in the Manuals folder named like the game.
    private void MatchManualByName()
    {
        var now = Manuals.ForgetChoice(_game);
        _app.Window.ShowToast(now != null ? "Using " + Path.GetFileName(now) : "No manual in the Manuals folder matches this game's name");
        Rebuild();
    }

    private async Task AddManualAsync()
    {
        var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
        {
            Title = $"Manual for {_game.DisplayTitle}",
            FileTypeFilter = new[] { new FilePickerFileType("Manuals") { Patterns = Manuals.Extensions.Select(e => "*." + e).ToList() } },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        try
        {
            await Task.Run(() => Manuals.Add(_game, path));
            _app.Window.ShowToast("Manual added");
        }
        catch (Exception error) { _app.Window.ShowToast("Couldn't add the manual: " + error.Message); }
        Rebuild();
    }

    /// A texture pack folder (or .zip) for this game. Named by the game's ID, or not: then it goes under the ID read
    /// from the game file.
    /// Showing "Pack folder" and "Pack .zip file" in place of "Add HD textures".
    private bool _choosingPack;

    private async Task AddTexturePackAsync(bool zip)
    {
        string? path;
        if (zip)
        {
            var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions
            {
                Title = $"HD texture pack for {_game.DisplayTitle} (.zip)",
                FileTypeFilter = new[] { new FilePickerFileType("Texture packs") { Patterns = new[] { "*.zip" } } },
            });
            path = files.FirstOrDefault()?.TryGetLocalPath();
        }
        else
        {
            var folders = await Pick.FoldersAsync(_app.Window, new FolderPickerOpenOptions
            {
                Title = $"HD texture pack folder for {_game.DisplayTitle}",
            });
            path = folders.FirstOrDefault()?.TryGetLocalPath();
        }
        if (path == null) { Rebuild(); return; }
        _app.Window.ShowToast("Adding the texture pack…");
        try
        {
            var library = _app.Library.Games.ToList();
            try { await Task.Run(() => TexturePacks.Install(path, _game, library)); }
            catch (TexturePacks.OtherGameException other)
            {
                // Named for another game (iOS: Pack for another game): added under this game's name only if asked.
                if (!await TextPrompt.ConfirmAsync(_app.Window, "Pack for another game",
                        $"This pack is named for {other.Pack}, but {_game.DisplayTitle} is {other.GameName}. Add it to this game anyway?", "Add anyway", "Cancel"))
                {
                    Rebuild();
                    return;
                }
                _app.Window.ShowToast("Adding the texture pack…");
                await Task.Run(() => TexturePacks.Install(path, _game, library, addAnyway: true));
            }
            var prefs = GamePreferences.For(_game.Id);
            if (!prefs.HdTextures) { prefs.HdTextures = true; prefs.Save(_game.Id); }
            _app.Window.ShowToast("HD textures added. They load the next time you start this game.");
        }
        catch (Exception error) { _app.Window.ShowToast(error.Message); }
        Rebuild();
    }


    private static readonly (string key, string title)[] CoverStyles = { ("automatic", "Automatic"), ("wide", "Wide art"), ("box", "Box art"), ("tall", "Tall art") };

    /// This game's Cover style, else Settings'.
    private string CoverStyle => GamePreferences.For(_game.Id).CoverStyle is string own && CoverStyles.Any(c => c.key == own) ? own : _app.Settings.DetailArtMode;

    private bool _resettingArt;

    private async Task ArtworkMenuAsync()
    {
        var own = GamePreferences.For(_game.Id).CoverStyle;
        var styleTitle = CoverStyles.FirstOrDefault(c => c.key == CoverStyle).title ?? "Automatic";
        var choices = new List<string> { "Change artwork…", $"Cover style · {styleTitle}{(own == null ? " (as in Settings)" : "")}" };
        var canReset = CoverArt.HasPicks(_game) && !_resettingArt;
        if (canReset) choices.Add("Reset to automatic artwork");
        var picked = await PadList.ChooseAsync(_app.Window, "Artwork", choices, -1, _game.DisplayTitle);
        if (picked == 0) _app.Window.ShowSheet(new CoverPickerView(_app, _game));
        else if (picked == 1) await ChooseCoverStyleAsync();
        else if (picked == 2 && canReset) await ResetArtAsync();
    }

    private async Task ChooseCoverStyleAsync()
    {
        var prefs = GamePreferences.For(_game.Id);
        var settingsTitle = CoverStyles.FirstOrDefault(c => c.key == _app.Settings.DetailArtMode).title ?? "Automatic";
        var choices = new[] { $"As in Settings ({settingsTitle})" }.Concat(CoverStyles.Select(c => c.title)).ToList();
        var chosen = prefs.CoverStyle is string own ? Array.FindIndex(CoverStyles, c => c.key == own) + 1 : 0;
        var picked = await PadList.ChooseAsync(_app.Window, "Cover style", choices, chosen, _game.DisplayTitle);
        if (picked < 0) return;
        prefs.CoverStyle = picked == 0 ? null : CoverStyles[picked - 1].key;
        prefs.Save(_game.Id);
        // Wide and tall art are looked up now when the game has none yet.
        if (CoverStyle is "wide" or "automatic" && CoverArt.NeedsWide(_game, retryMisses: true)) await CoverArt.FetchWideAsync(_game);
        else if (CoverStyle == "tall" && !File.Exists(CoverArt.PortraitPath(_game)) && !CoverArt.Declined(_game)) await CoverArt.FetchPortraitAsync(_game);
        ArtChanged();
    }

    private async Task ResetArtAsync()
    {
        _resettingArt = true;
        Rebuild();
        int? found;
        try { found = await CoverArt.ResetAsync(_game); }
        catch (Exception error) { Models.Log.Write("covers: reset: " + error.Message); found = null; }
        _resettingArt = false;
        _app.Window.ShowToast(found switch
        {
            null => "Couldn't reach the box art database or SteamGridDB. Your artwork wasn't changed.",
            0 => "No automatic artwork found; the plain cover is shown.",
            _ => "Automatic artwork restored.",
        });
        ArtChanged();
    }

    private void UsePlainCover()
    {
        var plain = CoverArt.UseGenerated(_game);
        _app.Window.ShowToast(plain ? "Using the plain cover" : "A picture beside the game's file is still used. Move or rename it to remove it.");
        ArtChanged();
    }

    private void ArtChanged()
    {
        _app.Library.NotifyChanged();
        Rebuild();
    }

    private bool _confirmCache;
    private long _cacheSize;

    /// Shows the size and asks first; the game rebuilds its cache once, stuttering on its next start.
    private async Task ClearGraphicsCacheAsync()
    {
        try
        {
            var title = await Task.Run(() => ConsoleSaves.GameId(_game));
            if (title == null) { _app.Window.ShowToast("Kestrel Lab couldn't read this game's title ID"); return; }
            var size = await Task.Run(() => SwitchHost.GraphicsCacheSize(title));
            if (size == 0) { _confirmCache = false; Rebuild(); _app.Window.ShowToast("This game has no graphics cache yet"); return; }
            if (!_confirmCache) { _confirmCache = true; _cacheSize = size; Rebuild(); return; }
            _confirmCache = false;
            await Task.Run(() => SwitchHost.ClearGraphicsCache(title));
            _app.Window.ShowToast($"Cleared {Game.FormatBytes(size)}. The next start stutters once while it is rebuilt.");
        }
        catch (Exception error) { _confirmCache = false; _app.Window.ShowToast(error.Message); }
        Rebuild();
    }

    private async Task ExportSaveAsync()
    {
        var source = Emulation.EmulatorSession.BatteryFile(_game);
        var card = _game.System == GameSystem.ps1;
        var file = await Pick.SaveAsync(_app.Window, new FilePickerSaveOptions
        {
            Title = card ? $"Memory card of {_game.DisplayTitle}" : $"Save of {_game.DisplayTitle}",
            SuggestedFileName = Path.GetFileNameWithoutExtension(_game.Path) + (card ? ".mcr" : ".srm"),
        });
        if (file is not string path) return;
        try
        {
            File.Copy(source, path, overwrite: true);
            _app.Window.ShowToast("Saved " + Path.GetFileName(path));
        }
        catch (Exception error) { _app.Window.ShowToast("Couldn't export: " + error.Message); }
    }

    /// Replaces the game's save with a file (.srm, .sav, .mcr…). A save that exists is replaced only after a second
    /// click; a PlayStation card must be a whole 128 KB card, and another console's save the size of the one it replaces.
    private async Task ImportSaveAsync(bool replaces)
    {
        if (_app.Playing == _game.Id) { _app.Window.ShowToast("Close the game first: it would write over the imported save"); return; }
        if (replaces && await PadList.ChooseAsync(_app.Window, "Replace the save that is here?", ["Replace it (it is kept in Save history)", "Cancel"]) != 0) return;
        var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions { Title = $"Save for {_game.DisplayTitle}" });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        try
        {
            if (SaveImport.Problem(_game, path) is string problem) { _app.Window.ShowToast(problem); return; }
            await Task.Run(() => { SaveVault.KeepBefore(_game, "Before importing"); SaveImport.Replace(_game, path); });
            _app.Window.ShowToast("Imported. The game uses it the next time it starts.");
            Rebuild();
        }
        catch (Exception error) { _app.Window.ShowToast("Couldn't import: " + error.Message); }
    }

    /// The one Saves cell for moving saves: export, import, or the folder, whichever this console has.
    private async Task MoveSavesAsync()
    {
        var external = Emulation.ExternalEmulator.For(_game.System);
        var choices = new List<(string Label, Func<Task> Run)>();
        if (StoresSaves(_game.System))
        {
            choices.Add(("Export saves (a ZIP for another PC or phone)", ExportStorageAsync));
            choices.Add(("Import saves (a ZIP made with Export saves)", ImportStorageAsync));
        }
        else if (external == null && _game.System != GameSystem.nintendoSwitch)
        {
            var card = _game.System == GameSystem.ps1;
            var hasSave = SaveImport.TakesSaves(_game.System) && File.Exists(Emulation.EmulatorSession.BatteryFile(_game));
            if (hasSave) choices.Add((card ? "Export memory card" : "Export save", ExportSaveAsync));
            choices.Add((card ? "Import memory card" : "Import save", () => ImportSaveAsync(hasSave)));
        }
        choices.Add((external != null ? $"Open the {external.Name} folder" : "Open the saves folder", () => { OpenSaves(); return Task.CompletedTask; }));
        var picked = await PadList.ChooseAsync(_app.Window, "Export or import saves", choices.Select(c => c.Label).ToList());
        if (picked >= 0 && picked < choices.Count) await choices[picked].Run();
    }

    /// Consoles whose saves are in their own storage, found by the game's ID (ConsoleSaves).
    private static bool StoresSaves(GameSystem system) => system is GameSystem.gamecube or GameSystem.wii or GameSystem.psp
        or GameSystem.vita or GameSystem.wiiu or GameSystem.ps3 or GameSystem.nintendoSwitch or GameSystem.n3ds;

    private async Task ExportStorageAsync()
    {
        try
        {
            if (!await Task.Run(() => Emulation.ConsoleSaves.UnitsOf(_game).Count > 0)) { _app.Window.ShowToast("No saves on this PC for this game yet"); return; }
            var file = await Pick.SaveAsync(_app.Window, new FilePickerSaveOptions
            {
                Title = $"Saves of {_game.DisplayTitle}",
                SuggestedFileName = Path.GetFileNameWithoutExtension(_game.Path) + " saves.zip",
            });
            if (file is not string path) return;
            var count = await Task.Run(() => Emulation.ConsoleSaves.Export(_game, path));
            _app.Window.ShowToast(count > 0 ? "Saved " + Path.GetFileName(path) : "No saves on this PC for this game yet");
        }
        catch (Exception error) { _app.Window.ShowToast("Couldn't export: " + error.Message); }
    }

    /// Puts an exported ZIP's saves in place (or a GameCube .gci). The ones here are kept in Save history first.
    private async Task ImportStorageAsync()
    {
        if (_app.Playing == _game.Id) { _app.Window.ShowToast("Close the game first: it would write over the imported save"); return; }
        var files = await Pick.FilesAsync(_app.Window, new FilePickerOpenOptions { Title = $"Saves for {_game.DisplayTitle}" });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path) return;
        if (_app.Playing == _game.Id) { _app.Window.ShowToast("Close the game first: it would write over the imported save"); return; }
        try
        {
            // A .gci: the GameCube page asks which card region and slot it goes to.
            if (_game.System == GameSystem.gamecube && SaveImport.IsGci(path)) { _app.Window.ShowSheet(new GameSaveFilesView(_app, _game, path)); return; }
            else if (!Emulation.ConsoleSaves.IsExport(path)) { _app.Window.ShowToast("That isn't a ZIP made with Export saves"); return; }
            else await Task.Run(() => Emulation.ConsoleSaves.Import(_game, path));
            _app.Window.ShowToast("Imported. Any save that was here is in Save history.");
            Rebuild();
        }
        catch (Exception error) { _app.Window.ShowToast("Couldn't import: " + error.Message); }
    }

    private void OpenSaves()
    {
        // Xbox 360 and PS3: the emulator's own folder (its saves, settings and logs).
        var folder = Emulation.ExternalEmulator.For(_game.System)?.DataFolder ?? SaveStateStore.Directory(_game.Id);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    private void Remove()
    {
        _app.Library.Remove(_game);
        _app.Window.CloseSheet();
        _app.Window.ShowToast("Removed from your library. The file is still in its folder.");
    }

    private void SetFocus(int index)
    {
        if (_focusables.Count == 0) return;
        _focus = Math.Clamp(index, 0, _focusables.Count - 1);
        for (var i = 0; i < _focusables.Count; i++) _focusables[i].ring.Focused = i == _focus && _app.Pad.IsConnected;
    }

    private ScrollViewer? _scroll;

    /// Scrolls the page so a controller's button is in sight, with some of what is round it. Back to the very top, where
    /// the title is, when the button shows from there.
    private void ShowFocused()
    {
        if (_scroll is not { Content: Control page } scroll) return;
        var ring = _focusables[_focus].ring;
        var tall = scroll.Viewport.Height;
        // The close button isn't part of what scrolls.
        if (!page.IsVisualAncestorOf(ring) || ring.TranslatePoint(default, page) is not Point corner) { scroll.Offset = default; return; }
        var top = corner.Y + page.Margin.Top;
        var bottom = top + ring.Bounds.Height;
        var y = scroll.Offset.Y;
        if (bottom + 24 <= tall) y = 0;
        else if (bottom + 64 > y + tall) y = bottom + 64 - tall;
        else if (top - 64 < y) y = top - 64;
        scroll.Offset = new Vector(0, Math.Clamp(y, 0, Math.Max(0, scroll.Extent.Height - tall)));
    }

    /// The nearest button that way on the page, as it looks; the same one when there is none.
    private int Toward(PadCommand way)
    {
        Rect At(int i)
        {
            var ring = _focusables[i].ring;
            return new Rect(ring.TranslatePoint(default, _root) ?? default, ring.Bounds.Size);
        }
        var from = At(_focus);
        var best = _focus;
        var least = double.MaxValue;
        for (var i = 0; i < _focusables.Count; i++)
        {
            if (i == _focus) continue;
            var to = At(i);
            var across = way is PadCommand.left or PadCommand.right;
            // How far past this one's edge it starts, then how far it is out of line (nothing when they overlap).
            var ahead = way switch
            {
                PadCommand.right => to.X - from.Right, PadCommand.left => from.X - to.Right,
                PadCommand.down => to.Y - from.Bottom, _ => from.Y - to.Bottom,
            };
            // The rings sit a few pixels into each other's margins.
            if (ahead < -12) continue;
            var aside = across
                ? Math.Max(0, Math.Max(to.Y - from.Bottom, from.Y - to.Bottom))
                : Math.Max(0, Math.Max(to.X - from.Right, from.X - to.Right));
            // Not from far down the page to the cover's buttons at its top.
            if (across && aside > 300) continue;
            var centre = across ? Math.Abs(to.Center.Y - from.Center.Y) : Math.Abs(to.X - from.X);
            var cost = Math.Max(0, ahead) + aside * 4 + centre * 0.1;
            if (cost < least) { least = cost; best = i; }
        }
        return best;
    }

    public void Activate() => _app.Pad.Push("detail", Handle);

    public void Deactivate() => _app.Pad.Pop("detail");

    public void Refresh() { }

    private void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.up or PadCommand.left or PadCommand.down or PadCommand.right:
                SetFocus(Toward(command));
                _focusables[_focus].ring.Focused = true;
                ShowFocused();
                break;
            case PadCommand.confirm:
                _focusables[_focus].action();
                break;
            case PadCommand.favorite:
                _app.Library.ToggleFavorite(_game);
                Rebuild();
                break;
            case PadCommand.back:
                _app.Window.CloseSheet();
                break;
        }
    }

    /// The player's own year, genre and players (the iPhone's GameFactsEditor); an empty field is cleared.
    /// The name shown in the library (Texel's rename): the file keeps its own name. Empty goes back to the game's name.
    private async Task RenameAsync()
    {
        var game = _game;
        var name = await TextPrompt.AskAsync(_app.Window, "Rename", $"Shown in your library. Leave it empty for \"{game.Title}\".", game.CustomTitle ?? game.Title);
        if (name == null) return;
        name = name.Trim();
        game.CustomTitle = name.Length == 0 || name == game.Title ? null : name[..Math.Min(name.Length, 120)];
        _app.Library.NotifyChanged();
        _app.Window.ShowSheet(new GameDetailView(_app, _game));
    }

    private async Task EditFactsAsync()
    {
        var game = _game;
        var answers = await FactsPrompt.AskAsync(_app.Window, "About this game", new[]
        {
            ("Release year", game.ReleaseYear?.ToString() ?? ""),
            ("Genre", game.Genre ?? ""),
            ("Number of players", game.Players?.ToString() ?? ""),
            ("Developer", game.Developer ?? ""),
        }, 1, _app.Library.GenresInLibrary);
        if (answers == null) return;
        int? year = int.TryParse(answers[0].Trim(), out var y) && y is >= 1950 and <= 2100 ? y : null;
        int? players = int.TryParse(answers[2].Trim(), out var n) && n is >= 1 and <= 64 ? n : null;
        _app.Library.SetFacts(game, year, answers[1], players, answers[3]);
        _app.Window.ShowSheet(new GameDetailView(_app, _game));
    }
}
