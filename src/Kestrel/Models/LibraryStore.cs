using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// Where Kestrel Lab keeps its own files: %APPDATA%\Kestrel Lab (the iOS app's Application Support).
public static class AppPaths
{
    public static string Root { get; } = Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kestrel Lab"));
    public static string LibraryFile => Path.Combine(Root, "library.json");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    /// Battery saves: Saves\<game id>.sav, as on iOS.
    public static string Saves => Ensure(Path.Combine(Root, "Saves"));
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
    public LayoutMode Layout { get; set; } = LayoutMode.automatic;
    public bool HideGameNames { get; set; }
    public double SoundLevel { get; set; } = 0.4;
    public double GameLevel { get; set; } = 1;
    public bool KeepAwake { get; set; } = true;
    public List<string> LibraryFolders { get; set; } = new();
    /// A folder the player chose (OneDrive, Dropbox, Google Drive...). Null means iCloud Drive, found automatically.
    public string? SyncFolder { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? EffectiveSyncFolder => SyncFolder ?? Sync.SyncLibrary.FindICloudLibrary();

    public static string LayoutLabel(LayoutMode mode) => mode switch
    {
        LayoutMode.grid => "Grid",
        LayoutMode.touch => "Touch",
        _ => "Automatic",
    };

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile), Options) ?? new AppSettings();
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
            if (File.Exists(AppPaths.LibraryFile))
                store.Games = JsonSerializer.Deserialize<List<Game>>(File.ReadAllText(AppPaths.LibraryFile), Options) ?? new();
        }
        catch (Exception error) { Log.Write("library: " + error.Message); }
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

    /// Systems with at least one game, in tab order.
    public IReadOnlyList<GameSystem> SystemsInLibrary =>
        GameSystems.TabOrder.Where(system => Games.Any(game => game.System == system)).ToList();

    public IEnumerable<Game> GamesIn(GameSystem? system) =>
        Games.Where(game => system == null || game.System == system)
            .OrderBy(game => game.DisplayTitle, StringComparer.CurrentCultureIgnoreCase);

    public IReadOnlyList<Game> RecentGames =>
        Games.Where(game => game.LastPlayedAt != null).OrderByDescending(game => game.LastPlayedAt).ToList();

    /// Jump back in: recently played first; with nothing played yet, the newest additions (Quick play).
    public IReadOnlyList<Game> QuickPlayGames(GameSystem? system)
    {
        var pool = Games.Where(game => system == null || game.System == system).ToList();
        var recent = pool.Where(game => game.LastPlayedAt != null).OrderByDescending(game => game.LastPlayedAt).Take(10).ToList();
        return recent.Count > 0 ? recent : pool.OrderByDescending(game => game.AddedAt).Take(10).ToList();
    }

    /// Adds every game file under a folder (and its subfolders). Files already in the library are kept as they are.
    public int Scan(string folder)
    {
        var found = Walk(folder, strict: false, Games.Select(game => game.Path), null, CancellationToken.None);
        Games.AddRange(found);
        return found.Count;
    }

    /// Looks through a whole drive once: everywhere but Windows, installed programs, app data, the recycle bin and
    /// other folders games don't live in. Extensions other programs also use are skipped (RomIdentifier.Ambiguous).
    /// Runs off the UI thread and returns the new games without touching the library; the caller adds them.
    /// `progress` gets the folder being read and the games found so far, every few hundred files.
    public static List<Game> ScanDrive(string root, IEnumerable<string> known, Action<string, int>? progress, CancellationToken cancel) =>
        Walk(root, strict: true, known, progress, cancel);

    /// Adds files the player picked one by one. Returns how many were added and the names Kestrel Lab couldn't place.
    public (int added, List<string> unknown) AddFiles(IEnumerable<string> files)
    {
        var known = new HashSet<string>(Games.Select(game => game.Path), StringComparer.OrdinalIgnoreCase);
        var added = 0;
        var unknown = new List<string>();
        foreach (var file in files)
        {
            if (known.Contains(file) || !File.Exists(file)) continue;
            if (RomIdentifier.Classify(file) is not GameSystem system)
            {
                unknown.Add(Path.GetFileName(file));
                continue;
            }
            Games.Add(new Game { Title = Game.CleanTitle(file), System = system, Path = file, SizeBytes = new FileInfo(file).Length });
            known.Add(file);
            added++;
        }
        return (added, unknown);
    }

    /// Folder names a drive scan never enters, wherever they are.
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "AppData", "$Recycle.Bin", "System Volume Information",
        "$WINDOWS.~BT", "$Windows.~WS", "$WinREAgent", "Recovery", "MSOCache", "PerfLogs", "WindowsApps", "WpSystem", "Config.Msi",
        "node_modules", ".git", ".svn", "__pycache__", "Microsoft", "Temp", "steamapps", "XboxGames", "Epic Games",
    };

    private static List<Game> Walk(string root, bool strict, IEnumerable<string> knownPaths, Action<string, int>? progress, CancellationToken cancel)
    {
        var found = new List<Game>();
        if (!Directory.Exists(root)) return found;
        var known = new HashSet<string>(knownPaths, StringComparer.OrdinalIgnoreCase);
        var seen = 0;
        // Links and junctions are not followed, so a folder is never read twice or in a loop.
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        var folders = new Stack<string>();
        folders.Push(root);
        while (folders.Count > 0 && !cancel.IsCancellationRequested)
        {
            var folder = folders.Pop();
            try
            {
                foreach (var child in Directory.EnumerateDirectories(folder, "*", options))
                {
                    if (strict && (SkippedFolders.Contains(Path.GetFileName(child)) || child.StartsWith(AppPaths.Root, StringComparison.OrdinalIgnoreCase))) continue;
                    folders.Push(child);
                }
                foreach (var file in Directory.EnumerateFiles(folder, "*", options))
                {
                    if (++seen % 500 == 0) progress?.Invoke(folder, found.Count);
                    if (known.Contains(file)) continue;
                    if (RomIdentifier.Classify(file, strict) is not GameSystem system) continue;
                    var info = new FileInfo(file);
                    if (strict && info.Length < 1024) continue;
                    found.Add(new Game { Title = Game.CleanTitle(file), System = system, Path = file, SizeBytes = info.Length });
                    known.Add(file);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        progress?.Invoke(root, found.Count);
        return found;
    }

    /// Fills in each game's SHA-256 (for matching the cloud library) in the background.
    public Task HashMissingAsync() => Task.Run(() =>
    {
        var changed = false;
        foreach (var game in Games.ToList())
        {
            if (game.Sha256 != null || !File.Exists(game.Path) || game.SizeBytes > 64L << 20) continue;
            try
            {
                using var stream = File.OpenRead(game.Path);
                game.Sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                changed = true;
            }
            catch (IOException) { }
        }
        if (changed) Dispatcher.UIThread.Post(NotifyChanged);
    });

    public void ToggleFavorite(Game game)
    {
        game.IsFavorite = !game.IsFavorite;
        NotifyChanged();
    }

    public void Remove(Game game)
    {
        Games.Remove(game);
        NotifyChanged();
    }
}

public static class AtomicFile
{
    public static void Write(string path, byte[] bytes)
    {
        var staging = path + ".tmp";
        File.WriteAllBytes(staging, bytes);
        File.Move(staging, path, overwrite: true);
    }
}

public static class Log
{
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate) File.AppendAllText(Path.Combine(AppPaths.Logs, "kestrel.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch (IOException) { }
    }
}
