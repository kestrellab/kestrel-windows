using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// Where Kestrel Lab keeps its own files (saves, states, settings, the library list, system files, logs), in this
/// order: the folder the player chose in Settings (remembered in HKCU\Software\Kestrel Lab, DataFolder, so nothing
/// needs writing to C:), a data folder beside KestrelLab.exe (a portable copy, or an installer's "keep data with the
/// app"), or %APPDATA%\Kestrel Lab (the iOS app's Application Support).
public static class AppPaths
{
    private const string RegistryKey = @"Software\Kestrel Lab";
    private const string RegistryValue = "DataFolder";

    public static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kestrel Lab");
    public static string Portable => Path.Combine(AppContext.BaseDirectory, "data");

    public static string Root { get; private set; } = Ensure(Resolve());

    /// Set while switching to another install's data: nothing more is written until the app restarts.
    public static bool Switching { get; private set; }

    private static string Resolve()
    {
        // For tests: a data folder of their own, whatever this PC's player chose.
        if (Environment.GetEnvironmentVariable("KESTREL_DATA_FOLDER") is { Length: > 0 } testing) return testing;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegistryKey);
            if (key?.GetValue(RegistryValue) is string chosen && Directory.Exists(chosen)) return chosen;
        }
        catch (Exception) { }
        return Directory.Exists(Portable) ? Portable : Default;
    }

    /// The folder a chosen location becomes: a "Kestrel Lab" folder inside it, unless it is one already or already
    /// holds Kestrel Lab's files.
    public static string DataFolderFor(string picked)
    {
        picked = Path.GetFullPath(picked);
        if (Path.GetFileName(picked.TrimEnd('\\')).Equals("Kestrel Lab", StringComparison.OrdinalIgnoreCase)) return picked;
        if (File.Exists(Path.Combine(picked, "library.json")) || picked.Equals(Portable, StringComparison.OrdinalIgnoreCase)) return picked;
        return Path.Combine(picked, "Kestrel Lab");
    }

    /// Moves Kestrel Lab's files to `target` and uses it from now on. When `target` already holds Kestrel Lab's files
    /// (a copy from before, or another install's), those are used and the current ones stay where they are.
    /// Returns a sentence for the player. The caller saves the library and settings first.
    public static string MoveTo(string target, out bool adopted)
    {
        adopted = false;
        target = Path.GetFullPath(target).TrimEnd('\\');
        var current = Root.TrimEnd('\\');
        if (target.Equals(current, StringComparison.OrdinalIgnoreCase)) return "Your data is already there";
        if (target.StartsWith(current + "\\", StringComparison.OrdinalIgnoreCase) || current.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase))
            return "Pick a folder outside the current data folder";
        if (File.Exists(Path.Combine(target, "library.json")))
        {
            // This session's library and settings must not be written over the ones found there: the app restarts.
            Switching = true;
            adopted = true;
            Use(target);
            return $"Now using the Kestrel Lab data already in {target}";
        }
        Directory.CreateDirectory(target);
        var files = Directory.GetFiles(current, "*", SearchOption.AllDirectories);
        foreach (var file in files)
        {
            var copy = Path.Combine(target, Path.GetRelativePath(current, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
            if (new FileInfo(copy).Length != new FileInfo(file).Length) throw new IOException($"{copy} didn't copy whole");
        }
        Use(target);
        // Every file is in its new place; only now does the old folder go.
        try { Directory.Delete(current, recursive: true); }
        catch (Exception error) { Log.Write($"data folder: couldn't remove {current}: {error.Message}"); }
        return files.Length == 0 ? $"Kestrel Lab now keeps its data in {target}" : $"Moved your saves, states and settings to {target}";
    }

    private static void Use(string target)
    {
        Root = Ensure(target);
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RegistryKey);
        // The default and the portable folder are found without a setting.
        if (target.Equals(Default, StringComparison.OrdinalIgnoreCase) || (target.Equals(Portable.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            key.DeleteValue(RegistryValue, throwOnMissingValue: false);
        else
            key.SetValue(RegistryValue, target);
    }
    public static string LibraryFile => Path.Combine(Root, "library.json");
    public static string CollectionsFile => Path.Combine(Root, "collections.json");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    /// Battery saves: Saves\<game id>.sav, as on iOS.
    public static string Saves => Ensure(Path.Combine(Root, "Saves"));
    /// Where F9 recordings go unless Settings names another folder (AppSettings.RecordingFolder).
    public static string Recordings => Ensure(Path.Combine(Root, "Recordings"));
    /// Save states: States\<game id>\manual-<n>.state and .png, as on iOS.
    public static string States => Ensure(Path.Combine(Root, "States"));
    /// The player's own BIOS and firmware files for cores that need them. Kestrel Lab never supplies or fetches them.
    public static string SystemFiles => Ensure(Path.Combine(Root, "System"));
    public static string Logs => Ensure(Path.Combine(Root, "Logs"));
    /// Cores ship beside the app in cores\.
    public static string Cores => Path.Combine(AppContext.BaseDirectory, "cores");

    public static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}

public sealed class AppSettings
{
    public enum LayoutMode { automatic, grid, touch }

    [JsonConverter(typeof(JsonStringEnumConverter<LayoutMode>))]
    public LayoutMode Layout { get; set; } = LayoutMode.touch;
    /// 1: the layout was set back to Automatic once (2026-12-10), the default, so a controller switches it again.
    public int LayoutVersion { get; set; }
    public bool HideGameNames { get; set; }
    /// The controller grid's tiles: landscape (wide 920×430 game art) instead of portrait covers.
    public bool LandscapeTiles { get; set; }
    /// How the home grid's tiles stand off the background (TileStyle: plain, card, glow, gameCase, shelf).
    public string TileStyle { get; set; } = "plain";
    /// The Jump back in layout (DeckStyle: spotlight, stacks, cinema, spines).
    public string DeckStyle { get; set; } = "spotlight";
    /// Screen effects' defaults for handheld and TV consoles (a game can choose its own in Game settings).
    public ScreenEffect HandheldEffect { get; set; }
    /// The picture's shape for every game that doesn't choose its own (Texel's all-games picture fit).
    [JsonConverter(typeof(JsonStringEnumConverter<GamePreferences.AspectMode>))]
    public GamePreferences.AspectMode DefaultAspect { get; set; } = GamePreferences.AspectMode.original;
    public ScreenEffect TvEffect { get; set; }
    /// Settings › Display › DS and 3DS screen layouts (DualScreens); a game can choose its own in Game settings.
    public string DsScreenLayout { get; set; } = DualScreens.Stacked;
    public string N3dsScreenLayout { get; set; } = DualScreens.Stacked;
    /// The language games are told to use; null is Automatic (Windows' display language).
    public GameLanguage? GameLanguage { get; set; }
    /// A frame counter in the corner while playing.
    public bool ShowFrameRate { get; set; }
    /// Ambient glow: the game's colours, blurred and dimmed, fill the bars beside the picture (iOS ambientGlow).
    public bool AmbientGlow { get; set; } = true;
    /// The time of day in the corner while playing (iOS showClockInGame).
    public bool ShowClock { get; set; }
    /// Settings › About: look for a newer release on GitHub each time the app opens (on; earlier versions had it off,
    /// UpdatesVersion turns it on once).
    public bool CheckForUpdates { get; set; } = true;
    public int UpdatesVersion { get; set; }
    /// Settings › Manuals: look up a manual on ScreenScraper for each game added (off until turned on).
    public bool AutoDownloadManuals { get; set; }
    /// Which artwork leads a game's page (the iPhone's detail.coverStyle): its box cover, or the wide art.
    public bool DetailWideArt { get; set; }
    /// Game page artwork: "box", "wide", or "automatic" (the wide art when the game has a proper wide picture, else its
    /// box art). Unset in settings from before it: follows DetailWideArt.
    public string? DetailArt { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string DetailArtMode => DetailArt ?? (DetailWideArt ? "wide" : "box");
    public DateTime? LastUpdateCheck { get; set; }
    /// Controller rumble (on by default) and its strength, 0.1 to 1 (iOS controllerRumble and its strength).
    public bool Rumble { get; set; } = true;
    public double RumbleStrength { get; set; } = 1;
    /// The library's order: title, recentlyPlayed, playtime or recentlyAdded (iOS library.sort).
    public string LibrarySort { get; set; } = "title";
    /// Settings › Save backup: put save states in the backup too (iOS saveBackup.includeStates).
    public bool BackupIncludesStates { get; set; }
    /// The welcome tour has been shown (or skipped), or the library already had games when it was added.
    public bool OnboardingDone { get; set; }
    /// The version whose What's New was last shown (or recorded silently on a fresh install).
    public string? WhatsNewVersion { get; set; }
    public double SoundLevel { get; set; } = 0.4;
    public double GameLevel { get; set; } = 1;
    /// Menu music (an ambient chord, as on iPhone); off by default there too.
    public double MusicLevel { get; set; }
    /// Settings › Playing › Sound delay in milliseconds (the iPhone's sound.latency); 60 is Automatic.
    public int SoundLatencyMs { get; set; } = 60;
    /// Settings › Playing › Smooth frame pacing: games keep time with the monitor's refresh when their frame rate fits
    /// it, else with an even clock, instead of the sound card's bursts (EmulatorSession, DisplayClock). Off by default.
    public bool FollowDisplay { get; set; }
    /// Settings › Recordings folder (F9 videos); null: AppPaths.Recordings, in the data folder (not Videos, on C:).
    public string? RecordingFolder { get; set; }
    /// Settings › Playing › Performance profile (the iPhone's performanceProfile): "quality", "balanced" or "performance".
    public string PerformanceProfile { get; set; } = "balanced";
    /// Settings › Playing › Run-ahead (the iPhone's runAhead.frames): 0 off, 1 or 2 frames, for the consoles that can.
    public int RunAheadFrames { get; set; }
    /// Settings › Controls › Phones as controllers: phones on the home network can join as controllers.
    public bool PhoneControllers { get; set; }
    /// Only read from earlier builds (Emulation.PspAdHoc moves these to OnlinePlay): "off", "public" (a community server), "host" (this PC is the server) or "join".
    public string PspAdHoc { get; set; } = "off";
    /// Settings › Display › Colour theme (Design.ThemePalette's name) and the app icon.
    public string ColorTheme { get; set; } = "neon";
    public bool IconFollowsTheme { get; set; } = true;
    public string AppIcon { get; set; } = "Classic";
    /// The name friends see in Kestrel netplay.
    public string NetplayName { get; set; } = Environment.UserName;
    public string PspAdHocServer { get; set; } = "socom.cc";
    /// The friend's address for "join".
    public string PspAdHocAddress { get; set; } = "";
    /// This PC's PSP network address (12 hex digits), made once so two players never share one.
    public string? PspMacAddress { get; set; }
    /// The menu music track (the iPhone's menuMusic.track): glass, deep, warm, arcade, lofi, ambient or synthwave;
    /// or "user:" and a song of the player's own (UserMusic).
    public string MenuTrack { get; set; } = "glass";
    public bool KeepAwake { get; set; } = true;
    /// Wii motion from a DSU ("cemuhook") server: a phone app, DS4Windows, BetterJoy. Used only by games set to DSU.
    public string DsuHost { get; set; } = "127.0.0.1";
    public int DsuPort { get; set; } = 26760;
    /// Wii motion: the controller buttons and keyboard key that make where the player points the middle of the screen.
    public string RecenterCombo { get; set; } = "L3 + R3";
    public string RecenterKey { get; set; } = "Home";
    public static readonly string[] RecenterCombos = { "L3 + R3", "Select + R3", "Select + L3", "Off" };
    public static readonly string[] RecenterKeys = { "Home", "End", "F5", "F6", "F7", "F8", "Insert", "Off" };
    /// Settings › RetroAchievements › Show challenge badges (the iPhone's retroAchievementsShowChallengeBadges): badges
    /// of the achievements a game is tracking right now, at the top of the screen. Off hides the badges only.
    public bool ShowChallengeBadges { get; set; } = true;
    /// Look up box art by name in the libretro-thumbnails database (iOS does this on import).
    public bool FetchCovers { get; set; } = true;
    /// Seconds between automatic saves while playing; 0 is off (iOS RewindTimelineView.intervals).
    public int AutoSaveSeconds { get; set; } = 60;
    /// Automatic saves kept for each game (SaveStateStore.AutoLimit).
    public int AutoSavesKept { get; set; } = 40;
    public static readonly int[] AutoSavesKeptChoices = { 10, 20, 40, 100 };
    /// Versions of a game's own save kept as it's closed (SaveVault); 0 is off. Named ones aren't counted.
    public int SaveVersionsKept { get; set; } = 20;
    public static readonly int[] SaveVersionsKeptChoices = { 0, 10, 20, 50 };
    /// A game's regions and revisions shown as one in the library (DiscSets.OnePerGame).
    public bool GroupVersions { get; set; } = true;
    /// A game goes on from its newest save state when it starts, and is saved as it's left.
    public bool ResumeGames { get; set; }
    /// Games open in a window instead of full screen (F11 changes it while playing).
    public bool WindowedGames { get; set; }
    /// The taskbar button's menu lists the games played last (JumpList).
    public bool TaskbarRecent { get; set; } = true;
    /// TV mode: the library fills the screen and everything is drawn larger, for a controller from the sofa.
    public bool TvMode { get; set; }
    public static readonly int[] AutoSaveChoices = { 0, 10, 30, 60, 120 };
    /// Settings' core for each console that has more than one (Emulation.CoreChoice): console (GameSystem's name) to the
    /// core's DLL name without ".dll". A console missing here is Automatic.
    public Dictionary<string, string> CoreDefaults { get; set; } = new();
    /// Wii games start with a MotionPlus on the Remote (the iPhone's wii.motionPlus); a game can choose otherwise.
    public bool WiiMotionPlus { get; set; }
    /// Wii games swing the Remote with the right stick (the iPhone's wii.stickSwing); a game can choose otherwise.
    public bool WiiStickSwing { get; set; }
    /// How fast fast-forward runs (2 to 8 times), for games without their own (GamePreferences.FastForwardSpeed).
    public int FastForwardSpeed { get; set; } = 4;
    /// Discord shows the game being played (Emulation.DiscordPresence); off until the player turns it on.
    public bool DiscordPresence { get; set; }

    public static string AutoSaveLabel(int seconds) => seconds switch
    {
        0 => "Off",
        < 60 => $"Every {seconds} s",
        60 => "Every minute",
        _ => $"Every {seconds / 60} min",
    };
    public List<string> LibraryFolders { get; set; } = new();
    /// Games the player left out when adding them (the list before adding): folder scans pass over them, and adding
    /// the file again brings it back.
    public List<string> LeftOutGames { get; set; } = new();
    /// Set once the library has been tidied of files the first drive scan wrongly took for games.
    public bool DriveScanTidied { get; set; }
    /// A folder the player chose (OneDrive, Dropbox, Google Drive...). Null means iCloud Drive, found automatically.
    public string? SyncFolder { get; set; }
    /// Serves a sync folder to paired iPhones on the home network (docs/wifi-sync.md).
    public bool WifiSync { get; set; }
    /// Two-way sync (PLAN step 4): this PC publishes its battery saves and states and takes the other devices' ones.
    /// Off until the player turns it on: until then the sync folder is only read.
    public bool SyncBothWays { get; set; }
    /// This PC's ID in the cloud library (a device's catalog and its save revisions carry it).
    public Guid? SyncDeviceId { get; set; }
    /// This PC's play-history ID, apart from the other so its time is never counted under two names.
    public Guid? SyncPlayId { get; set; }
    /// This PC's games the player chose to send to their other devices through Cloud Sync.
    public List<Guid> SyncSendGames { get; set; } = new();
    /// Whether a sync brings every BIOS, key and firmware file this PC is missing. Off: only those marked in the picker.
    public bool SyncAllSystemFiles { get; set; }
    /// HD texture packs go both ways through Cloud Sync (off at first: they can be large). Over Wi-Fi the PC's own are
    /// always listed, so a phone doesn't send one the PC has.
    public bool SyncTexturePacks { get; set; }
    /// Manuals go both ways through Cloud Sync.
    public bool SyncManuals { get; set; } = true;
    /// This PC's system files the player chose to send (SyncConsoles.Group).
    public List<string> SyncSendFiles { get; set; } = new();
    /// Lets the other devices see this PC's other games and ask for them; nothing is uploaded until one does.
    public bool SyncOfferGames { get; set; } = true;
    /// Asked of the other devices and not here yet: games by key, system files by path and SHA-256.
    public List<string> SyncWantGames { get; set; } = new();
    public Dictionary<string, string> SyncWantFiles { get; set; } = new();
    /// What came because another device sent it: added once, so removing it here doesn't bring it back.
    public List<string> SyncAdded { get; set; } = new();
    /// Devices the player chose to forget in Settings › Cloud Sync: their lists leave the sync folder at the next sync.
    public List<Guid> SyncForget { get; set; } = new();
    /// Games to add to Steam's library (true) or take out of it (false) once Steam is closed (SteamShortcuts).
    public Dictionary<Guid, bool> SteamPending { get; set; } = new();
    /// Kid mode (KidMode): on, its PIN (salted and hashed), the games shown ("" all, "favorites", or a collection's ID),
    /// and whether it also fills the screen and stays open.
    public bool KidMode { get; set; }
    public string? KidPin { get; set; }
    public string KidGames { get; set; } = "";
    public bool KidKiosk { get; set; }

    /// With Wi-Fi sync on, the PC syncs with the folder it serves the iPhone; otherwise the chosen folder, or iCloud Drive's.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? EffectiveSyncFolder => WifiSync && SyncFolder == null ? Sync.WifiSyncServer.Folder : SyncFolder ?? Sync.SyncLibrary.FindICloudLibrary();

    public static string LayoutLabel(LayoutMode mode) => mode switch
    {
        LayoutMode.grid => "Console grid",
        _ => "Library",
    };

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// The app's settings once loaded, for code without the app model (a game's core options).
    [System.Text.Json.Serialization.JsonIgnore] public static AppSettings? Shared { get; private set; }

    public static AppSettings Load() => Shared = LoadFile();

    private static AppSettings LoadFile()
    {
        try
        {
            if (AtomicFile.ReadJson<AppSettings>(AppPaths.SettingsFile, Options, "settings") is AppSettings loaded)
            {
                if (loaded.UpdatesVersion < 1)
                {
                    loaded.CheckForUpdates = true;
                    loaded.UpdatesVersion = 1;
                    loaded.Save();
                }
                // The home is now the player's one choice, and a controller works in both: Automatic (which switched
                // with a controller) becomes the console grid it showed with one.
                if (loaded.LayoutVersion < 2)
                {
                    if (loaded.Layout == LayoutMode.automatic) loaded.Layout = LayoutMode.grid;
                    loaded.LayoutVersion = 2;
                    loaded.Save();
                }
                return loaded;
            }
        }
        catch (Exception error) { Log.Write("settings: " + error.Message); }
        return new AppSettings();
    }

    public void Save()
    {
        try { AtomicFile.Write(AppPaths.SettingsFile, JsonSerializer.SerializeToUtf8Bytes(this, Options)); }
        catch (Exception error) { Log.Write("settings: " + error.Message); }
    }
}

/// The player's games: folders they added, scanned for files whose extension names a console.
public sealed class LibraryStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public List<Game> Games { get; private set; } = new();
    public event Action? Changed;

    public static LibraryStore Load()
    {
        var store = new LibraryStore();
        try
        {
            store.Games = AtomicFile.ReadJson<List<Game>>(AppPaths.LibraryFile, Options, "library") ?? new();
            // Titles added with a second extension still on them ("Curious George.xiso") lose it.
            var leftover = store.Games.Where(g => Game.WithoutLeftoverExtension(g.Title) != null).ToList();
            foreach (var game in leftover) game.Title = Game.WithoutLeftoverExtension(game.Title)!;
            if (leftover.Count > 0) store.Save();
            // Switch updates and DLC listed as games by earlier versions go with their games instead.
            var addOns = store.Games.Where(g => g.System is GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 && SwitchContent.IsAddOn(g.Path)).ToList();
            if (addOns.Count > 0)
            {
                SwitchContent.Remember(addOns.Select(g => g.Path));
                store.Games.RemoveAll(addOns.Contains);
                store.Save();
            }
        }
        catch (Exception error) { Log.Write("library: " + error.Message); }
        store.LoadCollections();
        return store;
    }

    public void Save()
    {
        try { AtomicFile.Write(AppPaths.LibraryFile, JsonSerializer.SerializeToUtf8Bytes(Games, Options)); }
        catch (Exception error) { Log.Write("library: " + error.Message); }
    }

    public void NotifyChanged()
    {
        Save();
        Changed?.Invoke();
    }

    /// Kid mode's choice of games (KidMode.Filter); null shows everything.
    public Func<Game, bool>? KidFilter;

    /// The games the home screens show.
    public IEnumerable<Game> Shown => KidFilter is { } filter ? Games.Where(filter) : Games;

    /// Systems with at least one game, in tab order.
    public IReadOnlyList<GameSystem> SystemsInLibrary =>
        GameSystems.TabOrder.Where(system => Shown.Any(game => game.System == system)).ToList();

    /// The library's order (AppSettings.LibrarySort), set by the app.
    public static string SortOrder = "title";

    public IEnumerable<Game> GamesIn(GameSystem? system)
    {
        var games = Shown.Where(game => system == null || game.System == system);
        var byTitle = StringComparer.CurrentCultureIgnoreCase;
        return SortOrder switch
        {
            "recentlyPlayed" => games.OrderByDescending(game => game.LastPlayedAt ?? DateTime.MinValue).ThenBy(game => game.DisplayTitle, byTitle),
            "playtime" => games.OrderByDescending(game => game.TotalPlaySeconds).ThenBy(game => game.DisplayTitle, byTitle),
            "recentlyAdded" => games.OrderByDescending(game => game.AddedAt).ThenBy(game => game.DisplayTitle, byTitle),
            "releaseYear" => games.OrderByDescending(game => game.ReleaseYear ?? int.MinValue).ThenBy(game => game.DisplayTitle, byTitle),
            _ => games.OrderBy(game => game.DisplayTitle, byTitle),
        };
    }

    public static readonly (string Value, string Label)[] Sorts =
        { ("title", "Title"), ("recentlyPlayed", "Recently played"), ("playtime", "Most played"), ("recentlyAdded", "Recently added"), ("releaseYear", "Release year") };

    /// The games added most recently, newest first (the Newly added tab).
    public IReadOnlyList<Game> NewlyAdded => Shown.OrderByDescending(game => game.AddedAt).Take(40).ToList();

    public IReadOnlyList<Game> RecentGames =>
        Shown.Where(game => game.LastPlayedAt != null).OrderByDescending(game => game.LastPlayedAt).ToList();

    /// Jump back in: recently played first; with nothing played yet, the newest additions (Quick play).
    public IReadOnlyList<Game> QuickPlayGames(GameSystem? system)
    {
        var pool = Shown.Where(game => system == null || game.System == system).ToList();
        var recent = pool.Where(game => game.LastPlayedAt != null).OrderByDescending(game => game.LastPlayedAt).Take(10).ToList();
        return recent.Count > 0 ? recent : pool.OrderByDescending(game => game.AddedAt).Take(10).ToList();
    }

    /// Every file the library already accounts for: each game's own file and the copies folded into it.
    public IEnumerable<string> KnownPaths => Games.SelectMany(game => new[] { game.Path }.Concat(game.OtherCopies ?? new()).Concat(game.MoreDiscs ?? new()));

    /// Adds every game file under a folder (and its subfolders). Files already in the library are kept as they are.
    /// The games in a folder that aren't listed yet; run off the UI thread, then Add them on it (the list is the UI's).
    public List<Game> FindNew(string folder, IReadOnlyCollection<string> known) => Walk(folder, strict: false, known, null, CancellationToken.None);

    public int Add(IReadOnlyCollection<Game> found)
    {
        var known = Games.Select(g => g.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = found.Where(g => known.Add(g.Path)).ToList();
        Games.AddRange(fresh);
        return fresh.Count;
    }

    /// Looks through a whole drive once: everywhere but Windows, installed programs, app data, the recycle bin and
    /// other folders games don't live in. Extensions other programs also use are skipped (RomIdentifier.Ambiguous).
    /// Runs off the UI thread and returns the new games without touching the library; the caller adds them.
    /// `progress` gets the folder being read and the games found so far, every few hundred files.
    public static List<Game> ScanDrive(string root, IEnumerable<string> known, Action<string, int, long>? progress, CancellationToken cancel) =>
        Walk(root, strict: true, known, progress, cancel);

    /// How many Switch updates and DLC the last AddFiles kept for their games.
    public int AddOnsAdded { get; private set; }

    /// Why PS3 packages in the last AddFiles couldn't be installed (RPCS3 missing, a package it refused), for the toast.
    public List<string> Ps3InstallProblems { get; private set; } = new();

    /// Why PS Vita packages in the last AddFiles couldn't be installed (Vita3K missing, no licence, a package it refused), for the toast.
    public List<string> VitaInstallProblems { get; private set; } = new();

    /// Adds a file as a game for the console the player picked for it (AddFiles couldn't tell).
    public bool AddFileAs(string file, GameSystem system)
    {
        if (!File.Exists(file)) return false;
        var path = Sync.CloudFiles.InICloudDrive(file) ? Sync.CloudFiles.TakeFromICloud(file, system.Name()) : file;
        if (KnownPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) return false;
        Games.Add(new Game { Title = ConsoleFolders.TitleFor(file, system), System = system, Path = path, SizeBytes = new FileInfo(path).Length });
        return true;
    }

    /// Adds files the player picked one by one. Returns how many were added and the files Kestrel Lab couldn't place.
    public (int added, List<string> unknown) AddFiles(IEnumerable<string> files)
    {
        var known = new HashSet<string>(KnownPaths, StringComparer.OrdinalIgnoreCase);
        var added = 0;
        var unknown = new List<string>();
        var addOns = new List<string>();
        var ps3Packages = new List<string>();
        var xboxContent = new List<string>();
        var vitaPackages = new List<string>();
        var n3dsAddOns = new List<string>();
        foreach (var file in files)
        {
            if (!File.Exists(file)) continue;
            // An Xbox 360 title update, DLC or install disc goes into Xenia for its game (one listed by mistake before
            // leaves the library).
            if (Emulation.XboxContent.Handles(file))
            {
                xboxContent.Add(file);
                Games.RemoveAll(g => string.Equals(g.Path, file, StringComparison.OrdinalIgnoreCase));
                continue;
            }
            // A 3DS update or DLC goes into the 3DS core's SD card for its game, likewise.
            if (Emulation.N3dsContent.IsAddOn(file))
            {
                n3dsAddOns.Add(file);
                Games.RemoveAll(g => string.Equals(g.Path, file, StringComparison.OrdinalIgnoreCase));
                continue;
            }
            if (known.Contains(file)) continue;
            // A Switch update or DLC goes with its game, wherever the file is: it's remembered, not listed.
            if (SwitchContent.IsAddOn(file)) { addOns.Add(file); continue; }
            // A PS3 package or licence is installed into RPCS3 below; the game it installs is what the library lists.
            if (Emulation.Ps3Packages.Handles(file)) { ps3Packages.Add(file); continue; }
            // A PS Vita package or licence (work.bin, .rif, zRIF text) is installed into Vita3K below, likewise.
            if (Emulation.VitaPackages.Handles(file)) { vitaPackages.Add(file); continue; }
            if (RomIdentifier.Classify(file) is not GameSystem system)
            {
                unknown.Add(file);
                continue;
            }
            // iCloud Drive can only live on C:: a game from it is copied into the data folder and its iCloud copy freed.
            var path = Sync.CloudFiles.InICloudDrive(file) ? Sync.CloudFiles.TakeFromICloud(file, system.Name()) : file;
            if (path != file && known.Contains(path)) continue;
            Games.Add(new Game { Title = ConsoleFolders.TitleFor(file, system), System = system, Path = path, SizeBytes = new FileInfo(path).Length });
            known.Add(path);
            known.Add(file);
            added++;
        }
        if (addOns.Count > 0) SwitchContent.Remember(addOns);
        AddOnsAdded = addOns.Count;
        Ps3InstallProblems = new List<string>();
        if (ps3Packages.Count > 0)
        {
            var installed = Emulation.Ps3Packages.Install(ps3Packages);
            foreach (var eboot in installed.Games.Where(eboot => !known.Contains(eboot)))
            {
                Games.Add(new Game { Title = ConsoleFolders.TitleFor(eboot, GameSystem.ps3), System = GameSystem.ps3, Path = eboot,
                                     SizeBytes = FolderSize(Path.GetDirectoryName(Path.GetDirectoryName(eboot)!)!) });
                known.Add(eboot);
                added++;
            }
            // An update, a DLC or a licence goes with its game, like a Switch add-on.
            AddOnsAdded += installed.AddOns + installed.Licences;
            Ps3InstallProblems = installed.Problems;
        }
        if (xboxContent.Count > 0)
        {
            var installed = Emulation.XboxContent.Install(xboxContent);
            AddOnsAdded += installed.Installed;
            Ps3InstallProblems.AddRange(installed.Problems);
        }
        if (n3dsAddOns.Count > 0)
        {
            var installed = Emulation.N3dsContent.Install(n3dsAddOns);
            AddOnsAdded += installed.Installed;
            Ps3InstallProblems.AddRange(installed.Problems.Select(problem => problem.TrimEnd('.')));
        }
        VitaInstallProblems = new List<string>();
        if (vitaPackages.Count > 0)
        {
            var installed = Emulation.VitaPackages.Install(vitaPackages);
            added += AddVitaGames(installed, known);
            // An update, a DLC, a theme or a licence goes with its game, like a PS3 add-on.
            AddOnsAdded += installed.AddOns + installed.Licences;
            VitaInstallProblems = installed.Problems;
        }
        return (added, unknown);
    }

    /// The games a PS Vita install made (their eboot.bin in Vita3K's storage), listed once.
    public int AddVitaGames(Emulation.VitaPackages.Result installed, HashSet<string>? known = null)
    {
        known ??= new HashSet<string>(KnownPaths, StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var eboot in installed.Games.Where(eboot => !known.Contains(eboot)))
        {
            Games.Add(new Game { Title = ConsoleFolders.TitleFor(eboot, GameSystem.vita), System = GameSystem.vita, Path = eboot,
                                 SizeBytes = FolderSize(Path.GetDirectoryName(eboot)!) });
            known.Add(eboot);
            added++;
        }
        return added;
    }

    /// Folder names a drive scan never enters, wherever they are.
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "AppData", "$Recycle.Bin", "System Volume Information",
        "$WINDOWS.~BT", "$Windows.~WS", "$WinREAgent", "Recovery", "MSOCache", "PerfLogs", "WindowsApps", "WpSystem", "Config.Msi",
        "node_modules", ".git", ".svn", "__pycache__", "Microsoft", "Temp", "steamapps", "XboxGames", "Epic Games",
        "BurstCache", "Cache", "Caches", "obj", "ShaderCache", "Unity", "Unreal Projects",
    };

    /// A folder a whole-drive scan stays out of: system and program folders, caches, folders whose names start with a
    /// dot, and source-code checkouts (their test programs are not a game collection).
    private static bool SkipsFolder(string folder)
    {
        var name = Path.GetFileName(folder);
        if (name.StartsWith('.') || SkippedFolders.Contains(name)) return true;
        if (folder.StartsWith(AppPaths.Root, StringComparison.OrdinalIgnoreCase)) return true;
        var git = Path.Combine(folder, ".git");
        return Directory.Exists(git) || File.Exists(git);
    }

    /// Whether a whole-drive scan would leave this file out. Used once to tidy libraries filled by the first drive
    /// scan, which believed file extensions alone.
    public static bool DriveScanWouldSkip(string file)
    {
        if (RomIdentifier.Classify(file, strict: true) == null) return true;
        for (var folder = Path.GetDirectoryName(file); !string.IsNullOrEmpty(folder) && Path.GetDirectoryName(folder) != null;
             folder = Path.GetDirectoryName(folder))
            if (SkipsFolder(folder)) return true;
        return false;
    }

    /// `progress` gets the folder being read, the games found and the bytes of files looked at so far.
    private static List<Game> Walk(string root, bool strict, IEnumerable<string> knownPaths, Action<string, int, long>? progress, CancellationToken cancel)
    {
        var found = new List<Game>();
        if (!Directory.Exists(root)) return found;
        var known = new HashSet<string>(knownPaths, StringComparer.OrdinalIgnoreCase);
        var seen = 0;
        long bytes = 0;
        // Links and junctions are not followed, so a folder is never read twice or in a loop.
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        var folders = new Stack<string>();
        folders.Push(root);
        while (folders.Count > 0 && !cancel.IsCancellationRequested)
        {
            var folder = folders.Pop();
            try
            {
                // A PS3 or Xbox 360 game kept as a folder is one game, and nothing inside it is another.
                if (ConsoleFolders.GameIn(folder) is { } held)
                {
                    if (known.Add(held.path))
                        found.Add(new Game { Title = held.title, System = held.system, Path = held.path, SizeBytes = FolderSize(folder) });
                    continue;
                }
                foreach (var child in Directory.EnumerateDirectories(folder, "*", options))
                {
                    if (strict && SkipsFolder(child)) continue;
                    folders.Push(child);
                }
                progress?.Invoke(folder, found.Count, bytes);
                // FileInfo from the enumeration carries its size, so no extra disk read per file.
                foreach (var info in new DirectoryInfo(folder).EnumerateFiles("*", options))
                {
                    if (cancel.IsCancellationRequested) break;
                    bytes += info.Length;
                    if (++seen % 200 == 0) progress?.Invoke(folder, found.Count, bytes);
                    var file = info.FullName;
                    if (known.Contains(file)) continue;
                    if (strict && info.Length < 1024) continue;
                    if (RomIdentifier.Classify(file, strict) is not GameSystem system) continue;
                    found.Add(new Game { Title = ConsoleFolders.TitleFor(file, system), System = system, Path = file, SizeBytes = info.Length });
                    known.Add(file);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        progress?.Invoke(root, found.Count, bytes);
        return found;
    }

    /// The bytes in a game folder (for the game page), counted up to a moment's work.
    private static long FolderSize(string folder)
    {
        long total = 0;
        var count = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                total += file.Length;
                if (++count > 20000) break;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return total;
    }

    /// Raised on the UI thread with how many duplicate entries were taken out of the library.
    public event Action<int>? DuplicatesRemoved;

    /// What a game is, whatever its file is called or where it is: the CRC-32 and size of the game (inside a zip or
    /// 7z, the archive's own record of it), so a game and a zipped copy of it match. Discs over 512 MB: their size and
    /// a hash of their first and last megabyte.
    public static string? ContentKey(string path)
    {
        try
        {
            if (IsDiscSheet(path)) return DiscKey(path);
            if (Archives.IsArchive(path))
                return Archives.GameChecksum(path) is { } inside ? $"crc:{inside.crc:x8}:{inside.size}" : null;
            var size = new FileInfo(path).Length;
            using var stream = File.OpenRead(path);
            if (size <= 512L << 20) return $"crc:{Crc32.Of(stream):x8}:{size}";
            const int part = 1 << 20;
            var buffer = new byte[part * 2];
            stream.ReadExactly(buffer, 0, part);
            stream.Seek(-part, SeekOrigin.End);
            stream.ReadExactly(buffer, part, part);
            return $"ends:{Convert.ToHexString(SHA256.HashData(buffer)).ToLowerInvariant()}:{size}";
        }
        catch (Exception) { return null; }
    }

    private static bool IsDiscSheet(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".cue" or ".gdi";

    /// A disc of several files (.cue, .gdi), the same on every device (the shared online design): "disc:", the SHA-256
    /// of each track file's own key and a line break, in the sheet's order, then the tracks' total size. File names
    /// don't count.
    private static string? DiscKey(string sheet)
    {
        var folder = Path.GetDirectoryName(sheet) ?? "";
        var tracks = new List<string>();
        var gdi = Path.GetExtension(sheet).Equals(".gdi", StringComparison.OrdinalIgnoreCase);
        foreach (var raw in File.ReadLines(sheet).Skip(gdi ? 1 : 0))
        {
            var line = raw.Trim();
            string? name = null;
            if (gdi)
            {
                // number, start, type, sector size, file (perhaps quoted), offset
                var rest = string.Join(' ', line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(4));
                if (rest.Length == 0) continue;
                name = rest.StartsWith('"') ? rest[1..rest.IndexOf('"', 1)] : rest.Split(' ')[0];
            }
            else if (line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[5..].Trim();
                name = rest.StartsWith('"') ? rest[1..rest.IndexOf('"', 1)] : rest[..rest.LastIndexOf(' ')].Trim();
            }
            if (name != null && !tracks.Contains(name)) tracks.Add(name);
        }
        if (tracks.Count == 0) return null;
        var text = new System.Text.StringBuilder();
        long total = 0;
        foreach (var track in tracks)
        {
            var path = Path.Combine(folder, track);
            if (!File.Exists(path) || ContentKey(path) is not { } key) return null;
            text.Append(key).Append('\n');
            total += new FileInfo(path).Length;
        }
        return $"disc:{Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant()}:{total}";
    }

    /// Fills in each game's SHA-256 (for matching the cloud library) and content key in the background, then takes
    /// out entries that are the same game as another (a renamed copy, a zipped copy, the same file in two folders).
    /// The entry kept is the favourite or most played; the files themselves are left alone.
    public Task HashMissingAsync() => Task.Run(() =>
    {
        var changed = false;
        foreach (var game in Games.ToList())
        {
            if (!File.Exists(game.Path)) continue;
            // A disc sheet's key from before disc keys is made again.
            if ((game.ContentKey == null || IsDiscSheet(game.Path) && !game.ContentKey.StartsWith("disc:", StringComparison.Ordinal))
                && ContentKey(game.Path) is string key)
            {
                game.ContentKey = key;
                changed = true;
            }
            if (game.Sha256 != null || game.SizeBytes > 64L << 20) continue;
            try
            {
                using var stream = File.OpenRead(game.Path);
                game.Sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                changed = true;
            }
            catch (IOException) { }
        }
        // Duplicates are looked for every time: a second dump of the same edition needs no new hashes to match.
        Dispatcher.UIThread.Post(() => { if (changed) NotifyChanged(); RemoveDuplicates(); FoldDiscs(); });
    });

    /// Tags in a file name that don't make a different edition: a re-release or a budget reprint is the same game.
    private static readonly HashSet<string> SameEditionTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "rerelease", "re-release", "!", "greatest hits", "platinum", "player's choice", "players choice", "the best",
    };

    /// The same game in the same edition, whatever the dump format: console, title and the file name's other tags
    /// (region, language, revision, disc number). "Hercules (USA).chd" and "Hercules (USA) (Rerelease).cue" match;
    /// "(Europe)", "(Rev 1)" or "(Disc 2)" don't. Null when the file name has nothing to go on.
    private static string? EditionKey(Game game)
    {
        if (string.IsNullOrWhiteSpace(game.Title)) return null;
        var name = Path.GetFileNameWithoutExtension(game.Path);
        if (name.EndsWith(".nkit", StringComparison.OrdinalIgnoreCase)) name = name[..^5];
        var tags = global::System.Text.RegularExpressions.Regex.Matches(name, @"[\(\[]([^\)\]]*)[\)\]]")
            .Select(m => m.Groups[1].Value.Trim().ToLowerInvariant())
            .Where(t => t.Length > 0 && !SameEditionTags.Contains(t))
            .OrderBy(t => t, StringComparer.Ordinal);
        return game.Title.Trim().ToLowerInvariant() + "|" + string.Join(",", tags);
    }

    /// Fewer entries, the same games: a game's discs in one (DiscSets).
    private void FoldDiscs()
    {
        var gone = DiscSets.Fold(Games.ToList());
        if (gone.Count == 0) return;
        foreach (var game in gone)
        {
            Games.Remove(game);
            foreach (var collection in Collections) collection.GameIds.Remove(game.Id);
        }
        SaveCollections();
        NotifyChanged();
        Save();
        DiscsFolded?.Invoke(gone.Count);
    }

    public event Action<int>? DiscsFolded;

    private void RemoveDuplicates()
    {
        var removed = 0;
        var groups = Games.Where(g => !g.KeepApart && g.ContentKey != null).GroupBy(g => (g.System, key: g.ContentKey!)).Where(g => g.Count() > 1).ToList()
            .Concat(Games.Where(g => !g.KeepApart && EditionKey(g) != null).GroupBy(g => (g.System, key: EditionKey(g)!)).Where(g => g.Count() > 1).ToList());
        foreach (var group in groups)
        {
            if (group.Count(g => Games.Contains(g)) < 2) continue; // already folded by the first kind of match
            var keep = group.Where(g => Games.Contains(g)).OrderByDescending(g => g.IsFavorite).ThenByDescending(g => g.PlaySeconds)
                .ThenByDescending(g => g.LastPlayedAt ?? DateTime.MinValue).ThenBy(g => g.AddedAt).First();
            foreach (var other in group.Where(g => g != keep && Games.Contains(g)))
            {
                keep.OtherCopies ??= new List<string>();
                foreach (var path in other.OtherCopies is { } more ? more.Prepend(other.Path) : new[] { other.Path })
                    if (!keep.OtherCopies.Contains(path, StringComparer.OrdinalIgnoreCase) && !path.Equals(keep.Path, StringComparison.OrdinalIgnoreCase))
                        keep.OtherCopies.Add(path);
                keep.IsFavorite |= other.IsFavorite;
                keep.PlaySeconds = Math.Max(keep.PlaySeconds, other.PlaySeconds);
                if (other.LastPlayedAt > (keep.LastPlayedAt ?? DateTime.MinValue)) keep.LastPlayedAt = other.LastPlayedAt;
                keep.CustomTitle ??= other.CustomTitle;
                if (Games.Remove(other)) removed++;
            }
        }
        if (removed == 0) { Save(); return; }
        NotifyChanged();
        Save();
        DuplicatesRemoved?.Invoke(removed);
    }

    public void ToggleFavorite(Game game)
    {
        // Kid mode's games are picked by whoever has the PIN.
        if (KidFilter != null) return;
        game.IsFavorite = !game.IsFavorite;
        NotifyChanged();
    }

    // MARK: Collections (the iPhone's LibraryStore collections)

    public List<GameCollection> Collections { get; private set; } = new();

    private void LoadCollections()
    {
        try
        {
            Collections = AtomicFile.ReadJson<List<GameCollection>>(AppPaths.CollectionsFile, Options, "collections") ?? new();
        }
        catch (Exception error) { Log.Write("collections: " + error.Message); }
    }

    private void SaveCollections()
    {
        try { AtomicFile.Write(AppPaths.CollectionsFile, JsonSerializer.SerializeToUtf8Bytes(Collections, Options)); }
        catch (Exception error) { Log.Write("collections: " + error.Message); }
        Changed?.Invoke();
    }

    public GameCollection? CreateCollection(string name, Game? with = null)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return null;
        var collection = new GameCollection { Name = trimmed.Length > 60 ? trimmed[..60] : trimmed };
        if (with != null) collection.GameIds.Add(with.Id);
        Collections.Add(collection);
        SaveCollections();
        return collection;
    }

    public void RenameCollection(GameCollection collection, string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return;
        collection.Name = trimmed.Length > 60 ? trimmed[..60] : trimmed;
        SaveCollections();
    }

    public void DeleteCollection(GameCollection collection)
    {
        Collections.Remove(collection);
        SaveCollections();
    }

    public void Toggle(Game game, GameCollection collection)
    {
        if (!collection.GameIds.Remove(game.Id)) collection.GameIds.Add(game.Id);
        SaveCollections();
    }

    public IEnumerable<Game> GamesInCollection(GameCollection collection) => GamesIn((GameSystem?)null).Where(game => collection.GameIds.Contains(game.Id));

    // MARK: Year, genre and players

    /// The player's own values from the game page; null clears a field.
    public void SetFacts(Game game, int? year, string? genre, int? players, string? developer)
    {
        game.ReleaseYear = year;
        game.Genre = string.IsNullOrWhiteSpace(genre) ? null : genre.Trim();
        game.Players = players;
        game.Developer = string.IsNullOrWhiteSpace(developer) ? null : developer.Trim();
        game.FactsChecked = true;
        game.FactsVersion = FactsVersion;
        NotifyChanged();
    }

    private const int FactsVersion = 2;
    private bool _fillingFacts;

    /// Looks up year, genre and players for every game not looked up yet, one at a time, filling only empty fields.
    /// Stops when the database can't be reached; the next call tries again.
    public async Task FillMissingFactsAsync()
    {
        if (_fillingFacts) return;
        _fillingFacts = true;
        var changed = false;
        try
        {
            foreach (var game in Games.Where(g => !g.FactsChecked || g.FactsVersion < FactsVersion).ToList())
            {
                if (!GameFactsDatabase.Covers(game.System)) { game.FactsChecked = true; game.FactsVersion = FactsVersion; changed = true; continue; }
                // Discs are looked up by the ID their emulator reports, so they wait until they've been played once.
                if (game.System is GameSystem.ps1 or GameSystem.ps2 or GameSystem.psp or GameSystem.gamecube or GameSystem.wii && game.MediaId == null) continue;
                var (result, facts) = await GameFactsDatabase.FactsAsync(game);
                if (result == GameFactsDatabase.Lookup.unavailable) break;
                if (facts != null)
                {
                    // Checked before: the other fields are as the player left them.
                    if (!game.FactsChecked)
                    {
                        game.ReleaseYear ??= facts.Year;
                        game.Genre ??= facts.Genre;
                        game.Players ??= facts.Players;
                    }
                    game.Developer ??= facts.Developer;
                }
                game.FactsChecked = true;
                game.FactsVersion = FactsVersion;
                changed = true;
            }
        }
        catch (Exception error) { Log.Write("game facts: " + error.Message); }
        finally
        {
            _fillingFacts = false;
            if (changed) NotifyChanged();
        }
    }

    public IReadOnlyList<string> DevelopersInLibrary => Shown.Select(g => g.Developer).OfType<string>().Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(d => d).ToList();
    /// Decades ("1990s"), then single years, newest first.
    public IReadOnlyList<string> YearsInLibrary
    {
        get
        {
            var years = Shown.Select(g => g.ReleaseYear).OfType<int>().Distinct().OrderByDescending(y => y).ToList();
            return years.Select(y => y / 10 * 10 + "s").Distinct().Concat(years.Select(y => y.ToString())).ToList();
        }
    }

    public IReadOnlyList<string> GenresInLibrary => Shown.Select(g => g.Genre).OfType<string>().Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(g => g).ToList();

    public void Remove(Game game)
    {
        Games.Remove(game);
        if (Collections.Any(c => c.GameIds.Remove(game.Id))) SaveCollections();
        // A 3DS game's decrypted copy goes with it (it can be large).
        if (game.System == GameSystem.n3ds) Emulation.N3dsDecryption.Forget(game);
        NotifyChanged();
    }
}

public static class AtomicFile
{
    public static void Write(string path, byte[] bytes)
    {
        if (AppPaths.Switching) return;
        var staging = path + ".tmp";
        File.WriteAllBytes(staging, bytes);
        File.Move(staging, path, overwrite: true);
    }

    /// Reads one of the player's JSON files without ever losing it: a file that reads is copied to .bak; one that
    /// doesn't is moved aside (.unreadable-date, kept) and the .bak is read instead, so the next save can't write over
    /// the player's favourites, play time or collections with an empty list.
    public static T? ReadJson<T>(string path, JsonSerializerOptions options, string label) where T : class
    {
        if (!File.Exists(path)) return TryBackup<T>(path, options, label);
        try
        {
            var value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), options);
            if (value != null)
            {
                try { File.Copy(path, path + ".bak", overwrite: true); } catch (IOException) { }
                return value;
            }
            throw new JsonException("empty");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException)
        {
            Log.Write($"{label}: {Path.GetFileName(path)} couldn't be read ({error.Message}); kept aside, using the backup");
            try { File.Move(path, $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}"); } catch (IOException) { }
            return TryBackup<T>(path, options, label);
        }
    }

    private static T? TryBackup<T>(string path, JsonSerializerOptions options, string label) where T : class
    {
        try { return File.Exists(path + ".bak") ? JsonSerializer.Deserialize<T>(File.ReadAllText(path + ".bak"), options) : null; }
        catch (Exception error) { Log.Write($"{label}: the backup couldn't be read either ({error.Message})"); return null; }
    }
}

public static class Log
{
    private static readonly object Gate = new();
    private static int _writes;

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var file = Path.Combine(AppPaths.Logs, "kestrel.log");
                // Past 5 MB the log starts again; the one before is kept as kestrel.old.log.
                if (++_writes % 200 == 1 && File.Exists(file) && new FileInfo(file).Length > 5 << 20)
                    File.Move(file, Path.Combine(AppPaths.Logs, "kestrel.old.log"), overwrite: true);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
    }
}
