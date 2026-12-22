using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The app's shared state and its navigation (iOS AppModel): the library, settings, controllers and what is on screen.
public sealed partial class AppModel
{
    public LibraryStore Library { get; } = LibraryStore.Load();
    public AppSettings Settings { get; } = AppSettings.Load();
    public ControllerManager Pad { get; } = new();
    /// What each controller button and keyboard key does, per console.
    public ControlProfiles Controls { get; } = ControlProfiles.Load();
    public MenuAudio Audio { get; }
    public MainWindow Window { get; }

    /// Rumble and the library's order, from Settings.
    public void ApplyPlaySettings()
    {
        ControllerManager.RumbleScale = Settings.Rumble ? Math.Clamp(Settings.RumbleStrength, 0.1, 1) : 0;
        Models.LibraryStore.SortOrder = Settings.LibrarySort;
    }

    /// Wii motion's DSU server and Recenter buttons, from Settings.
    public void ApplyMotionSettings()
    {
        Emulation.DsuClient.Host = Settings.DsuHost;
        Emulation.DsuClient.Port = Settings.DsuPort;
        Emulation.EmulatorSession.RecenterButtons = Settings.RecenterCombo;
        ApplyPlaySettings();
        Emulation.DsuClient.Restart();
    }

    // MARK: Two-way Cloud Sync (Sync/SyncEngine.cs)

    public bool Syncing { get; private set; }
    public string? SyncStatus { get; private set; }
    /// How far the games being sent or downloaded are, 0...1 (null: no bar).
    public double? SyncFraction { get; private set; }

    /// Whether a sync folder is in Google Drive (for desktop): BIOS and firmware go both ways with every sync there.
    private static bool OnGoogleDrive(string folder)
    {
        try
        {
            var full = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            return Sync.CloudFiles.Find().Any(p => p.Name == "Google Drive" && full.StartsWith(Path.GetFullPath(p.Folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception) { return false; }
    }

    /// Stops the sync under way (Settings › Cloud Sync › Stop sync): it ends at its next step, and what it already put
    /// in place stays.
    private CancellationTokenSource? _syncCancel;
    public void StopSync()
    {
        _syncCancel?.Cancel();
        Sync.SyncLog.Write("stop asked for");
    }

    /// A device whose list has gone from the sync folder, which this PC is still waiting for (null: none).
    public (Guid Id, string? Name)? SyncMissingDevice { get; private set; }

    /// Forgets a device at the next sync: its lists leave the sync folder (Settings › Cloud Sync › Devices).
    public void ForgetDevice(Guid device)
    {
        if (!Settings.SyncForget.Contains(device)) Settings.SyncForget.Add(device);
        Settings.Save();
        SyncChanged?.Invoke();
        SyncNow();
    }

    private Sync.SyncEngine NewEngine(string folder, Guid writer)
    {
        var engine = new Sync.SyncEngine(folder, writer, Environment.MachineName, _syncCancel?.Token ?? CancellationToken.None) { AllSystemFiles = Settings.SyncAllSystemFiles, TexturePackFiles = Settings.SyncTexturePacks, ManualFiles = Settings.SyncManuals,
            SystemFilesEveryTime = OnGoogleDrive(folder), Forget = Settings.SyncForget.ToHashSet() };
        engine.Progress.Report = (text, fraction) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (text != null) SyncStatus = text;
            SyncFraction = fraction;
            SyncChanged?.Invoke();
        });
        return engine;
    }
    public string? SyncProblem { get; private set; }
    public DateTime? LastSync { get; private set; }
    public List<Sync.SyncConflict> SyncConflicts { get; private set; } = new();
    public event Action? SyncChanged;
    private Guid? _playing;
    /// The game being played, if any.
    public Guid? Playing => _playing;

    /// Sends a game to the player's other devices through Cloud Sync, or stops sending it (what's already in the
    /// sync folder stays there).
    public void ToggleSend(Game game)
    {
        if (!Settings.SyncSendGames.Remove(game.Id))
        {
            Settings.SyncSendGames.Add(game.Id);
            if (!Settings.SyncBothWays || Settings.EffectiveSyncFolder == null)
                Window.ShowToast("Turn on Sync saves both ways in Settings › Cloud Sync to send games");
        }
        Settings.Save();
        SyncChanged?.Invoke();
        SyncNow();
    }

    private bool _syncAgain;

    /// One pass in the background. Quiet passes (on launch, after playing) only speak up about a problem or a conflict.
    public async void SyncNow(Sync.SyncChoice? choice = null, bool quiet = false)
    {
        // Asked for while one runs (a game was just closed, say): another follows it.
        if (Syncing) { _syncAgain = true; return; }
        if (!Settings.SyncBothWays || Settings.EffectiveSyncFolder is not string folder) return;
        _syncAgain = false;
        if (Settings.SyncDeviceId == null) { Settings.SyncDeviceId = Guid.NewGuid(); Settings.Save(); }
        var writer = Settings.SyncDeviceId.Value;
        var games = Library.Games.ToList();
        var send = Settings.SyncSendGames.ToHashSet();
        var busy = _playing is Guid id ? new HashSet<Guid> { id } : new HashSet<Guid>();
        var ask = new Sync.SyncAsk
        {
            PlayDevice = Settings.SyncPlayId ??= Guid.NewGuid(), SendFiles = Settings.SyncSendFiles.ToHashSet(), OfferGames = Settings.SyncOfferGames, WantGames = Settings.SyncWantGames.ToHashSet(),
            WantFiles = new Dictionary<string, string>(Settings.SyncWantFiles), Added = Settings.SyncAdded.ToHashSet(),
            PairedPhones = Sync.SyncServed.Hosts(Sync.SyncLibrary.Root(folder)) ? Sync.WifiSyncServer.Phones().Count : 0,
        };
        if (!quiet) _cloudTried.Clear();
        Sync.SyncReady? ready = null;
        Syncing = true;
        SyncProblem = null;
        SyncChanged?.Invoke();
        _syncCancel = new CancellationTokenSource();
        Sync.SyncEngine? engine = null;
        try
        {
            engine = NewEngine(folder, writer);
            engine.PlayingNow = () => _playing;
            var result = await Task.Run(() => engine
                .Run(games, busy, choice, text =>
                {
                    Sync.SyncLog.Write(text);
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => { SyncStatus = text; SyncChanged?.Invoke(); });
                }, send, ask));
            SyncMissingDevice = null;
            foreach (var warning in engine.Warnings.Distinct()) Window.ShowToast("Cloud Sync: " + warning);
            ready = result.Ready;
            _syncAgain |= result.Again;
            // What is here by now isn't asked for any more. Something asked for while this sync ran stays.
            Settings.SyncWantGames.RemoveAll(key => ask.WantGames.Contains(key) && !ready.WantGames.Contains(key));
            foreach (var path in ask.WantFiles.Keys.Where(p => !ready.WantFiles.ContainsKey(p))) Settings.SyncWantFiles.Remove(path);
            Settings.SyncAdded.AddRange(ready.Here.Where(k => !Settings.SyncAdded.Contains(k)).Distinct().ToList());
            Settings.Save();
            CloudInLibrary = ready.InLibrary;
            ApplyPlay(ready.Play);
            SyncOlder = ready.Older;
            SyncConflicts = result.Conflicts;
            LastSync = DateTime.Now;
            if (result.Conflicts.Count > 0) Window.ShowToast("Cloud Sync: choose a save version in Settings › Cloud Sync");
            else if (!quiet || result.Restored > 0)
                Window.ShowToast(result.Restored > 0 ? $"Cloud Sync brought {result.Restored} saves from your other devices" : "Synced");
        }
        catch (OperationCanceledException)
        {
            Sync.SyncLog.Write("sync stopped");
            Window.ShowToast("Sync stopped");
        }
        catch (Exception error)
        {
            SyncProblem = error.Message;
            if (error is Sync.SyncMissingException missing) SyncMissingDevice = (missing.Device, missing.DeviceName);
            Models.Log.Write("cloud sync: " + error);
            Sync.SyncLog.Write("sync FAILED: " + Sync.SyncLog.Describe(error));
            if (!quiet) Window.ShowToast("Cloud Sync: " + error.Message);
        }
        finally
        {
            // The devices whose lists went (even when the pass stopped later on).
            if (engine != null && engine.Forgot.Count > 0)
            {
                Settings.SyncForget.RemoveAll(engine.Forgot.Contains);
                Settings.Save();
            }
            // A pass that stopped later on may have written its lists already.
            await Task.Run(() => Sync.WifiSyncServer.NoteLists(writer));
            _syncCancel?.Dispose();
            _syncCancel = null;
            Syncing = false;
            SyncStatus = null;
            SyncFraction = null;
            SyncChanged?.Invoke();
        }
        if (_syncAgain && _playing == null) SyncNow(quiet: true);
        else if (ready != null) BringReady(ready);
    }

    private Avalonia.Threading.DispatcherTimer? _steamTimer;

    /// Adds a game to Steam's library or takes it out: now when Steam is closed, otherwise once it is.
    public void ToggleSteam(Game game)
    {
        if (!Settings.SteamPending.Remove(game.Id)) Settings.SteamPending[game.Id] = !SteamShortcuts.Has(game.Id);
        Settings.Save();
        if (!Settings.SteamPending.ContainsKey(game.Id)) Window.ShowToast("Left as it was in Steam");
        else if (SteamShortcuts.Running)
            Window.ShowToast($"Exit Steam (Steam menu › Exit) and {game.DisplayTitle} is {(Settings.SteamPending[game.Id] ? "added to" : "removed from")} it by itself");
        UpdateSteam();
    }

    /// What is waiting for Steam to close, and entries that start a build that is gone.
    private void UpdateSteam()
    {
        if (Settings.SteamPending.Count == 0 && !SteamShortcuts.Stale()) { _steamTimer?.Stop(); return; }
        if (SteamShortcuts.Running)
        {
            if (_steamTimer == null)
            {
                _steamTimer = new() { Interval = TimeSpan.FromSeconds(5) };
                _steamTimer.Tick += (_, _) => { if (_playing == null && !SteamShortcuts.Running) UpdateSteam(); };
            }
            _steamTimer.Start();
            return;
        }
        _steamTimer?.Stop();
        var pending = new Dictionary<Guid, bool>(Settings.SteamPending);
        var add = Library.Games.Where(g => pending.GetValueOrDefault(g.Id)).ToList();
        try
        {
            SteamShortcuts.Apply(add, pending.Where(p => !p.Value).Select(p => p.Key).ToList(), Library.Games, Environment.ProcessPath!);
            if (pending.Count > 0)
                Window.ShowToast(add.Count == 0 ? "Removed from Steam" : $"Added {(add.Count == 1 ? add[0].DisplayTitle : add.Count + " games")} to Steam. Open Steam to see {(add.Count == 1 ? "it" : "them")}.");
        }
        catch (Exception error)
        {
            Models.Log.Write("steam: " + error);
            if (pending.Count > 0) Window.ShowToast("Couldn't change Steam's library: " + error.Message);
        }
        Settings.SteamPending.Clear();
        Settings.Save();
    }

    /// Play history from Cloud Sync. This PC's own time only ever grows (it comes back when a game is added again); the
    /// other devices' time is replaced; last played is the latest of all.
    private void ApplyPlay(Dictionary<Guid, Sync.PlayUpdate> updates)
    {
        var changed = false;
        foreach (var game in Library.Games)
        {
            if (!updates.TryGetValue(game.Id, out var update)) continue;
            // Published in tenths of a second.
            if (update.Own > game.PlaySeconds + 0.1) { game.PlaySeconds = update.Own; changed = true; }
            if (Math.Abs(update.Others - game.OtherPlaySeconds) > 0.1) { game.OtherPlaySeconds = update.Others; changed = true; }
            if (update.LastPlayed is DateTime last && last < DateTime.UtcNow.AddMinutes(5)
                && (game.LastPlayedAt is not DateTime here || last > here.ToUniversalTime().AddSeconds(1))) { game.LastPlayedAt = last; changed = true; }
        }
        if (changed) Library.NotifyChanged();
    }

    /// Games of the cloud library this PC already has, as the last sync found them.
    public HashSet<string> CloudInLibrary { get; private set; } = new();
    /// Devices whose version can't ask for files, so this PC's system files are all uploaded.
    public List<string> SyncOlder { get; private set; } = new();
    /// Tried by itself since Kestrel Lab opened or the player last synced: one that fails isn't tried over and over.
    private readonly HashSet<string> _cloudTried = new();

    /// Adds what this PC asked for and what another device sent to it. Not while a game is played: the sync after it does.
    private void BringReady(Sync.SyncReady ready)
    {
        if (_playing != null || Syncing) return;
        var files = ready.Files.Where(f => !_cloudTried.Contains("file:" + f)).ToHashSet();
        var room = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(AppPaths.Root))!).AvailableFreeSpace - (2L << 30);
        var games = new List<Sync.SyncedGame>();
        var noRoom = new List<string>();
        var copies = new List<string>();
        var library = new SameGame.Library(ready.Games.Count > 0 ? Library.Games.ToList() : new());
        foreach (var game in ready.Games.Where(g => !_cloudTried.Contains(g.Key)))
        {
            // Sent by another device, not asked for here, and a copy of a game this PC has (SameGame): it counts as
            // answered, and stays in the cloud library to add by hand.
            if (!Settings.SyncWantGames.Contains(game.Key) && CopyHere(game, library) != null)
            {
                _cloudTried.Add(game.Key);
                if (!Settings.SyncAdded.Contains(game.Key)) { Settings.SyncAdded.Add(game.Key); Settings.Save(); }
                copies.Add(game.Title);
                continue;
            }
            var size = game.Files.Values.Sum(f => f.Size);
            _cloudTried.Add(game.Key);
            if (size > room) { noRoom.Add(game.Title); continue; }
            room -= size;
            games.Add(game);
        }
        foreach (var file in files) _cloudTried.Add("file:" + file);
        if (copies.Count > 0)
            Window.ShowToast($"Not added: {(copies.Count == 1 ? "you already have " + copies[0] : $"you already have {copies.Count} of the games sent")}. Add {(copies.Count == 1 ? "it" : "them")} anyway in Settings › Cloud Sync.");
        if (noRoom.Count > 0)
            Window.ShowToast($"Not enough space for {(noRoom.Count == 1 ? noRoom[0] : noRoom.Count + " games")} your other device sent. Add them later in Settings › Cloud Sync.");
        if (games.Count + files.Count > 0) _ = AddFromCloud(games, files);
        else if (ready.Unread > 0)
            // More of this PC's games to read before the other devices can see them all.
            Avalonia.Threading.DispatcherTimer.RunOnce(() => SyncNow(quiet: true), TimeSpan.FromMinutes(3));
    }

    /// The game here that a cloud game is another copy of (SameGame), or null.
    public static Game? CopyHere(Sync.SyncedGame game, SameGame.Library library) => GameSystems.FromRawValue(game.System) is GameSystem system
        ? library.Find(new Game { Title = game.Title, System = system, Path = game.Launch.Replace('/', Path.DirectorySeparatorChar) }) : null;

    /// Asks the other devices for games and system files they have and haven't uploaded. They come once one of them syncs.
    public bool AskFor(IReadOnlyCollection<string> games, IReadOnlyDictionary<string, string> files)
    {
        if (!Settings.SyncBothWays)
        {
            Window.ShowToast("Turn on Sync saves both ways in Settings › Cloud Sync to ask your other devices for these");
            return false;
        }
        foreach (var key in games)
        {
            if (!Settings.SyncWantGames.Contains(key)) Settings.SyncWantGames.Add(key);
            CloudPickedGames.Remove(key);
        }
        foreach (var (path, hash) in files)
        {
            Settings.SyncWantFiles[path] = hash;
            CloudPickedFiles.Remove(Sync.SyncConsoles.Group(path));
        }
        Settings.Save();
        SyncChanged?.Invoke();
        return true;
    }

    /// Downloads a game another device has into the data folder and adds it to the library.
    public Task DownloadCloudGame(Sync.SyncedGame game) => DownloadCloudGames(new[] { game });

    /// Downloads several cloud games one after another ("2 of 5" in the status), adding each as it arrives. A game
    /// that fails is reported and the rest carry on.
    public Task DownloadCloudGames(IReadOnlyList<Sync.SyncedGame> games) => AddFromCloud(games, new HashSet<string>());

    /// What the player marked in the cloud picker (games by key, system files by SyncConsoles.Group). Kept here, so marks
    /// outlast the page and Settings. What fails to come stays marked.
    public HashSet<string> CloudPickedGames { get; } = new(StringComparer.Ordinal);
    public HashSet<string> CloudPickedFiles { get; } = new(StringComparer.Ordinal);

    /// The marked system files first, then the games.
    public async Task AddFromCloud(IReadOnlyList<Sync.SyncedGame> games, ISet<string> files)
    {
        var asked = games.Count + files.Count;
        if (Syncing || asked == 0 || Settings.EffectiveSyncFolder is not string folder) return;
        if (Settings.SyncDeviceId == null) { Settings.SyncDeviceId = Guid.NewGuid(); Settings.Save(); }
        var writer = Settings.SyncDeviceId.Value;
        Syncing = true;
        _syncCancel = new CancellationTokenSource();
        SyncChanged?.Invoke();
        var done = 0;
        var failed = new List<string>();
        try
        {
            if (files.Count > 0)
                try
                {
                    await Task.Run(() => NewEngine(folder, writer)
                        .DownloadSystemFiles(files, text => Avalonia.Threading.Dispatcher.UIThread.Post(() => { SyncStatus = text; SyncChanged?.Invoke(); })));
                }
                catch (Exception error) { Models.Log.Write("cloud sync system files: " + error); }
            foreach (var file in files)
                if (Sync.SyncConsoles.Installed(file)) { CloudPickedFiles.Remove(file); done++; }
                else failed.Add(Sync.SyncConsoles.Title(file));
            for (var i = 0; i < games.Count; i++)
            {
                var game = games[i];
                var count = games.Count > 1 ? $" ({i + 1} of {games.Count})" : "";
                try
                {
                    var path = await Task.Run(() => NewEngine(folder, writer)
                        .DownloadGame(game, text => Avalonia.Threading.Dispatcher.UIThread.Post(() => { SyncStatus = text + count; SyncChanged?.Invoke(); })));
                    var library = new SameGame.Library(Library.Games.ToList());
                    var before = Library.Games.Select(g => g.Id).ToHashSet();
                    var (added, _) = Library.AddFiles(new[] { path });
                    // A copy that got this far was asked for anyway.
                    foreach (var fresh in Library.Games.Where(g => !before.Contains(g.Id))) fresh.KeepApart = library.Find(fresh) != null;
                    Library.NotifyChanged();
                    _ = Library.HashMissingAsync();
                    done++;
                    CloudPickedGames.Remove(game.Key);
                    if (!Settings.SyncAdded.Contains(game.Key)) { Settings.SyncAdded.Add(game.Key); Settings.Save(); }
                    if (asked == 1) Window.ShowToast(added > 0 ? $"Added {game.Title}" : $"{game.Title} is already in your library");
                }
                catch (OperationCanceledException) { failed.Add(game.Title); break; }
                catch (Exception error)
                {
                    Models.Log.Write("cloud sync download: " + error);
                    failed.Add(game.Title);
                    if (asked == 1) Window.ShowToast("Couldn't download " + game.Title + ": " + error.Message);
                }
            }
            if (asked > 1 || files.Count > 0)
                Window.ShowToast(failed.Count == 0 ? (asked == 1 ? "Added " + Sync.SyncConsoles.Title(files.First()) : files.Count == 0 ? $"Added {done} games" : $"Added {done} games and system files")
                    : $"Added {done} of {asked}. Couldn't download {string.Join(", ", failed)}.");
        }
        finally
        {
            _syncCancel?.Dispose();
            _syncCancel = null;
            Syncing = false;
            SyncStatus = null;
            SyncFraction = null;
            SyncChanged?.Invoke();
        }
        SyncNow(quiet: true);
    }

    public AppModel(MainWindow window)
    {
        Window = window;
        GamePreferences.DefaultAspect = () => Settings.DefaultAspect;
        ApplyMotionSettings();
        // Sets left out of the library count too: a game may need its parent's files.
        ArcadeSets.Library = () => Library.Games.ToList().Where(game => game.System.IsRomSet()).Select(game => game.Path)
            .Concat(Settings.LeftOutGames.ToList().Where(path => Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".7z")).ToList();
        Manuals.Library = () => Library.Games.ToList();
        Audio = new MenuAudio(() => Settings.SoundLevel, () => Settings.MusicLevel);
        Audio.SetTrack(Settings.MenuTrack);
        Audio.MusicChanged();
        Pad.OnCommand = command =>
        {
            if (MenuAudio.CueFor(command) is MenuAudio.Cue cue) Audio.Play(cue);
        };
        Pad.OnMenu = () => Window.TogglePanel();
        Sync.WifiSyncServer.Notice = text => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Window.ShowToast(text);
            // The phone has just published its catalog to the served folder: take its saves now.
            if (text.EndsWith(" synced", StringComparison.Ordinal)) SyncNow(quiet: true);
        });
        // Paired again before the sync that would have dropped its old list: it is wanted now.
        Sync.WifiSyncServer.PhonePaired = id => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Settings.SyncForget.Remove(id)) Settings.Save();
            SyncChanged?.Invoke();
        });
        Sync.WifiSyncServer.PhoneProgressChanged = () => Avalonia.Threading.Dispatcher.UIThread.Post(() => SyncChanged?.Invoke());
        Avalonia.Threading.DispatcherTimer.RunOnce(() => SyncNow(quiet: true), TimeSpan.FromSeconds(5));
        Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = CheckForUpdatesAsync(quiet: true), TimeSpan.FromSeconds(5));
        // Year, genre and players for games not looked up yet (the iPhone's fillMissingFacts).
        Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = Library.FillMissingFactsAsync(), TimeSpan.FromSeconds(30));
        Avalonia.Threading.DispatcherTimer.RunOnce(UpdateSteam, TimeSpan.FromSeconds(8));
        // An Xbox 360 install disc listed as a game by an older version: installed into Xenia, and taken off the list.
        Avalonia.Threading.DispatcherTimer.RunOnce(async () =>
        {
            var discs = Library.Games.Where(g => g.System == GameSystem.xbox360 && File.Exists(g.Path) && Emulation.XboxContent.IsInstallDisc(g.Path)).ToList();
            if (discs.Count == 0) return;
            Window.ShowToast("Installing the Xbox 360 install disc for Xenia… this can take a few minutes");
            var result = await Task.Run(() => Emulation.XboxContent.Install(discs.Select(d => d.Path)));
            foreach (var disc in discs) Library.Games.Remove(disc);
            Library.NotifyChanged();
            Window.ShowToast(result.Problems.Count > 0 ? string.Join("; ", result.Problems) : "Installed the install disc; play the game from its play disc");
        }, TimeSpan.FromSeconds(8));
        Controller.PhonePadServer.Notice = text => Window.ShowToast(text);
        if (Settings.PhoneControllers) Controller.PhonePadServer.Start(Pad);
        if (Settings.WifiSync)
        {
            Sync.WifiSyncServer.NoteLists(Settings.SyncDeviceId);
            try { Sync.WifiSyncServer.Start(); }
            catch (Exception error) { Models.Log.Write("wifi sync: " + error.Message); }
        }
        Library.DiscsFolded += _ => Window.ShowToast("Put the discs of multi-disc games together. Change disc is in the pause menu.");
        Library.DuplicatesRemoved += count => Window.ShowToast(count == 1 ? "Removed a duplicate game" : $"Removed {count} duplicate games");

    }

    // MARK: Kid mode

    /// Kid mode is on: only playing, and the rest asks for the PIN.
    public bool Locked => Settings.KidMode;

    public void SetKidMode(bool on)
    {
        Settings.KidMode = on;
        Settings.Save();
        ApplyKidMode();
        Window.ShowToast(on ? "Kid mode is on. Settings asks for the PIN." : "Kid mode is off. Turn it on again in Settings › Library.");
    }

    /// The games kid mode shows, and the full screen when it is asked to stay open.
    public void ApplyKidMode()
    {
        Library.KidFilter = KidMode.Filter(Settings, Library);
        ApplyWindowMode();
        Library.NotifyChanged();
    }

    /// Full screen for TV mode and for kid mode set to stay open; leaving both goes back to a window.
    public void ApplyWindowMode()
    {
        TvScale.Set(Settings.TvMode);
        var full = Settings.TvMode || (Locked && Settings.KidKiosk);
        if (full && TestScripts.Script == null) Window.WindowState = WindowState.FullScreen;
        else if (!full && Window.WindowState == WindowState.FullScreen) Window.WindowState = WindowState.Normal;
    }

    /// TV mode starts on the console grid, the home made for a controller; the other home can still be chosen.
    public void SetTvMode(bool on)
    {
        Settings.TvMode = on;
        if (on) Settings.Layout = AppSettings.LayoutMode.grid;
        Settings.Save();
        ApplyWindowMode();
        Window.ShowHome();
    }

    /// Finds a game by name with a controller: the on-screen keyboard, then the games that match.
    public async Task SearchGamesAsync()
    {
        if (await TextPrompt.AskAsync(Window, "Search your games", "Part of the name") is not string words || words.Trim().Length == 0) return;
        var found = Library.Shown.Where(g => g.DisplayTitle.Contains(words.Trim(), StringComparison.CurrentCultureIgnoreCase)).OrderBy(g => g.DisplayTitle).ToList();
        if (found.Count == 0) { Window.ShowToast($"No games match \"{words.Trim()}\""); return; }
        var picked = await PadList.ChooseAsync(Window, "Search: " + words.Trim(), found.Select(g => $"{g.DisplayTitle}  ({g.System.Tag()})").ToList());
        if (picked >= 0) OpenGame(found[picked]);
    }

    public async Task CloseAppAsync()
    {
        if (await TextPrompt.ConfirmAsync(Window, "Close Kestrel Lab?", "Back to Windows.", "Close", "Stay")) Window.Close();
    }

    /// Asks for the PIN, turns kid mode off, then goes on.
    public void Unlock(Action then) => Window.ShowSheet(new PinView(this, choosing: false, _ =>
    {
        Window.CloseSheet();
        SetKidMode(false);
        then();
    }));

    /// The home the player chose (Settings › Display › Home layout); a controller, a mouse and the keyboard work in both.
    public bool UsesGrid => Settings.Layout == AppSettings.LayoutMode.grid;

    public void SetLayout(AppSettings.LayoutMode mode)
    {
        Settings.Layout = mode;
        Settings.Save();
        Window.ShowHome();
    }

    public void CycleLayout() => SetLayout(UsesGrid ? AppSettings.LayoutMode.touch : AppSettings.LayoutMode.grid);

    /// Add games: a page offering game files, a folder, or a scan of a whole drive. Nothing is ever copied.
    public Task AddGamesAsync()
    {
        Window.ShowSheet(new SettingsView(this, SettingsView.AddGamesPage));
        return Task.CompletedTask;
    }

    /// The player picks a folder of their own games; it is scanned now and on every launch.
    public async Task AddFolderAsync()
    {
        var folders = await Pick.FoldersAsync(Window, new FolderPickerOpenOptions
        {
            Title = "Add a folder",
            AllowMultiple = true,
        });
        var paths = folders.Select(folder => folder.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await ImportAsync(paths);
    }

    /// The player picks files: games, BIOS and keys, manuals, saves and save states, each read for what it is.
    public async Task AddFilesAsync()
    {
        var known = new FilePickerFileType("Games, BIOS, saves and manuals")
        {
            Patterns = RomIdentifier.KnownExtensions.Concat(Manuals.Extensions)
                .Concat(new[] { "png", "bin", "rom", "bios", "txt", "dat", "pup", "keys", "srm", "sav", "eep", "sra", "fla", "mcr", "mcd", "dsv", "state", "state1", "state2", "state3", "auto" })
                .Concat(new[] { "zip", "7z", "rar", "tar", "gz", "tgz", "xz", "txz", "bz2", "tbz", "tbz2" })
                .Concat(SkinStore.Extensions)
                .Distinct().Select(ext => "*." + ext).ToList(),
        };
        var files = await Pick.FilesAsync(Window, new FilePickerOpenOptions
        {
            Title = "Add files",
            AllowMultiple = true,
            FileTypeFilter = new[] { FilePickerFileTypes.All, known },
        });
        var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await ImportAsync(paths);
    }

    /// Everything brought in by the pickers or dropped on the window, files and folders mixed:
    /// - a folder is added to the library folders (scanned on every launch); its BIOS files, manuals, saves and
    ///   states are picked up too, saves and states only for games that have none yet;
    /// - a file is read for what it is: a game (played from where it is), a BIOS or key file (installed where its
    ///   console looks), a manual, an in-game save (replaces the game's own, which is kept as .bak) or a save state
    ///   (added as a new save).
    /// The free games built into their engines (the iPhone's FreeGames.launchers): a launcher file each in the data
    /// folder's Free Games folder, where the library plays them from. Mr. Boom needs no data, so its launcher is a note;
    /// Jump 'n Bump's is a copy of its game data (cores\jumpbump.dat); DICE's ROM-less games are its own launchers
    /// (cores\dice_launchers\*.dmy, named as DICE knows them).
    public async Task AddFreeGamesAsync()
    {
        var paths = await Task.Run(() =>
        {
            var folder = AppPaths.Ensure(Path.Combine(AppPaths.Root, "Free Games"));
            var made = new List<string>();
            void Write(string name, Func<byte[]?> data)
            {
                var path = Path.Combine(folder, name);
                try
                {
                    if (!File.Exists(path) && data() is byte[] bytes) File.WriteAllBytes(path, bytes);
                    if (File.Exists(path)) made.Add(path);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("free games: " + error.Message); }
            }
            foreach (var (title, ext, core) in new[] { ("Mr. Boom", "mrboom", "mrboom"), ("Craft", "craft", "craft"), ("2048", "2048", "2048") })
                if (File.Exists(Path.Combine(AppPaths.Cores, core + "_libretro.dll")))
                    Write(title + "." + ext, () => global::System.Text.Encoding.UTF8.GetBytes($"Kestrel Lab: {title} is built into its engine.\n"));
            var jumpBump = Path.Combine(AppPaths.Cores, "jumpbump.dat");
            if (File.Exists(jumpBump)) Write("Jump 'n Bump.jnb", () => File.ReadAllBytes(jumpBump));
            var dice = Path.Combine(AppPaths.Cores, "dice_launchers");
            if (Directory.Exists(dice))
                foreach (var launcher in Directory.EnumerateFiles(dice, "*.dmy"))
                    Write(Path.GetFileName(launcher), () => File.ReadAllBytes(launcher));
            return made;
        });
        if (paths.Count == 0) { Window.ShowToast("The free games aren't in this copy of Kestrel Lab"); return; }
        await ImportAsync(paths);
    }

    public async Task ImportAsync(IReadOnlyList<string> paths)
    {
        if (Locked) { Window.ShowToast("Kid mode is on, so files can't be added"); return; }
        // The games this add brings in, for the list to check them in (AddGamesReview).
        var before = Library.Games.Select(game => game.Id).ToHashSet();
        var knownBefore = new HashSet<string>(Library.KnownPaths, StringComparer.OrdinalIgnoreCase);
        var folders = paths.Where(Directory.Exists).ToList();
        var files = paths.Where(File.Exists).ToList();
        var added = 0;
        var unknown = new List<string>();
        var addOnCount = 0;
        // HD texture packs (GameCube and Wii) are linked for Dolphin, not added as game folders.
        var packs = await Task.Run(() => folders.Where(TexturePacks.IsPack).Concat(files.Where(TexturePacks.IsPackArchive)).ToList());
        folders = folders.Except(packs).ToList();
        files = files.Except(packs).ToList();
        var packNotes = new List<string>();
        foreach (var pack in packs)
        {
            try { packNotes.Add($"added the HD texture pack for {await Task.Run(() => TexturePacks.Install(pack, null, Library.Games.ToList()))}"); }
            catch (Exception error) { packNotes.Add(error.Message); }
        }
        // Delta skins (.deltaskin, .manicskin) go to the Skins folder and are chosen for their consoles, as on iPhone.
        var skinFiles = files.Where(SkinStore.IsSkinFile).ToList();
        files = files.Except(skinFiles).ToList();
        foreach (var file in skinFiles)
        {
            try
            {
                var skin = await Task.Run(() => SkinStore.Import(file));
                foreach (var system in skin.Systems) SkinStore.Select(system, skin.Id);
                packNotes.Add($"added the skin {skin.Name} for {string.Join(" and ", skin.Systems.Select(system => system.Name()))}");
            }
            catch (Exception error)
            {
                Log.Write($"skins: {Path.GetFileName(file)}: {error.Message}");
                packNotes.Add(error is SkinStore.ImportException ? error.Message : "That file isn't a skin Kestrel Lab can read.");
            }
        }
        // Wii U updates and DLC are copied into Cemu; a folder that is one isn't a folder of games.
        var wiiU = await Task.Run(() => folders.SelectMany(Emulation.WiiUContent.FindIn).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        if (wiiU.Count > 0)
        {
            Window.ShowToast("Installing for Cemu… this can take a few minutes");
            var result = await Task.Run(() => Emulation.WiiUContent.Install(wiiU));
            if (result.Installed > 0) packNotes.Add(result.Installed == 1 ? "installed the Wii U update or DLC" : $"installed {result.Installed} Wii U updates and DLC");
            packNotes.AddRange(result.Problems);
            folders = folders.Where(folder => !Emulation.WiiUContent.IsAddOn(folder)).ToList();
        }
        // RAR, tar, gzip, xz and bzip2 archives, and zips with a password or a disc game inside, are unpacked into the data
        // folder (Archives) and added like a folder of games.
        var (unpackedFolders, unpackedArchives, archiveNotes) = await UnpackArchivesAsync(files);
        files = files.Except(unpackedArchives).ToList();
        folders.AddRange(unpackedFolders);
        packNotes.AddRange(archiveNotes);
        foreach (var folder in folders)
        {
            if (!IsUnpacked(folder) && !Settings.LibraryFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                Settings.LibraryFolders.Add(folder);
                Settings.Save();
            }
            var known = KnownForScans();
            added += Library.Add(await Task.Run(() => Library.FindNew(folder, known)));
            // Xbox 360 title updates and DLC in the folder go to Xenia with the files.
            files.AddRange(await Task.Run(() => Emulation.XboxContent.FindIn(folder)));
            // 3DS updates and DLC likewise, into the 3DS core's SD card.
            files.AddRange(await Task.Run(() => FilesIn(folder).Where(Emulation.N3dsContent.IsAddOn).ToList()));
        }
        // Games first, so saves and manuals in the same drop find the games they belong to.
        var gameFiles = files.Where(path => SystemFile.Recognise(path) == null && !Manuals.IsManual(path) && !SaveImport.Handles(path)).ToList();
        if (gameFiles.Any(Emulation.Ps3Packages.IsPackage))
            Window.ShowToast("Installing the PS3 package with RPCS3… this can take a few minutes");
        else if (gameFiles.Any(Emulation.N3dsContent.IsAddOn))
            Window.ShowToast("Installing the 3DS update or DLC… a large one can take a few minutes");
        else if (gameFiles.Any(Emulation.XboxContent.IsInstallDisc))
            Window.ShowToast("Installing the Xbox 360 install disc for Xenia… this can take a few minutes");
        if (gameFiles.Count > 0)
        {
            var (count, notGames) = await Task.Run(() => Library.AddFiles(gameFiles));
            addOnCount = Library.AddOnsAdded;
            added += count;
            unknown.AddRange(notGames);
        }
        // An arcade set the core here doesn't have: said, rather than asking which console it's for.
        foreach (var file in unknown.ToList())
            if (await Task.Run(() => ArcadeSets.NotIncluded(file)) is string absent) { packNotes.Add(absent); unknown.Remove(file); }
        // Files that don't say which console they're for: the player knows.
        var (placed, skipped) = await AskConsolesAsync(unknown);
        added += placed;
        unknown = unknown.Except(skipped).Where(file => !Library.KnownPaths.Contains(file, StringComparer.OrdinalIgnoreCase)).ToList();
        // The new games, to check before they join the library (the iPhone's list before adding).
        added = Math.Max(0, added - await ReviewNewGamesAsync(before, gameFiles.Count(knownBefore.Contains)));
        Library.NotifyChanged();
        var extras = await Task.Run(() =>
        {
            var fromFiles = ImportExtras(files.Except(gameFiles), quietUnmatched: false, replaceSaves: true);
            var inFolders = folders.SelectMany(FilesIn).Where(file => Manuals.IsManual(file) || SystemFile.Recognise(file) != null || SaveImport.Handles(file));
            var fromFolders = ImportExtras(inFolders, quietUnmatched: true, replaceSaves: false);
            return fromFiles.Summary + fromFolders.Summary;
        });
        extras += await PlaceManualsAsync();
        var parts = new List<string>();
        if (gameFiles.Count > 0 || folders.Count > 0)
            parts.Add(added == 0 ? (folders.Count > 0 ? "no new games" : skipped.Count + unknown.Count > 0 ? "no games added" : "already in your library") : added == 1 ? "added 1 game" : $"added {added} games");
        if (addOnCount > 0) parts.Add(addOnCount == 1 ? "kept the update or DLC with its game" : $"kept {addOnCount} updates and DLC with their games");
        if (unknown.Count == 1) parts.Add($"nothing here plays {Path.GetFileName(unknown[0])}");
        else if (unknown.Count > 1) parts.Add($"{unknown.Count} files not recognised");
        parts.AddRange(packNotes);
        parts.AddRange(Library.Ps3InstallProblems);
        // A PS Vita package added without its licence asks for its zRIF next, so it isn't left out with a log line.
        var unlicensed = gameFiles.Where(file => Emulation.VitaPackages.IsPackage(file) && Library.VitaInstallProblems.Any(problem =>
            problem.StartsWith(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase) && problem.Contains("needs its licence"))).ToList();
        parts.AddRange(Library.VitaInstallProblems.Where(problem => !problem.Contains("needs its licence")));
        var text = string.Join("; ", parts) + extras;
        text = text.TrimStart(';', ' ');
        Window.ShowToast(text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : "Nothing to add");
        _ = Library.HashMissingAsync();
        FetchCovers();
        FindNewManuals();
        foreach (var package in unlicensed) await InstallVitaWithZrifAsync(package);
    }

    /// The consoles that open a file: the one its type names first, if any, and the rest by name.
    private static List<GameSystem> ConsolesFor(string file)
    {
        var possible = RomIdentifier.PossibleSystems(file);
        var named = RomIdentifier.FromExtension(Path.GetExtension(file));
        return possible.OrderBy(s => s == named ? 0 : 1).ThenBy(s => s.Name(), StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// Asks which console each file is for, once for all the files of a type. Returns how many were added, and the files
    /// the player chose to leave out; a file nothing here opens is in neither.
    private async Task<(int added, List<string> skipped)> AskConsolesAsync(IReadOnlyList<string> files)
    {
        var added = 0;
        var skipped = new List<string>();
        foreach (var type in files.GroupBy(f => Path.GetExtension(f).ToLowerInvariant()))
        {
            var waiting = new Queue<List<string>>();
            waiting.Enqueue(type.ToList());
            while (waiting.Count > 0)
            {
                var group = waiting.Dequeue();
                var consoles = await Task.Run(() => ConsolesFor(group[0]));
                if (consoles.Count == 0) continue;
                var many = group.Count > 1;
                var extra = new List<string>();
                if (many) extra.Add("Ask for each file");
                extra.Add(many ? "Don't add these files" : "Don't add this file");
                var picked = await PadList.ChooseAsync(Window, many ? $"Which console are these {group.Count} {type.Key} files for?" : "Which console is this for?",
                    consoles.Select(c => c.Name()).Concat(extra).ToList(), note: many ? string.Join(", ", group.Take(4).Select(Path.GetFileName)) + (group.Count > 4 ? "…" : "") : Path.GetFileName(group[0]));
                if (picked >= 0 && picked < consoles.Count)
                    added += await Task.Run(() => group.Count(file => Library.AddFileAs(file, consoles[picked])));
                else if (many && picked == consoles.Count)
                    foreach (var file in group) waiting.Enqueue(new List<string> { file });
                else skipped.AddRange(group);
            }
        }
        return (added, skipped);
    }

    /// Puts a game under another system, when it was filed under the wrong one (the iPhone's system picker: every system,
    /// the ones that open its file suggested first). The file stays.
    public async Task<bool> ChangeConsoleAsync(Game game)
    {
        if (Playing == game.Id) { Window.ShowToast("Close the game first"); return false; }
        var consoles = await Task.Run(() => ConsolesFor(game.Path));
        if (await SystemPicker.ChooseAsync(Window, game.System, consoles, Path.GetFileName(game.Path)) is not GameSystem picked || picked == game.System || Playing == game.Id) return false;
        game.System = picked;
        game.FactsChecked = false;
        Library.NotifyChanged();
        FetchCovers();
        Window.ShowToast("Moved to " + game.System.Name());
        return true;
    }

    /// Installs a PS Vita package with a zRIF the player types (their own licence, from their console): Settings ›
    /// System files, or straight after adding a package that came without its work.bin.
    public async Task InstallVitaWithZrifAsync(string package)
    {
        var zrif = await TextPrompt.AskAsync(Window, "PS Vita licence", $"The zRIF for {Path.GetFileName(package)} (your own licence)", "");
        if (string.IsNullOrWhiteSpace(zrif)) return;
        Window.ShowToast("Installing the PS Vita package with Vita3K… this can take a few minutes");
        var result = await Task.Run(() => Emulation.VitaPackages.Install(new[] { package }, zrif.Trim()));
        var added = Library.AddVitaGames(result);
        if (added > 0 || result.AddOns > 0) Library.NotifyChanged();
        var parts = new List<string>();
        if (added > 0) parts.Add(added == 1 ? "Added 1 game" : $"Added {added} games");
        if (result.AddOns > 0) parts.Add(result.AddOns == 1 ? "installed the update or DLC" : $"installed {result.AddOns} updates and DLC");
        parts.AddRange(result.Problems);
        Window.ShowToast(parts.Count == 0 ? "Nothing was installed" : string.Join("; ", parts));
        FetchCovers();
    }

    /// What ImportExtras did: the files it took, and a sentence ("; 2 BIOS files; a manual for Jeopardy!") to add
    /// to the games toast.
    private sealed record Extras(List<string> Taken, string Summary);

    /// Installs BIOS files where their cores look and matches manuals to games by name. Files that aren't either are
    /// left for the library. Runs off the UI thread.
    private Extras ImportExtras(IEnumerable<string> paths, bool quietUnmatched, bool replaceSaves = false)
    {
        var taken = new List<string>();
        var bios = new List<string>();
        var manuals = new List<string>();
        var unmatched = new List<string>();
        var saves = new List<string>();
        var states = new List<string>();
        var unplaced = new List<string>();
        var games = Library.Games.ToList();
        foreach (var path in paths)
        {
            try
            {
                if (SystemFile.Recognise(path) is SystemFile file)
                {
                    file.Install(path);
                    bios.Add($"{file.System.Name()} {file.Title.Split(' ')[0]}");
                    taken.Add(path);
                }
                else if (SaveImport.Handles(path))
                {
                    if (SaveImport.IsGci(path))
                    {
                        // Found in a folder: only a save the card doesn't have yet. Handed over: it replaces.
                        var (gci, title) = replaceSaves ? SaveImport.ImportGci(path) : (SaveImport.Result.Kept, "");
                        if (gci == SaveImport.Result.Save) saves.Add(title + " (GameCube memory card)");
                        else if (gci == SaveImport.Result.Unreadable) unplaced.Add($"{title} isn't a GameCube save Kestrel Lab can read");
                        taken.Add(path);
                        continue;
                    }
                    var (result, game) = SaveImport.Import(path, games, replaceSaves);
                    switch (result)
                    {
                        case SaveImport.Result.Save: saves.Add(game!.DisplayTitle); break;
                        case SaveImport.Result.State: states.Add(game!.DisplayTitle); break;
                        case SaveImport.Result.Kept: break;
                        case SaveImport.Result.WrongConsole: unplaced.Add($"{game!.System.Name()} saves for {game.DisplayTitle} live in the emulator's own memory card"); break;
                        case SaveImport.Result.Unreadable: unplaced.Add($"couldn't read {Path.GetFileName(path)}"); break;
                        default: if (!quietUnmatched) unplaced.Add($"couldn't tell which game {Path.GetFileName(path)} is for"); break;
                    }
                    taken.Add(path);
                }
                else if (Manuals.IsManual(path))
                {
                    if (Manuals.Match(path, games) is Game game)
                    {
                        Manuals.Add(game, path);
                        manuals.Add(game.DisplayTitle);
                    }
                    else
                    {
                        unmatched.Add(Path.GetFileName(path));
                        // Handed over by the player: they pick its game next (PlaceManualsAsync).
                        if (!quietUnmatched) lock (_manualsToPlace) _manualsToPlace.Add(path);
                    }
                    taken.Add(path);
                }
            }
            catch (Exception error) { Log.Write($"extras: {path}: {error.Message}"); }
        }
        var parts = new List<string>();
        if (bios.Count > 0) parts.Add(bios.Count == 1 ? $"added the {bios[0]}" : $"added {bios.Count} BIOS files");
        if (saves.Count > 0) parts.Add(saves.Count == 1 ? $"added the save for {saves[0]}" : $"added {saves.Count} saves");
        if (states.Count > 0) parts.Add(states.Count == 1 ? $"added a save state for {states[0]}" : $"added {states.Count} save states");
        parts.AddRange(unplaced.Take(2));
        if (unplaced.Count > 2) parts.Add($"{unplaced.Count - 2} more files not added");
        if (manuals.Count > 0) parts.Add(manuals.Count == 1 ? $"added the manual for {manuals[0]}" : $"added {manuals.Count} manuals");
        return new Extras(taken, string.Concat(parts.Select(part => "; " + part)));
    }

    /// Files in a folder and its subfolders (up to 4 deep), skipping ones that can't be read.
    private static IEnumerable<string> FilesIn(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true }).ToList();
        }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private CancellationTokenSource? _driveScan;

    /// The drive being scanned (its root), or null.
    public string? ScanningDrive { get; private set; }
    /// Games found so far on the drive being scanned.
    public int ScanFound { get; private set; }
    /// How far the drive scan is, 0 to 1: bytes of files looked at over the drive's used space (an estimate, since
    /// Windows and program folders are skipped; it reaches 1 when the scan ends).
    public double ScanProgress { get; private set; }
    /// Raised on the UI thread when a scan starts, makes progress or ends.
    public event Action? ScanChanged;

    /// Looks through a whole drive once, in the background. The games found are added when it ends (or is stopped).
    public async Task ScanDriveAsync(string root)
    {
        if (_driveScan != null) return;
        var cancel = _driveScan = new CancellationTokenSource();
        ScanningDrive = root;
        ScanFound = 0;
        ScanProgress = 0;
        ScanChanged?.Invoke();
        long used = 1;
        try
        {
            var volume = new DriveInfo(root);
            used = Math.Max(1, volume.TotalSize - volume.TotalFreeSpace);
        }
        catch (Exception) { }
        Window.ShowToast($"Looking for games on {root.TrimEnd('\\')}");
        var known = KnownForScans();
        var lastReport = DateTime.UtcNow;
        var found = await Task.Run(() => LibraryStore.ScanDrive(root, known, (_, count, bytes) =>
        {
            if ((DateTime.UtcNow - lastReport).TotalSeconds < 0.25) return;
            lastReport = DateTime.UtcNow;
            var progress = Math.Min(0.99, bytes / (double)used);
            Dispatcher.UIThread.Post(() =>
            {
                ScanFound = count;
                ScanProgress = Math.Max(ScanProgress, progress);
                ScanChanged?.Invoke();
            });
        }, cancel.Token));
        var paths = new HashSet<string>(Library.Games.Select(game => game.Path), StringComparer.OrdinalIgnoreCase);
        var (added, leftOut) = await WithoutCopiesAsync(found.Where(game => paths.Add(game.Path)).ToList());
        Library.Games.AddRange(added);
        Library.NotifyChanged();
        var stopped = cancel.IsCancellationRequested;
        _driveScan = null;
        ScanningDrive = null;
        ScanChanged?.Invoke();
        var drive = root.TrimEnd('\\');
        Window.ShowToast((added.Count == 0 ? $"No new games on {drive}" : $"Added {added.Count} game{(added.Count == 1 ? "" : "s")} from {drive}{(stopped ? " (stopped early)" : "")}") + (leftOut == null ? "" : "; " + leftOut));
        _ = Library.HashMissingAsync();
        FetchCovers();
        FindNewManuals();
    }

    public void StopDriveScan() => _driveScan?.Cancel();

    /// Rescans every library folder (at launch and from Settings).
    /// The first drive scan believed file extensions alone and took cache files for games; take those out once.
    private bool _fetchingCovers;

    /// Fetches box art for games without a picture, one at a time in the background, taking only art named for the
    /// very same game (CoverArt.FetchAsync). A game that wasn't found is remembered for two weeks, so it isn't asked
    /// for at every start. `now`: the player's Fetch box art now, which also tries the games missed lately and says
    /// what it found.
    private readonly HashSet<Guid> _gameInfoTried = new();
    private bool _readingGameInfo;

    /// Switch games' own names and icons, read from the game files on this PC (no internet): the icon becomes the box
    /// art of a game that has none, and a name taken from the file name becomes the game's own. Each game once a run.
    private async void ReadGameInfo()
    {
        if (_readingGameInfo || !SwitchHost.Available) return;
        _readingGameInfo = true;
        var changed = 0;
        try
        {
            foreach (var game in Library.Games.Where(g => g.System == GameSystem.nintendoSwitch).ToList())
            {
                if (!_gameInfoTried.Add(game.Id)) continue;
                var ext = Path.GetExtension(game.Path).ToLowerInvariant();
                if (ext is not (".nsp" or ".xci" or ".nro") || !File.Exists(game.Path)) continue;
                var needsArt = CoverArt.PathFor(game) == null && !CoverArt.Declined(game);
                var fileName = Path.GetFileNameWithoutExtension(game.Path);
                var needsName = string.IsNullOrEmpty(game.CustomTitle) && (game.Title == fileName || game.Title.Contains('[')
                    || System.Text.RegularExpressions.Regex.IsMatch(game.Title, "[0-9A-Fa-f]{16}"));
                if (!needsArt && !needsName) continue;
                var icon = Path.Combine(CoverArt.Folder, game.Id + "-icon.tmp");
                var info = await Task.Run(() => SwitchHost.GameInfo(game.Path, icon));
                if (info is not { } found) { try { File.Delete(icon); } catch (Exception) { } continue; }
                if (needsArt && File.Exists(icon) && new FileInfo(icon).Length > 0)
                {
                    File.Copy(icon, CoverArt.FetchedPath(game), overwrite: true);
                    changed++;
                }
                try { File.Delete(icon); } catch (Exception) { }
                if (needsName && found.Name.Trim() is { Length: > 0 and <= 120 } name && name != game.Title) { game.Title = name; changed++; }
                if (string.IsNullOrEmpty(game.Developer) && found.Publisher.Trim() is { Length: > 0 and <= 120 } publisher) game.Developer = publisher;
            }
        }
        catch (Exception error) { Log.Write("game info: " + error.Message); }
        finally { _readingGameInfo = false; }
        if (changed > 0) Library.NotifyChanged();
    }

    public async void FetchCovers(bool now = false)
    {
        ReadGameInfo();
        if (_fetchingCovers)
        {
            if (now) Window.ShowToast("Already looking for box art");
            return;
        }
        if (!now && !Settings.FetchCovers) return;
        _fetchingCovers = true;
        var found = 0;
        try
        {
            if (now) Window.ShowToast("Looking for box art");
            var missed = now ? new HashSet<Guid>() : CoverArt.Missed();
            foreach (var game in Library.Games.ToList())
            {
                if (!now && !Settings.FetchCovers) break;
                if (missed.Contains(game.Id) || CoverArt.Declined(game) || CoverArt.PathFor(game) != null) continue;
                switch (await CoverArt.FetchAsync(game))
                {
                    case CoverArt.Outcome.Found:
                        found++;
                        if (found % 8 == 1) Library.NotifyChanged();
                        break;
                    // Only a real "nothing for this name" waits two weeks; no answer is tried again next start.
                    case CoverArt.Outcome.NotFound: CoverArt.RememberMiss(game.Id); break;
                }
            }
            // Every layout shows landscape art in landscape spaces and upright art in upright ones, so each game gets wide
            // art from SteamGridDB, and upright art when its box is landscape (Fetch box art now also tries the games
            // missed lately). The games played last come first: Jump back in shows them.
            foreach (var game in Library.Games.OrderByDescending(g => g.LastPlayedAt ?? DateTime.MinValue).ToList())
            {
                if (!now && !Settings.FetchCovers) break;
                if (CoverArt.NeedsWide(game, retryMisses: now)
                    && await CoverArt.FetchWideAsync(game) == CoverArt.Outcome.Found && ++found % 8 == 1) Library.NotifyChanged();
                if (await Task.Run(() => CoverArt.NeedsPortrait(game, retryMisses: now))
                    && await CoverArt.FetchPortraitAsync(game) == CoverArt.Outcome.Found && ++found % 8 == 1) Library.NotifyChanged();
                // Banners (panoramic backgrounds) stand in where a game has no wide art.
                if (!File.Exists(CoverArt.WidePath(game)) && CoverArt.NeedsBanner(game, retryMisses: now)
                    && await CoverArt.FetchBannerAsync(game) == CoverArt.Outcome.Found && ++found % 8 == 1) Library.NotifyChanged();
            }
            if (found > 0) Library.NotifyChanged();
        }
        catch (Exception error) { Log.Write("covers: " + error.Message); }
        finally { _fetchingCovers = false; }
        if (now) Window.ShowToast(found == 0 ? "No new box art found: games without it have no exact match" : found == 1 ? "Found box art for 1 game" : $"Found box art for {found} games");
    }

    // MARK: Fetch all artwork again (the iPhone's startArtBatch(.all))

    private System.Threading.CancellationTokenSource? _artBatch;
    public bool ArtBatchRunning => _artBatch != null;
    public int ArtBatchDone { get; private set; }
    public int ArtBatchTotal { get; private set; }
    /// What the last run did, for Settings › Library › Box art.
    public string? ArtBatchReport { get; private set; }
    /// After each game, and when a run starts or ends (on the UI thread).
    public event Action? ArtBatchChanged;

    public void StopArtBatch() => _artBatch?.Cancel();

    /// Looks every game's art up again, every shape, keeping the art the player picked (CoverArt.RefetchAsync), one game
    /// at a time, with progress and Stop.
    public async void FetchAllArtAgain()
    {
        if (_artBatch != null) return;
        var cancel = (_artBatch = new System.Threading.CancellationTokenSource()).Token;
        var games = Library.Games.Where(g => !CoverArt.Declined(g)).ToList();
        ArtBatchDone = 0;
        ArtBatchTotal = games.Count;
        ArtBatchReport = null;
        ArtBatchChanged?.Invoke();
        int found = 0, notFound = 0, unreachable = 0;
        try
        {
            foreach (var game in games)
            {
                if (cancel.IsCancellationRequested) break;
                CoverArt.Refetch result;
                try { result = await CoverArt.RefetchAsync(game, cancel); }
                catch (OperationCanceledException) { break; }
                catch (Exception error) { Log.Write("covers: again: " + error.Message); result = CoverArt.Refetch.Unreachable; }
                switch (result)
                {
                    case CoverArt.Refetch.Found: found++; break;
                    case CoverArt.Refetch.NotFound: notFound++; break;
                    default: unreachable++; break;
                }
                ArtBatchDone++;
                if (found % 8 == 1 && result == CoverArt.Refetch.Found) Library.NotifyChanged();
                ArtBatchChanged?.Invoke();
            }
        }
        finally
        {
            static string Games(int n) => n == 1 ? "1 game" : $"{n} games";
            ArtBatchReport = cancel.IsCancellationRequested
                ? $"Stopped after {ArtBatchDone} of {ArtBatchTotal}. Found art for {Games(found)}."
                : games.Count == 0 ? "No games to look up."
                : found == 0 && notFound == 0 ? "Couldn't reach the box art database or SteamGridDB. Check your connection and try again."
                : $"Found art for {Games(found)}; {notFound} not found" + (unreachable > 0 ? $"; {Games(unreachable)} not checked (a service wasn't answering)." : ".");
            _artBatch = null;
            if (found > 0) Library.NotifyChanged();
            ArtBatchChanged?.Invoke();
        }
    }

    public async void TidyDriveScanOnce()
    {
        // BIOS files (PlayStation SCPH*.bin) that earlier versions took for Mega Drive games; checked at every start,
        // which reads only small .bin entries. The files themselves are left where they are.
        var bios = await Task.Run(() => Library.Games.ToList().Where(game => game.System == GameSystem.genesis
            && File.Exists(game.Path) && RomIdentifier.IsSystemFile(game.Path)).ToList());
        foreach (var game in bios) Library.Games.Remove(game);
        if (bios.Count > 0)
        {
            Library.NotifyChanged();
            Library.Save();
            Window.ShowToast(bios.Count == 1 ? "Removed a BIOS file that isn't a game" : $"Removed {bios.Count} BIOS files that aren't games");
        }
        if (Settings.DriveScanTidied) return;
        var folders = Settings.LibraryFolders.ToList();
        // Reading headers of many files: off the UI thread, then remove on it.
        var wrong = await Task.Run(() => Library.Games.ToList().Where(game => File.Exists(game.Path)
            && !folders.Any(f => game.Path.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            && LibraryStore.DriveScanWouldSkip(game.Path)).ToList());
        foreach (var game in wrong) Library.Games.Remove(game);
        if (wrong.Count > 0)
        {
            Library.NotifyChanged();
            Library.Save();
            Window.ShowToast(wrong.Count == 1 ? "Removed 1 file that wasn't a game" : $"Removed {wrong.Count} files that weren't games");
        }
        Settings.DriveScanTidied = true;
        Settings.Save();
    }

    /// `report`: say what was found (from Settings); at launch it looks quietly.
    public async Task RescanAsync(bool report = false)
    {
        var folders = Settings.LibraryFolders.ToList();
        if (report)
        {
            if (folders.Count == 0) { Window.ShowToast("No game folders yet. Add one in Settings › Add files."); return; }
            Window.ShowToast(folders.Count == 1 ? "Looking in your game folder…" : $"Looking in your {folders.Count} game folders…");
        }
        var known = KnownForScans();
        var (fresh, leftOut) = await WithoutCopiesAsync(await Task.Run(() => folders.SelectMany(folder => Library.FindNew(folder, known)).ToList()));
        var added = Library.Add(fresh);
        if (added > 0) Library.NotifyChanged();
        if (report) Window.ShowToast((added == 0 ? "No new games in your folders" : added == 1 ? "Added 1 new game" : $"Added {added} new games") + (leftOut == null ? "" : "; " + leftOut));
        else if (leftOut != null) Window.ShowToast(char.ToUpperInvariant(leftOut[0]) + leftOut[1..]);
        _ = Library.HashMissingAsync();
        FetchCovers();
        FindNewManuals();
    }

    public void OpenGame(Game game) => Window.ShowDetail(game);

    /// Settings › Manuals › Download manuals automatically (the iPhone's ManualLibrary.gamesAdded): games added since the
    /// last look, without a manual, are looked up on ScreenScraper one at a time. Not while a game is being played; the
    /// library already there when Kestrel Lab opened isn't swept (Find all manuals does that).
    private DateTime _manualsSince = DateTime.UtcNow;

    public void FindNewManuals()
    {
        if (Playing == null) _ = Library.FillMissingFactsAsync();
        if (!Settings.AutoDownloadManuals || !ScreenScraper.IsReady || Playing != null || ManualSearch.Shared.IsRunning) return;
        var since = _manualsSince;
        _manualsSince = DateTime.UtcNow;
        var games = ManualSearch.Candidates(Library.Games.Where(game => game.AddedAt >= since));
        if (games.Count > 0) _ = ManualSearch.Shared.RunAsync(games);
    }

    /// The update check (Settings › About). Quiet: the daily check at start, only when the player turned it on, and
    /// only a toast when there is a newer build. Otherwise (Check now) every outcome is told.
    public async Task CheckForUpdatesAsync(bool quiet)
    {
        if (quiet && (!Settings.CheckForUpdates || Locked)) return;
        try
        {
            var release = await UpdateCheck.CheckAsync();
            Settings.LastUpdateCheck = DateTime.UtcNow;
            Settings.Save();
            UpdateChanged?.Invoke();
            if (release != null)
            {
                // A newer build: one click updates (not while a game is being played).
                if (Playing == null && release.ZipUrl != null && await TextPrompt.ConfirmAsync(Window, "Update Kestrel Lab",
                        $"Build {release.Build} is ready (this is build {AppVersion.Build}). Kestrel Lab downloads it, closes, puts it in place of this version and opens again. Your games, saves and settings stay as they are.",
                        "Update now", "Later"))
                    await InstallUpdateAsync(release);
                else if (quiet) Window.ShowToast($"Build {release.Build} is ready: Settings › About › Update now");
            }
            else if (!quiet) Window.ShowToast(AppVersion.Build == null ? "This copy has no build number to compare" : "You have the newest build");
        }
        catch (Exception error)
        {
            Log.Write("update check: " + error.Message);
            if (!quiet) Window.ShowToast("Couldn't reach GitHub to check for updates");
        }
        UpdateChanged?.Invoke();
    }

    public event Action? UpdateChanged;

    private bool _updating;
    public bool Updating => _updating;

    /// Downloads the newer build, then closes so the update script can put it in place and open it again.
    public async Task InstallUpdateAsync(UpdateCheck.Release release)
    {
        if (_updating) return;
        if (Playing != null) { Window.ShowToast("Close the game first, then update"); return; }
        _updating = true;
        var lastShown = -1;
        var progress = new Progress<double>(fraction =>
        {
            var percent = (int)(fraction * 100);
            if (percent / 5 == lastShown) return;
            lastShown = percent / 5;
            Window.ShowToast(fraction < 0.9 ? $"Downloading build {release.Build}… {percent}%" : $"Unpacking build {release.Build}…");
        });
        try
        {
            var folder = await UpdateCheck.DownloadAsync(release, progress, CancellationToken.None);
            Library.Save();
            Settings.Save();
            UpdateCheck.ApplyAndRestart(folder);
            Window.ShowToast("Updating… Kestrel Lab opens again in a moment");
            await Task.Delay(600);
            (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        }
        catch (Exception error)
        {
            Log.Write("update: " + error);
            Window.ShowToast("Couldn't update: " + error.Message);
            _updating = false;
            UpdateChanged?.Invoke();
        }
    }

    /// A game is loading: another press of Play waits for it.
    private bool _launching;

    /// A save dropped on a running game (PlayerWindow): put in place once that game has closed, then it starts again.
    private (EmulatorSession session, string path)? _restartWith;
    /// Said by the next game window as it opens.
    private string? _startNote;

    public void RestartWithSave(EmulatorSession session, string path) => _restartWith = (session, path);

    private (EmulatorSession session, Netplay.NetplaySession net, string core, IReadOnlyDictionary<string, string>? options)? _restartOnline;
    private Netplay.NetplaySession? _hosting;

    /// Hosting: a friend's device needs another emulator, and the player agreed. The game starts again on it, from its
    /// in-game save, and the room carries on, welcoming the friend again. For this start only, like a joiner's.
    public void RestartForOnline(EmulatorSession session, Netplay.NetplaySession net, string core, IReadOnlyDictionary<string, string>? options = null) =>
        _restartOnline = (session, net, core, options);

    /// A large console's match (Arcade): the game closes and starts again from cold, with only the room's saves in a
    /// folder of their own, the room's options and its clock. The room carries on; `done` tells it once the new game waits
    /// at frame 0.
    public void RestartForMatch(EmulatorSession session, Netplay.NetplaySession net, IReadOnlyDictionary<string, byte[]> files, long clock,
        IReadOnlyDictionary<string, string> options, Action done) =>
        _restartMatch = (session, net, files, clock, options, done);

    private (EmulatorSession session, Netplay.NetplaySession net, IReadOnlyDictionary<string, byte[]> files, long clock, IReadOnlyDictionary<string, string> options, Action done)? _restartMatch;
    private (EmulatorSession.MatchStart start, Action done)? _match;

    /// Where a match's saves are: emptied for every start, outside Saves (never backed up or synced as the player's).
    private static string MatchFolder => Path.Combine(AppPaths.Root, "Online match saves");

    /// A fresh match folder with only the package's files: an arcade game's under mame\nvram\<set>\, as MAME reads them.
    private static string PrepareMatchFolder(Game game, IReadOnlyDictionary<string, byte[]> files)
    {
        var folder = MatchFolder;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        // A GameCube game's are slot A's .gci files, in the GCI folder Dolphin is given (KESTREL_NETPLAY_GCI_A).
        var into = ArcadeSets.NvramName(game) is string set ? Path.Combine(folder, "mame", "nvram", set)
            : game.System == GameSystem.gamecube ? EmulatorSession.MatchGciFolder(folder) : folder;
        foreach (var (name, bytes) in files)
        {
            // The names were checked as the package arrived (no slashes, no ".."); "battery" is save memory MAME has none of.
            if (name == "battery" || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name.Contains("..")) continue;
            // The set's folder only when there is something to put in it: a driver that writes one file named after the
            // set in mame\nvram\ must find no folder there.
            Directory.CreateDirectory(into);
            File.WriteAllBytes(Path.Combine(into, name), bytes);
        }
        return folder;
    }

    private async Task RelaunchMatchAsync(Game game, EmulatorSession session, Netplay.NetplaySession net, IReadOnlyDictionary<string, byte[]> files, long clock,
        IReadOnlyDictionary<string, string> options, Action done)
    {
        for (var i = 0; i < 150 && !session.Finished; i++) await Task.Delay(100);
        await OpenMatchAsync(game, net, files, clock, options, done, session.CoreName);
    }

    /// Opens a large console's match: the room's saves in their own folder, the room's options and clock, on `core`.
    private async Task OpenMatchAsync(Game game, Netplay.NetplaySession net, IReadOnlyDictionary<string, byte[]> files, long clock,
        IReadOnlyDictionary<string, string> options, Action done, string core)
    {
        string folder;
        try { folder = await Task.Run(() => PrepareMatchFolder(game, files)); }
        catch (Exception error)
        {
            Log.Write("match: the saves couldn't be put in place: " + error.Message);
            net.Dispose();
            EmulatorSession.ClearMatchEnvironment();
            Window.Aurora.Animating = true;
            Window.Show();
            Window.ShowHome();
            Window.ShowToast("The match couldn't start: " + error.Message);
            return;
        }
        Log.Write($"match: {game.DisplayTitle} starts again with {files.Count} saves, clock {clock}");
        CoreChoice.ForOnline = (game.Id, core);
        _match = (new EmulatorSession.MatchStart(folder, options, net, clock), done);
        try { await PlayAsync(game); }
        finally
        {
            if (_match is { } stuck)
            {
                _match = null;
                CoreChoice.ForOnline = null; CoreChoice.OptionsForOnline = null;
                stuck.start.Net.Dispose();
                EmulatorSession.ClearMatchEnvironment();
                Window.ShowToast("The game didn't start again for the match, so the room is closed");
            }
        }
    }

    /// The host's match is over (its game closed): the match's NVRAM becomes its own. A guest keeps nothing.
    private static void BringBackMatchSaves(Game game, EmulatorSession session)
    {
        try
        {
            for (var i = 0; i < 150 && !session.Finished; i++) Thread.Sleep(100);
            // GameCube: the match's slot A goes back to the game's own region's slot A, file by file.
            if (game.System == GameSystem.gamecube)
            {
                var gci = EmulatorSession.MatchGciFolder(MatchFolder);
                if (!Directory.Exists(gci) || game.MediaId is not { Length: 6 } id) return;
                var card = AppPaths.Ensure(GameCubeCard.Folder(GameCubeCard.SuggestedRegion(id), "Card A"));
                var kept = 0;
                foreach (var file in Directory.EnumerateFiles(gci, "*.gci")) { File.Copy(file, Path.Combine(card, Path.GetFileName(file)), true); kept++; }
                Log.Write($"match: {kept} GameCube saves kept from the match");
                return;
            }
            if (ArcadeSets.NvramName(game) is not string set) return;
            var from = Path.Combine(MatchFolder, "mame", "nvram", set);
            // Only the flat folder named after the set (mame_mame_paths_enable is off in a match); a set on another BIOS
            // (<set>_<n>) or a driver that writes one file named <set> keeps its own saves as they were.
            if (!Directory.Exists(from)) return;
            var to = Path.Combine(EmulatorSession.HomeSaveFolder(game, session.CoreName), "mame", "nvram", set);
            Directory.CreateDirectory(to);
            var count = 0;
            foreach (var file in Directory.EnumerateFiles(from)) { File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true); count++; }
            Log.Write($"match: {count} NVRAM files of {set} kept from the match");
        }
        catch (Exception error) { Log.Write("match: the match's saves couldn't be kept: " + error.Message); }
    }

    private async Task RelaunchOnlineAsync(Game game, EmulatorSession session, Netplay.NetplaySession net, string core, IReadOnlyDictionary<string, string>? options)
    {
        for (var i = 0; i < 150 && !session.Finished; i++) await Task.Delay(100);
        CoreChoice.ForOnline = (game.Id, core);
        CoreChoice.OptionsForOnline = options != null ? (game.Id, options) : null;
        _hosting = net;
        try { await PlayAsync(game); }
        finally
        {
            if (_hosting == net)
            {
                _hosting = null;
                CoreChoice.ForOnline = null; CoreChoice.OptionsForOnline = null;
                net.Dispose();
                Window.ShowToast("The game didn't start on the other emulator, so the room is closed");
            }
        }
    }

    private Emulation.SaveSlot? _startSlot;

    /// Starts a game from one of its save states (the Saves screen's "Start from here").
    public Task PlayFromSaveAsync(Game game, Emulation.SaveSlot slot)
    {
        _startSlot = slot;
        return PlayAsync(game);
    }

    /// The save the game being opened starts from, once.
    public Emulation.SaveSlot? TakeStartSlot(Guid game)
    {
        var slot = _startSlot;
        _startSlot = null;
        return slot?.GameId == game ? slot : null;
    }

    public string? TakeStartNote()
    {
        var note = _startNote;
        _startNote = null;
        return note;
    }

    private async Task RelaunchWithSaveAsync(Game game, EmulatorSession session, string path)
    {
        // The emulator writes its own last save as it stops (Dolphin its whole memory card), so the new one goes in after.
        for (var i = 0; i < 150 && !session.Finished; i++) await Task.Delay(100);
        string? failed = session.Finished ? null : "The game took too long to close. Import the save from the game's page.";
        if (failed == null)
        {
            try { await Task.Run(() => SaveImport.Replace(game, path)); }
            catch (Exception error) { failed = "Couldn't load the save: " + error.Message; }
        }
        if (failed != null)
        {
            Models.Log.Write("save drop: " + failed);
            Window.Aurora.Animating = true;
            Window.Show();
            Window.Activate();
            Window.ShowHome();
            Window.ShowToast(failed);
            return;
        }
        Models.Log.Write($"save drop: {Path.GetFileName(path)} into {game.DisplayTitle}");
        _startNote = "Save loaded";
        await PlayAsync(game);
    }

    private (Netplay.NetplaySession session, Netplay.NetplayGame game)? _joining;

    /// Joins a friend's netplay room: the host says what game it is, and this PC opens its own copy of it.
    public async Task JoinOnlineAsync(string code)
    {
        if (!Netplay.LobbyClient.Available) { Window.ShowToast("Online play isn't set up in this copy of Kestrel Lab"); return; }
        if (_playing != null) { Window.ShowToast("Close the game you're playing first"); return; }
        Window.ShowToast("Joining…");
        (Netplay.NetplaySession session, Netplay.NetplayGame game) joined;
        try { joined = await Netplay.NetplaySession.JoinAsync(code, Settings.NetplayName); }
        catch (Exception error) { Window.ShowToast("Couldn't join: " + error.Message); return; }
        var wanted = joined.game;
        // A host with the room lobby: this PC waits there, and opens its game when the host starts.
        if (joined.session.Lobby) { await JoinLobbyAsync(joined.session, wanted); return; }
        // A kind of room this PC can't play (Android's Game Boy link cable, or a console it doesn't know).
        if (wanted.Link || GameSystems.FromRawValue(wanted.System) is null)
        {
            await joined.session.DeclineAsync("their device can't play this kind of room");
            Window.ShowToast(wanted.System == "gbLink"
                ? "This room is a Game Boy link cable room, which Kestrel Lab for PC can't join yet"
                : "This room plays a console Kestrel Lab for PC can't play online yet");
            return;
        }
        var game = await FindRoomGameAsync(wanted);
        if (game == null)
        {
            await joined.session.DeclineAsync("they don't have the game");
            Window.ShowToast($"To join, add your own copy of {wanted.Title} to your library");
            return;
        }
        while (true)
        {
            // The same BIOS as the host's, for the host's options (section 2 of the shared design).
            if (wanted.Bios.Count > 0 && !Netplay.NetplayBios.Matches(wanted.System, wanted.Options, wanted.Bios))
            {
                await joined.session.DeclineAsync("their BIOS differs from yours, or they have none", "bios");
                Window.ShowToast($"To join, you need the same {game.System.Name()} BIOS as your friend ({string.Join(", ", wanted.Bios.Select(b => b.Name))}) in System files");
                return;
            }
            // A host that names its build (another PC, an iPhone or an Android) needs exactly that build.
            if (wanted.Build == null && Netplay.NetplayBuilds.NeedsBuild(game.System))
            {
                await joined.session.DeclineAsync("their device needs a newer Kestrel Lab on yours for this console");
                Window.ShowToast($"Your friend needs a newer Kestrel Lab to play {game.System.Name()} online with you");
                return;
            }
            var (fits, theirs) = UseRoomCore(game, wanted);
            if (fits) break;
            if (wanted.Build == null)
            {
                await joined.session.DeclineAsync("they don't have the emulator core it's played with");
                Window.ShowToast(theirs != null
                    ? $"Your friend plays this with an emulator core this copy of Kestrel Lab can't use for it ({theirs})"
                    : "Your friend plays this with an emulator core this copy of Kestrel Lab doesn't have");
                return;
            }
            // Tell the host which emulators this PC has; it may change to one of them and welcome us again.
            var can = Netplay.NetplayBuilds.Can(game);
            if (joined.session.HostWaits && can.Count > 0) Window.ShowToast("Your friend uses another emulator for this game. Asking them to change…");
            var again = await joined.session.DeclineCoreAsync("they don't have the emulator it's played with", can);
            if (again == null)
            {
                Window.ShowToast(joined.session.RefusedWhy ?? (can.Count == 0
                    ? $"This PC has no emulator that can play {game.DisplayTitle} online"
                    : "Your friend plays this with another emulator, so you can't join this time"));
                return;
            }
            wanted = again;
        }
        _joining = (joined.session, wanted);
        try { await PlayAsync(game); }
        finally
        {
            // It didn't start: tell the host.
            if (_joining is { } stuck)
            {
                _joining = null;
                CoreChoice.ForOnline = null; CoreChoice.OptionsForOnline = null;
                _ = stuck.session.DeclineAsync("the game didn't start on their PC");
            }
        }
    }

    /// The player's own copy of the room's game. Arcade: by its ROMs (`mame:<set>:<sha256>`, ArcadeSets.OnlineKey), however
    /// they are zipped or named; else by its hash, its key, or its title and size.
    private async Task<Game?> FindRoomGameAsync(Netplay.NetplayGame wanted) =>
        wanted.System == nameof(GameSystem.arcade) && wanted.ContentKey is { } arcadeKey && arcadeKey.StartsWith("mame:", StringComparison.Ordinal)
            ? await Task.Run(() => Library.Games.Where(g => g.System == GameSystem.arcade && arcadeKey.StartsWith($"mame:{ArcadeSets.Name(g.Path)}:", StringComparison.Ordinal))
                .FirstOrDefault(g => ArcadeSets.OnlineKey(g) == arcadeKey))
            : Library.Games.Where(g => g.System.ToString() == wanted.System).FirstOrDefault(g =>
                (g.Sha256 != null && g.Sha256 == wanted.Sha256)
                || (g.ContentKey != null && g.ContentKey == wanted.ContentKey)
                || (string.Equals(g.Title, wanted.Title, StringComparison.OrdinalIgnoreCase) && g.SizeBytes == wanted.SizeBytes));

    /// The room's core for this game, this time only, when this PC has it: the player's own choice stays. The name comes
    /// from the other player, so only one this build lists for the console is taken, as our own string (never a path),
    /// and only one that can play online. True when the game can open on it (CoreChoice set for this start); `theirs`
    /// is the core named, when this PC knows it.
    private static (bool fits, string? theirs) UseRoomCore(Game game, Netplay.NetplayGame wanted)
    {
        var core = CoreCatalog.CorePath(game) is string dll ? Path.GetFileNameWithoutExtension(dll) : "";
        var named = wanted.Build != null ? Netplay.NetplayBuilds.CoreOf(wanted.Build) : wanted.Core;
        var theirs = CoreChoice.Options(game.System).Select(option => (string?)option.Core).Append(CoreCatalog.CoreName(game.System))
            .FirstOrDefault(known => known != null && string.Equals(known, named, StringComparison.OrdinalIgnoreCase));
        // A host playing a core's shared build (PlayStation's interpreter) is joined in that mode: its options come with it.
        var same = theirs != null && (wanted.Build == null || Netplay.NetplayBuilds.For(theirs) == wanted.Build || Netplay.NetplayBuilds.ForShared(theirs) == wanted.Build);
        // A host on a core's shared build that runs from a copy of its own (Nintendo 64's mupen64plus_next_online):
        // this PC loads that copy, with the shared mode's options, for this start only.
        CoreChoice.SharedForOnline = same && wanted.Build != null && Netplay.NetplayBuilds.SharedDll(theirs!) != null
            && wanted.Build == Netplay.NetplayBuilds.ForShared(theirs!) ? game.Id : null;
        if (same && string.Equals(core, theirs, StringComparison.OrdinalIgnoreCase)) return (true, theirs);
        if (same && EmulatorSession.CanPlayOnline(game.System, theirs) && CoreChoice.CanRun(theirs!, game))
        {
            CoreChoice.ForOnline = (game.Id, theirs!);
            return (true, theirs);
        }
        return (false, theirs);
    }

    /// The room lobby (docs/online-cores.md section 7): this PC says whether it can play the host's game and on which
    /// builds, waits with the others until the host presses Start, then opens the game on the build the host chose.
    private async Task JoinLobbyAsync(Netplay.NetplaySession net, Netplay.NetplayGame wanted)
    {
        Game? game = null;
        string status;
        string? need = null;
        var builds = new List<string>();
        var console = GameSystems.FromRawValue(wanted.System);
        if (wanted.Link || console is null) status = "old";
        else if ((game = await FindRoomGameAsync(wanted)) == null)
            status = Library.Games.Any(g => g.System == console && string.Equals(g.Title, wanted.Title, StringComparison.OrdinalIgnoreCase)) ? "file" : "missing";
        else if (wanted.Bios.Count > 0 && !Netplay.NetplayBios.Matches(wanted.System, wanted.Options, wanted.Bios))
        {
            status = "bios";
            need = string.Join(", ", wanted.Bios.Select(b => b.Name));
        }
        else
        {
            status = "ready";
            builds = await Task.Run(() => Netplay.NetplayBuilds.Can(game));
        }
        Log.Write($"netplay: in {wanted.Title}'s lobby as {status}; builds: {string.Join(", ", builds)}");
        var why = status switch
        {
            "old" => "Kestrel Lab for PC can't play this kind of room yet.",
            "missing" => $"Add your own copy of {wanted.Title} to your library, then join again.",
            "file" => $"Your copy of {wanted.Title} is a different file from your friend's.",
            "bios" => $"You need the same {console?.Name()} BIOS as your friend ({need}) in System files.",
            _ => builds.Count == 0 ? "This PC has no emulator that can play this game online." : null,
        };
        var opening = false;
        string? ended = null;
        var list = new PadList(Window);
        void Draw()
        {
            if (opening || ended != null) return;
            var lines = new List<PadList.Line>();
            foreach (var seat in net.Seats)
                lines.Add(new($"P{seat.Seat} · {seat.Name}", DeviceName(seat.Device) + SeatStatus(seat.Status), seat.Status == "ready" ? Icons.Check : null, () => { }));
            if (lines.Count == 0) lines.Add(new("Connecting…", null, null, () => { }));
            lines.Add(new("Leave the room", null, Icons.Close, () => list.Close()));
            var host = net.Seats.FirstOrDefault(s => s.Seat == 1)?.Name ?? "the host";
            list.ShowLines($"{wanted.Title} · room {net.Code}", why ?? $"Waiting for {host} to start", lines, null, lines.Count - 1);
        }
        net.LobbyChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(Draw);
        net.Opening += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (ended != null) return;
            opening = true;
            list.Close();
        });
        net.Ended += text => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (opening) return;
            ended = text;
            list.Close();
        });
        _ = net.ConnectLobbyAsync(status, builds, need);
        Draw();
        await list.ShowDialog(Window);
        if (!opening || game == null)
        {
            net.Dispose();
            Window.ShowToast(ended is { } gone ? (net.RefusedWhy ?? gone) : "You left the room");
            return;
        }
        // The build the host started on; a shared build plays with its shared mode's options.
        var room = wanted with { Build = net.RoomBuild ?? wanted.Build };
        if (room.Build is { } build && Netplay.NetplayBuilds.CoreOf(build) is var shared && Netplay.NetplayBuilds.ForShared(shared) == build
            && Netplay.NetplayBuilds.SharedMode(shared) is { } mode)
        {
            var options = new Dictionary<string, string>(room.Options);
            foreach (var (key, value) in mode) options[key] = value;
            room = room with { Options = options };
        }
        net.UseRoomGame(room);
        var (fits, theirs) = UseRoomCore(game, room);
        if (!fits || theirs == null)
        {
            net.Dispose();
            CoreChoice.ForOnline = null; CoreChoice.SharedForOnline = null;
            Window.ShowToast("Your friend started on an emulator this PC doesn't have, so you left the room");
            return;
        }
        Log.Write($"netplay: the host started on {room.Build}; opening {game.DisplayTitle}");
        _joining = (net, room);
        try { await PlayAsync(game); }
        finally
        {
            if (_joining is { } stuck)
            {
                _joining = null;
                CoreChoice.ForOnline = null; CoreChoice.OptionsForOnline = null;
                stuck.session.Dispose();
            }
        }
    }

    private static string DeviceName(string device) => device switch { "iphone" => "iPhone", "android" => "Android", "pc" => "PC", _ => "" };

    private static string SeatStatus(string status) => status switch
    {
        "ready" => " · Ready",
        "missing" => " · Missing this game",
        "file" => " · Different game file",
        "bios" => " · Needs the system file (BIOS)",
        "old" => " · App too old",
        _ => " · Checking…",
    };

    /// A game file from a shortcut, the taskbar menu or another program (--play).
    public async Task PlayFileAsync(string file)
    {
        // A game already in the library is played as itself, with its covers, saves, settings and cheats (whatever its
        // console: a file alone doesn't always say).
        var known = Known(file);
        if (!File.Exists(file) && !Directory.Exists(file)) Window.ShowToast("That game's file isn't there. Is its drive connected?");
        else if (known != null) await PlayAsync(known);
        else if (RomIdentifier.Classify(file) is GameSystem system)
            await PlayAsync(new Game { Title = ConsoleFolders.TitleFor(file, system), System = system, Path = file });
        else Window.ShowToast("Kestrel Lab can't tell which console that file is for. Add it to the library first.");
    }

    private Game? Known(string file) =>
        Library.Games.FirstOrDefault(g => string.Equals(Path.GetFullPath(g.Path), file, StringComparison.OrdinalIgnoreCase));

    /// Kestrel Lab was started again while this one is open (SingleInstance): come to the front, with the game asked for.
    public async Task TakeOverAsync(SingleInstance.Request request)
    {
        Log.Write("second start: " + (request.Play == null ? "shown" : "asked for a game") + (Playing != null ? ", one is being played" : ""));
        var windows = (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Windows;
        if (Playing != null || _launching)
        {
            // One game at a time. The game (or its loading screen) comes forward and goes on.
            var front = windows?.FirstOrDefault(w => w.IsVisible && w is PlayerWindow or HostedPlayerWindow) ?? windows?.FirstOrDefault(w => w.IsVisible && w != Window) ?? Window;
            if (front.WindowState == WindowState.Minimized) front.WindowState = Settings.WindowedGames ? WindowState.Normal : WindowState.FullScreen;
            front.Activate();
            if (request.Play == null || Known(request.Play)?.Id == Playing) return;
            const string busy = "Close this game first, then start the other one";
            if (front is PlayerWindow player) player.ShowToast(busy, 3);
            else if (front is HostedPlayerWindow hosted) hosted.ShowToast(busy);
            return;
        }
        if (Window.WindowState == WindowState.Minimized) { Window.WindowState = WindowState.Normal; ApplyWindowMode(); }
        Window.Activate();
        // Another build (an older or newer folder) can't open beside this one.
        if (!string.Equals(request.Exe, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            Window.ShowToast($"Kestrel Lab {AppVersion.Display} is already open. Close it first to open {request.Version}.");
        if (request.Play is string file) await PlayFileAsync(file);
    }

    public async Task PlayAsync(Game game)
    {
        if (_launching) return;
        _launching = true;
        try { await PlayCoreAsync(game); }
        finally { _launching = false; }
    }

    // MARK: Shrinking disc images (DiscShrink)

    /// The game being shrunk (one at a time), how far it is, and the way to stop it. It goes on when the page closes.
    public Guid? Shrinking { get; private set; }
    public double ShrinkProgress { get; private set; }
    public event Action? ShrinkChanged;
    private CancellationTokenSource? _shrinkStop;

    public void StopShrinking() => _shrinkStop?.Cancel();

    public async Task ShrinkAsync(Game game)
    {
        if (Shrinking != null) { Window.ShowToast("Another game is being shrunk: wait for it, or stop it on its page"); return; }
        if (Playing == game.Id) { Window.ShowToast("Close the game first"); return; }
        var (plan, reason) = DiscShrink.For(game);
        if (plan == null) { Window.ShowToast(reason); return; }
        if (!await TextPrompt.ConfirmAsync(Window, $"Shrink {game.DisplayTitle}?",
                $"Makes a smaller copy of the disc ({plan.Name}) that plays the same, checks it, and then moves the original ({Game.FormatBytes(plan.InputBytes)}) to the Recycle Bin. Saves and settings stay. It can take several minutes, and needs free space for the new file until it's done.",
                "Shrink", "Cancel")) return;
        // Asked again: the question may have stood open while another started, or this game did.
        if (Shrinking != null || Playing == game.Id) return;
        Shrinking = game.Id;
        ShrinkProgress = 0;
        _shrinkStop = new CancellationTokenSource();
        ShrinkChanged?.Invoke();
        var shown = DateTime.MinValue;
        var progress = new Progress<double>(p =>
        {
            ShrinkProgress = p;
            if (Shrinking == null || DateTime.UtcNow - shown < TimeSpan.FromSeconds(1)) return;
            shown = DateTime.UtcNow;
            ShrinkChanged?.Invoke();
        });
        var result = await DiscShrink.RunAsync(plan, progress, _shrinkStop.Token);
        if (result.Ok && result.NewPath != null)
        {
            // A folder scan in between may have listed the new file as a game of its own: this one is it.
            Library.Games.RemoveAll(g => g.Id != game.Id && string.Equals(g.Path, result.NewPath, StringComparison.OrdinalIgnoreCase));
            game.Path = result.NewPath;
            game.SizeBytes = result.After;
            // Both describe the old file; they're worked out again for the new one.
            game.Sha256 = null;
            game.ContentKey = null;
            // Kept when it couldn't go to the Recycle Bin: not a second game.
            if (File.Exists(plan.Inputs[0]))
            {
                game.OtherCopies ??= new List<string>();
                if (!game.OtherCopies.Contains(plan.Inputs[0], StringComparer.OrdinalIgnoreCase)) game.OtherCopies.Add(plan.Inputs[0]);
            }
        }
        Shrinking = null;
        _shrinkStop = null;
        if (result.Ok) Library.NotifyChanged();
        ShrinkChanged?.Invoke();
        Window.ShowToast(result.Message);
    }

    /// Offers to move games filed under the wrong console (a plain .bin taken for a Genesis game) to the one whose
    /// No-Intro list has them. Only the library entry changes; the file stays where it is. True when games were moved.
    public async Task<bool> OfferMovesAsync(IReadOnlyList<Game> games)
    {
        var moves = new List<(Game Game, GameSystem System)>();
        foreach (var game in games)
            if (await GameVerification.SuggestSystemAsync(game) is { } other) moves.Add((game, other.System));
        if (moves.Count == 0) return false;
        var one = moves.Count == 1;
        var message = one
            ? $"{moves[0].Game.DisplayTitle} is under {moves[0].Game.System.Name()}, but its file matches a game for {moves[0].System.Name()}. Moving it changes where it's listed and how it plays; the file stays where it is."
            : "These files match games for another console:\n\n"
                + string.Join("\n", moves.Take(8).Select(m => $"{m.Game.DisplayTitle}: {m.Game.System.Name()} to {m.System.Name()}"))
                + (moves.Count > 8 ? $"\nand {moves.Count - 8} more" : "")
                + "\n\nMoving them changes where they're listed and how they play; the files stay where they are.";
        if (!await TextPrompt.ConfirmAsync(Window, one ? $"This looks like a game for {moves[0].System.Name()}" : $"{moves.Count} games look like they're for another console",
                message, one ? "Move it" : "Move them", "Leave as is")) return false;
        foreach (var (game, system) in moves)
        {
            // Not while it runs: its saves and settings belong to the console it was started as.
            if (Playing == game.Id) continue;
            game.System = system;
            game.FactsChecked = false;
            await GameVerification.VerifyAsync(game);
        }
        Library.NotifyChanged();
        FetchCovers();
        Window.ShowToast(one ? $"Moved to {moves[0].System.Name()}" : $"Moved {moves.Count} games");
        return true;
    }

    private async Task PlayCoreAsync(Game game)
    {
        // A core picked for joining a friend is for that start only.
        if (_joining == null && _hosting == null && _match == null) { CoreChoice.ForOnline = null; CoreChoice.OptionsForOnline = null; CoreChoice.SharedForOnline = null; }
        if (Shrinking == game.Id) { Window.ShowToast("It's being shrunk: play it when that's done, or stop it on its page"); return; }
        if (ExternalEmulator.For(game.System) is { } emulator)
        {
            // Xenia asks once, in a box of its own, that its users respect its policy: Kestrel Lab asks it here instead,
            // and passes the answer on so Xenia goes straight into the game.
            if (game.System == GameSystem.xbox360 && !XeniaNotice.Acknowledged)
            {
                if (!await TextPrompt.ConfirmAsync(Window, "Xenia's notice",
                        "Xenia is not for enabling illegal activity, and support is unavailable for illegally obtained software. Play games you own: Xenia's quickstart guide explains how to use digital or physical games from your own Xbox 360.",
                        "I agree", "Cancel"))
                    return;
                XeniaNotice.Acknowledge();
            }
            PlayHosted(game, emulator);
            return;
        }
        if (!CoreCatalog.CanPlay(game.System))
        {
            Window.ShowToast(CoreCatalog.Unplayable(game.System));
            return;
        }
        // It froze or crashed last time with cheats on: asked once.
        if (CheatFreeze.Take(game.Id) is { } incident
            && await TextPrompt.ConfirmAsync(Window, CheatFreeze.Title(incident), CheatFreeze.Message(incident), "Turn them off", "Keep them on"))
            CheatFreeze.TurnOff(incident, game.Id);
        Window.CloseSheet();
        // An encrypted 3DS game is decrypted once, into the data folder, before it starts (as on iPhone).
        if (game.System == GameSystem.n3ds && N3dsDecryption.Available)
        {
            string source;
            try { source = Archives.Playable(game); }
            catch (Exception error) { Window.ShowToast(error.Message); return; }
            if (N3dsDecryption.NeedsDecryption(game, source))
            {
                var card = new N3dsDecryptionView(this, game, source);
                Window.ShowSheet(card);
                if (!await card.Finished) return;
            }
        }
        // The loading screen goes up at once, full screen, while the core loads (seconds for Dolphin, PCSX2 or
        // Azahar), as the iPhone shows it; the game's window takes over from it.
        var launch = LaunchWindow(game);
        launch.Show();
        launch.Activate();
        EmulatorSession session;
        var joining = _joining;
        _joining = null;
        var hosting = _hosting;
        _hosting = null;
        var match = _match;
        _match = null;
        ControllerManager.GameRumbleOff = GamePreferences.For(game.Id).RumbleOff == true;
        try { session = await EmulatorSession.StartAsync(game, Pad, Controls.PadTable(game.System, game.Id), joining?.game.Options, match?.start); }
        catch (Exception error)
        {
            if (match is { } lost)
            {
                CoreChoice.ForOnline = null;
                lost.start.Net.Dispose();
                EmulatorSession.ClearMatchEnvironment();
            }
            if (joining is { } failed) { CoreChoice.ForOnline = null; CoreChoice.OptionsForOnline = null; _ = failed.session.DeclineAsync("the game didn't start on their PC"); }
            if (hosting != null) { CoreChoice.ForOnline = null; CoreChoice.OptionsForOnline = null; hosting.Dispose(); }
            launch.Close();
            Window.Show();
            Window.Activate();
            // The problem card (GameProblemView), with Send report and Copy, instead of a toast.
            ShowStartProblem(game, error);
            return;
        }
        game.LastPlayedAt = DateTime.UtcNow;
        Library.NotifyChanged();
        var started = DateTime.UtcNow;
        _playing = game.Id;
        var player = new PlayerWindow(this, session);
        var clock = new PlayClock(game, () => session.Paused, Library.Save);
        if (joining is { } join)
        {
            player.AttachNetplay(join.session);
            session.Netplay = join.session;
            _ = join.session.AcceptAsync();
        }
        if (hosting != null)
        {
            player.AttachNetplay(hosting);
            session.Netplay = hosting;
            _ = hosting.ChangeCoreAsync(player.OnlineGame());
        }
        if (match is { } playing)
        {
            // The room was attached before the first frame (EmulatorSession.StartAsync): the new game waits at frame 0.
            player.AttachNetplay(playing.start.Net);
            playing.done();
        }
        player.Closed += (_, _) =>
        {
            if (joining != null || hosting != null || match != null) { CoreChoice.ForOnline = null; CoreChoice.OptionsForOnline = null; CoreChoice.SharedForOnline = null; }
            clock.Stop();
            KeepSaves(game, started);
            Library.NotifyChanged();
            _playing = null;
            if (_restartMatch is { } again && again.session == session)
            {
                _restartMatch = null;
                _ = RelaunchMatchAsync(game, session, again.net, again.files, again.clock, again.options, again.done);
                return;
            }
            if (match is { } ended)
            {
                // The match is over: the next game starts on its own clock, with MAME's recompiler.
                EmulatorSession.ClearMatchEnvironment();
                if (ended.start.Net.IsHost) _ = Task.Run(() => BringBackMatchSaves(game, session));
            }
            if (_restartOnline is { } online && online.session == session)
            {
                _restartOnline = null;
                _ = RelaunchOnlineAsync(game, session, online.net, online.core, online.options);
                return;
            }
            if (_restartWith is { } pending && pending.session == session)
            {
                _restartWith = null;
                _ = RelaunchWithSaveAsync(game, session, pending.path);
                return;
            }
            _ = Library.FillMissingFactsAsync();
            // The session has written its last battery save by now (the window closes after it).
            Avalonia.Threading.DispatcherTimer.RunOnce(() => SyncNow(quiet: true), TimeSpan.FromSeconds(2));
            Window.Aurora.Animating = true;
            Window.Show();
            Window.Activate();
            Window.ShowHome();
            OfferCrashReport();
        };
        Window.Aurora.Animating = false;
        Audio.GamePlaying = true;
        player.Closed += (_, _) => Audio.GamePlaying = false;
        player.Show();
        player.Activate();
        // The library steps aside while a game plays, so it can't cover the game or keep the taskbar up.
        Window.Hide();
        // The game window is up and showing the same screen: the launch window goes a moment later.
        Avalonia.Threading.DispatcherTimer.RunOnce(launch.Close, TimeSpan.FromMilliseconds(250));
    }

    /// The game's saves into its history (SaveVault), once it has written the last of them.
    private static void KeepSaves(Game game, DateTime started) => _ = System.Threading.Tasks.Task.Run(async () =>
    {
        await System.Threading.Tasks.Task.Delay(800);
        SaveVault.KeepAfterPlaying(game, started);
    });

    /// Full screen like the game's window, with the game's loading screen (cover, console, the hopping mark).
    private Window LaunchWindow(Game game) => new()
    {
        Title = $"{game.DisplayTitle} - Kestrel Lab",
        Icon = Window.Icon,
        Background = Avalonia.Media.Brushes.Black,
        WindowState = TestScripts.Script == null && !Settings.WindowedGames ? WindowState.FullScreen : WindowState.Normal,
        Width = 1280,
        Height = 800,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        Content = new GameLoadingView(game, immediate: true),
    };

    /// Switch (Ryujinx in this process), Xbox 360, PS3 and Switch 2 (their emulator's window inside this one): the
    /// same loading screen and pause card as every other game. What's missing (keys, firmware) is said before anything
    /// starts; an emulator that fails comes back to the library with a message, never a window left open.
    private void PlayHosted(Game game, ExternalEmulator emulator)
    {
        if (!emulator.Available)
        {
            Window.ShowToast(CoreCatalog.Unplayable(game.System));
            return;
        }
        if (emulator.NotReady(game) is string reason)
        {
            Window.ShowToast(reason);
            return;
        }
        if (!File.Exists(game.Path) && !Directory.Exists(game.Path))
        {
            Window.ShowToast("The game's file isn't where it was added from.");
            return;
        }
        Window.CloseSheet();
        ControllerManager.GameRumbleOff = GamePreferences.For(game.Id).RumbleOff == true;
        Func<IHostedGame> make = emulator.InProcess
            ? () => new SwitchGame(game, Pad, Controls.PadTable(game.System, game.Id))
            : () => new HostedWindowGame(game, emulator, Pad);
        game.LastPlayedAt = DateTime.UtcNow;
        Library.NotifyChanged();
        var started = DateTime.UtcNow;
        _playing = game.Id;
        var player = new HostedPlayerWindow(this, make);
        var clock = new PlayClock(game, () => player.NotPlaying, Library.Save);
        player.Closed += (_, _) =>
        {
            var seconds = (DateTime.UtcNow - started).TotalSeconds;
            clock.Stop();
            KeepSaves(game, started);
            Library.NotifyChanged();
            _playing = null;
            Audio.GamePlaying = false;
            Log.Write($"{emulator.Name} game ended after {seconds:0} s");
            Avalonia.Threading.DispatcherTimer.RunOnce(() => SyncNow(quiet: true), TimeSpan.FromSeconds(2));
            Window.Aurora.Animating = true;
            Window.Show();
            Window.Activate();
            Window.ShowHome();
            OfferCrashReport();
        };
        Window.Aurora.Animating = false;
        Audio.GamePlaying = true;
        player.Show();
        player.Activate();
        Window.Hide();
    }
}
