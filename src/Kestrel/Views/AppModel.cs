using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Kestrel.Controller;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The app's shared state and its navigation (iOS AppModel): the library, settings, controllers and what is on screen.
public sealed class AppModel
{
    public LibraryStore Library { get; } = LibraryStore.Load();
    public AppSettings Settings { get; } = AppSettings.Load();
    public ControllerManager Pad { get; } = new();
    /// What each controller button and keyboard key does, per console.
    public ControlProfiles Controls { get; } = ControlProfiles.Load();
    public MenuAudio Audio { get; }
    public MainWindow Window { get; }

    public AppModel(MainWindow window)
    {
        Window = window;
        Audio = new MenuAudio(() => Settings.SoundLevel, () => Settings.MusicLevel);
        Audio.MusicChanged();
        Pad.OnCommand = command =>
        {
            if (MenuAudio.CueFor(command) is MenuAudio.Cue cue) Audio.Play(cue);
        };
        Pad.OnMenu = () => Window.TogglePanel();
        Library.DuplicatesRemoved += count => Window.ShowToast(count == 1 ? "Removed a duplicate game" : $"Removed {count} duplicate games");
        Pad.ConnectionChanged += () =>
        {
            if (Settings.Layout == AppSettings.LayoutMode.automatic) Window.ShowHome();
        };
    }

    /// Automatic: the grid while a controller is connected, touch (mouse) otherwise.
    public bool UsesGrid => Settings.Layout == AppSettings.LayoutMode.grid
        || (Settings.Layout == AppSettings.LayoutMode.automatic && Pad.IsConnected);

    public void SetLayout(AppSettings.LayoutMode mode)
    {
        Settings.Layout = mode;
        Settings.Save();
        Window.ShowHome();
    }

    public void CycleLayout() => SetLayout(Settings.Layout switch
    {
        AppSettings.LayoutMode.automatic => AppSettings.LayoutMode.grid,
        AppSettings.LayoutMode.grid => AppSettings.LayoutMode.touch,
        _ => AppSettings.LayoutMode.automatic,
    });

    /// Add games: a page offering game files, a folder, or a scan of a whole drive. Nothing is ever copied.
    public Task AddGamesAsync()
    {
        Window.ShowSheet(new SettingsView(this, SettingsView.AddGamesPage));
        return Task.CompletedTask;
    }

    /// The player picks a folder of their own games; it is scanned now and on every launch.
    public async Task AddFolderAsync()
    {
        var folders = await Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Add a folder of games",
            AllowMultiple = false,
        });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        if (!Settings.LibraryFolders.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            Settings.LibraryFolders.Add(path);
            Settings.Save();
        }
        var added = await Task.Run(() => Library.Scan(path));
        Library.NotifyChanged();
        // BIOS files and manuals kept beside the games are picked up too.
        var extras = await Task.Run(() => ImportExtras(FilesIn(path).Where(file => Manuals.IsManual(file) || SystemFile.Recognise(file) != null), quietUnmatched: true));
        Window.ShowToast((added == 0 ? "No new games in that folder" : added == 1 ? "Added 1 game" : $"Added {added} games") + extras.Summary);
        _ = Library.HashMissingAsync();
        FetchCovers();
    }

    /// The player picks one or more game files; each is played from where it is.
    public async Task AddFilesAsync()
    {
        var games = new FilePickerFileType("Games, BIOS and manuals")
        {
            Patterns = RomIdentifier.KnownExtensions.Concat(Manuals.Extensions).Concat(new[] { "bin", "rom", "bios", "txt", "dat", "pup", "keys" }).Distinct().Select(ext => "*." + ext).ToList(),
        };
        var files = await Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add games, BIOS files or manuals",
            AllowMultiple = true,
            FileTypeFilter = new[] { games, FilePickerFileTypes.All },
        });
        var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0) return;
        // BIOS files and manuals go to their places; everything else is offered to the library as a game.
        var extras = await Task.Run(() => ImportExtras(paths, quietUnmatched: false));
        var gamePaths = paths.Except(extras.Taken).ToList();
        var (added, unknown) = gamePaths.Count == 0 ? (0, new List<string>()) : await Task.Run(() => Library.AddFiles(gamePaths));
        Library.NotifyChanged();
        var gamesText = gamePaths.Count == 0 ? "" : unknown.Count switch
        {
            0 => added == 0 ? "Already in your library" : added == 1 ? "Added 1 game" : $"Added {added} games",
            1 when added == 0 => $"Kestrel Lab can't tell which console {unknown[0]} is for",
            _ => $"Added {added}; {unknown.Count} not recognised as games",
        };
        var text = (gamesText + extras.Summary).TrimStart(';', ' ');
        if (text.Length > 0) Window.ShowToast(char.ToUpperInvariant(text[0]) + text[1..]);
        _ = Library.HashMissingAsync();
        FetchCovers();
    }

    /// What ImportExtras did: the files it took, and a sentence ("; 2 BIOS files; a manual for Jeopardy!") to add
    /// to the games toast.
    private sealed record Extras(List<string> Taken, string Summary);

    /// Installs BIOS files where their cores look and matches manuals to games by name. Files that aren't either are
    /// left for the library. Runs off the UI thread.
    private Extras ImportExtras(IEnumerable<string> paths, bool quietUnmatched)
    {
        var taken = new List<string>();
        var bios = new List<string>();
        var manuals = new List<string>();
        var unmatched = new List<string>();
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
                else if (Manuals.IsManual(path))
                {
                    if (Manuals.Match(path, games) is Game game)
                    {
                        Manuals.Add(game, path);
                        manuals.Add(game.DisplayTitle);
                    }
                    else unmatched.Add(Path.GetFileName(path));
                    taken.Add(path);
                }
            }
            catch (Exception error) { Log.Write($"extras: {path}: {error.Message}"); }
        }
        var parts = new List<string>();
        if (bios.Count > 0) parts.Add(bios.Count == 1 ? $"added the {bios[0]}" : $"added {bios.Count} BIOS files");
        if (manuals.Count > 0) parts.Add(manuals.Count == 1 ? $"added the manual for {manuals[0]}" : $"added {manuals.Count} manuals");
        if (unmatched.Count > 0 && !quietUnmatched)
            parts.Add(unmatched.Count == 1 ? $"couldn't tell which game {unmatched[0]} is for; add it from the game's page" : $"couldn't match {unmatched.Count} manuals to games; add them from each game's page");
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
        var known = Library.Games.Select(game => game.Path).ToList();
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
        var added = found.Where(game => paths.Add(game.Path)).ToList();
        Library.Games.AddRange(added);
        Library.NotifyChanged();
        var stopped = cancel.IsCancellationRequested;
        _driveScan = null;
        ScanningDrive = null;
        ScanChanged?.Invoke();
        var drive = root.TrimEnd('\\');
        Window.ShowToast(added.Count == 0 ? $"No new games on {drive}" : $"Added {added.Count} game{(added.Count == 1 ? "" : "s")} from {drive}{(stopped ? " (stopped early)" : "")}");
        _ = Library.HashMissingAsync();
        FetchCovers();
    }

    public void StopDriveScan() => _driveScan?.Cancel();

    /// Rescans every library folder (at launch and from Settings).
    /// The first drive scan believed file extensions alone and took cache files for games; take those out once.
    private bool _fetchingCovers;

    /// Fetches box art for games without a picture, one at a time in the background. A game that wasn't found is
    /// remembered for two weeks, so it isn't asked for at every start.
    public async void FetchCovers()
    {
        if (_fetchingCovers || !Settings.FetchCovers) return;
        _fetchingCovers = true;
        try
        {
            var missed = CoverArt.Missed();
            var found = 0;
            foreach (var game in Library.Games.ToList())
            {
                if (!Settings.FetchCovers) break;
                if (missed.Contains(game.Id) || CoverArt.Declined(game) || CoverArt.PathFor(game) != null) continue;
                if (await CoverArt.FetchAsync(game))
                {
                    found++;
                    if (found % 8 == 1) Library.NotifyChanged();
                }
                else CoverArt.RememberMiss(game.Id);
            }
            if (found > 0) Library.NotifyChanged();
        }
        catch (Exception error) { Log.Write("covers: " + error.Message); }
        finally { _fetchingCovers = false; }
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
            if (folders.Count == 0) { Window.ShowToast("No game folders yet. Add one in Add games."); return; }
            Window.ShowToast(folders.Count == 1 ? "Looking in your game folder…" : $"Looking in your {folders.Count} game folders…");
        }
        var added = await Task.Run(() => folders.Sum(folder => Library.Scan(folder)));
        if (added > 0) Library.NotifyChanged();
        if (report) Window.ShowToast(added == 0 ? "No new games in your folders" : added == 1 ? "Added 1 new game" : $"Added {added} new games");
        _ = Library.HashMissingAsync();
        FetchCovers();
    }

    public void OpenGame(Game game) => Window.ShowDetail(game);

    public async Task PlayAsync(Game game)
    {
        if (ExternalEmulator.For(game.System) is { } emulator)
        {
            PlayExternal(game, emulator);
            return;
        }
        if (!CoreCatalog.CanPlay(game.System))
        {
            Window.ShowToast(CoreCatalog.Unplayable(game.System));
            return;
        }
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
        EmulatorSession session;
        try { session = await EmulatorSession.StartAsync(game, Pad, Controls.PadTable(game.System)); }
        catch (Exception error)
        {
            Window.ShowToast(error.Message);
            return;
        }
        game.LastPlayedAt = DateTime.UtcNow;
        Library.NotifyChanged();
        var started = DateTime.UtcNow;
        var player = new PlayerWindow(this, session);
        player.Closed += (_, _) =>
        {
            game.PlaySeconds += (DateTime.UtcNow - started).TotalSeconds;
            Library.NotifyChanged();
            Window.Aurora.Animating = true;
            Window.Show();
            Window.Activate();
            Window.ShowHome();
        };
        Window.Aurora.Animating = false;
        Audio.GamePlaying = true;
        player.Closed += (_, _) => Audio.GamePlaying = false;
        player.Show();
        player.Activate();
        // The library steps aside while a game plays, so it can't cover the game or keep the taskbar up.
        Window.Hide();
    }

    /// Xbox 360, PS3 and Switch: the emulator runs full screen in its own window while the library steps aside. Holding
    /// Start and Back (Select) for 1.5 s, or closing the emulator's window, comes back.
    private void PlayExternal(Game game, ExternalEmulator emulator)
    {
        if (emulator.NotReady(game) is string reason)
        {
            Window.ShowToast(reason);
            return;
        }
        if (!File.Exists(game.Path))
        {
            Window.ShowToast("The game's file isn't where it was added from.");
            return;
        }
        Window.CloseSheet();
        System.Diagnostics.Process process;
        try { process = emulator.Start(game); }
        catch (Exception error)
        {
            Log.Write($"start {emulator.Name} {game.Path}: {error}");
            Window.ShowToast($"{emulator.Name} couldn't start: {error.Message}");
            return;
        }
        game.LastPlayedAt = DateTime.UtcNow;
        Library.NotifyChanged();
        var started = DateTime.UtcNow;
        Pad.GameHasInput = true;
        Audio.GamePlaying = true;
        Window.Aurora.Animating = false;
        Window.Hide();
        // Start + Back held: close the emulator.
        const int combo = 1 << ControllerManager.RetroStart | 1 << ControllerManager.RetroSelect;
        var heldSince = DateTime.MaxValue;
        var closing = false;
        var watch = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        watch.Tick += (_, _) =>
        {
            if ((Pad.PadButtons(0) & combo) != combo) { heldSince = DateTime.MaxValue; return; }
            if (heldSince == DateTime.MaxValue) heldSince = DateTime.UtcNow;
            if (closing || DateTime.UtcNow - heldSince < TimeSpan.FromSeconds(1.5)) return;
            closing = true;
            Task.Run(() => ExternalEmulator.Close(process));
        };
        watch.Start();
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            watch.Stop();
            var seconds = (DateTime.UtcNow - started).TotalSeconds;
            var code = process.ExitCode;
            process.Dispose();
            game.PlaySeconds += seconds;
            Library.NotifyChanged();
            Pad.GameHasInput = false;
            Audio.GamePlaying = false;
            Window.Aurora.Animating = true;
            Window.Show();
            Window.Activate();
            Window.ShowHome();
            Log.Write($"{emulator.Name} ended after {seconds:0} s, exit code {code}");
            if (seconds < 5 && code != 0 && !closing)
                Window.ShowToast($"{emulator.Name} closed straight away. Its log is in the data folder, under Emulators\\{emulator.Name}.");
        });
    }
}
