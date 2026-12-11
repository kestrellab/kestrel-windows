using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kestrel.Sync;

// The iPhone app's cloud library format (Texel/Sync/SyncCatalog.swift, SyncEngine.swift, SyncStorage.swift),
// documented in docs/sync-format.md. This version reads it; it never writes to the sync folder.

public sealed record SyncBlob(string Hash, long Size)
{
    public bool Valid => Size >= 0 && Hash.Length == 64 && Hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

public sealed record SyncedGame(string Title, string System, string Launch, Dictionary<string, SyncBlob> Files, Guid? CopyId)
{
    /// The game's identity in the cloud library: the same ROM has the same key on every device.
    public string Key
    {
        get
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            void Append(string value)
            {
                hash.AppendData(Encoding.UTF8.GetBytes(value));
                hash.AppendData(new byte[] { 0 });
            }
            Append(System);
            if (CopyId is Guid copy) { Append("copy"); Append(copy.ToString().ToUpperInvariant()); }
            foreach (var path in Files.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (Files.Count > 1) { Append(path); Append(path == Launch ? "launch" : "file"); }
                Append(Files[path].Hash);
            }
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }
    }
}

public sealed record SaveRevision(Guid Id, Guid Writer, string DeviceName, Dictionary<Guid, ulong> Clock, DateTime Date, Dictionary<string, SyncBlob> Files);

public sealed record SyncCatalog(int Format, ulong Generation, Guid Writer, Dictionary<string, SyncedGame> Games,
    Dictionary<string, Dictionary<string, SaveRevision>> Saves)
{
    public const string ConsoleKey = "console-saves";
}

public sealed record DeviceCatalog(string FileName, SyncCatalog Catalog)
{
    public string? DeviceName => Catalog.Saves.Values.SelectMany(s => s.Values).OrderByDescending(r => r.Date).FirstOrDefault()?.DeviceName;
}

/// Everything in a sync folder: each device's catalog, merged into one view of games and save slots.
public sealed class SyncLibrary
{
    public const string FolderName = "Kestrel Lab Sync";
    /// Swift's JSONEncoder writes dates as seconds since 1 January 2001.
    private static readonly DateTime Reference = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public List<DeviceCatalog> Catalogs { get; } = new();
    public Dictionary<string, SyncedGame> Games { get; } = new();
    public List<string> Problems { get; } = new();

    /// Where iCloud for Windows usually keeps iCloud Drive. The iPhone app's automatic sync uses its iCloud container,
    /// shown in iCloud Drive as "Kestrel", with the library in "Kestrel Lab Sync" inside it. Unverified on Windows:
    /// containers can also appear under their identifier (iCloud~com~...), so both are looked for.
    public static IEnumerable<string> ICloudDriveFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var name in new[] { "iCloudDrive", "iCloud Drive" })
        {
            var path = Path.Combine(home, name);
            if (Directory.Exists(path)) yield return path;
        }
    }

    /// The iPhone app's iCloud sync folder on this PC, if iCloud for Windows has it: the first candidate that
    /// already holds a "Kestrel Lab Sync" folder, else the "Kestrel" folder if it exists.
    public static string? FindICloudLibrary()
    {
        var candidates = new List<string>();
        foreach (var drive in ICloudDriveFolders())
        {
            candidates.Add(Path.Combine(drive, "Kestrel"));
            try
            {
                candidates.AddRange(Directory.EnumerateDirectories(drive, "iCloud~*")
                    .Where(d => Path.GetFileName(d).Contains("kestrel", StringComparison.OrdinalIgnoreCase)));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        var direct = candidates.FirstOrDefault(c => Directory.Exists(Path.Combine(c, FolderName)));
        if (direct != null) return direct;
        // On iPhone the player picks any folder in iCloud Drive and the app makes "Kestrel Lab Sync" inside it: look a
        // few folders down for it (names only; iCloud doesn't download anything for this).
        foreach (var drive in ICloudDriveFolders())
        {
            try
            {
                var found = Directory.EnumerateDirectories(drive, FolderName, new EnumerationOptions
                {
                    RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive,
                }).FirstOrDefault();
                if (found != null) return found;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return candidates.FirstOrDefault(Directory.Exists);
    }

    /// Why iCloud Drive's sync folder wasn't found, for the player.
    public static string ICloudProblem()
    {
        var drive = ICloudDriveFolders().FirstOrDefault();
        if (drive == null)
            return "iCloud Drive isn't on this PC. Install iCloud for Windows (Microsoft Store), sign in and turn on iCloud Drive, then try again.";
        bool empty;
        try { empty = !Directory.EnumerateFileSystemEntries(drive).Any(); }
        catch (Exception) { empty = true; }
        return empty
            ? $"iCloud Drive ({drive}) is still empty here. iCloud for Windows may still be setting it up; open it in File Explorer, wait for its folders to appear, then try again."
            : $"No Kestrel Lab Sync folder in iCloud Drive ({drive}) yet. On your iPhone, turn on Cloud Sync and choose a folder in iCloud Drive; once it has synced here, try again, or choose the folder below.";
    }

    /// The sync root: the folder itself when the player picked "Kestrel Lab Sync", otherwise that folder inside it.
    public static string Root(string picked) =>
        Path.GetFileName(picked.TrimEnd('\\', '/')) == FolderName ? picked : Path.Combine(picked, FolderName);

    public static SyncLibrary Read(string picked)
    {
        var root = Root(picked);
        var library = new SyncLibrary();
        if (!Directory.Exists(root)) return library;
        foreach (var file in Directory.EnumerateFiles(root, "device-*.json"))
        {
            var name = Path.GetFileName(file);
            if (!Guid.TryParse(name["device-".Length..^".json".Length], out _)) continue;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllBytes(file));
                var catalog = ParseCatalog(document.RootElement);
                if (catalog.Format != 1) { library.Problems.Add($"{name} needs a newer Kestrel Lab."); continue; }
                library.Catalogs.Add(new DeviceCatalog(name, catalog));
                foreach (var (key, game) in catalog.Games) library.Games.TryAdd(key, game);
            }
            catch (Exception error)
            {
                library.Problems.Add($"{name} couldn't be read ({error.Message}).");
            }
        }
        return library;
    }

    /// Save slots any device has for a game, by slot name ("battery", "manual-3", ...): the newest revision of each.
    public Dictionary<string, SaveRevision> SavesFor(string gameKey)
    {
        var result = new Dictionary<string, SaveRevision>();
        foreach (var device in Catalogs)
        {
            if (!device.Catalog.Saves.TryGetValue(gameKey, out var slots)) continue;
            foreach (var (slot, revision) in slots)
            {
                if (revision.Files.Count == 0) continue; // a deleted slot
                if (!result.TryGetValue(slot, out var existing) || revision.Date > existing.Date) result[slot] = revision;
            }
        }
        return result;
    }

    /// A one-file game's key from its system and SHA-256 (SyncedGame.key with one file and no copy ID).
    public static string SingleFileKey(string system, string sha256) =>
        new SyncedGame("", system, "game", new Dictionary<string, SyncBlob> { ["game"] = new(sha256, 0) }, null).Key;

    // MARK: Parsing

    private static SyncCatalog ParseCatalog(JsonElement json)
    {
        var games = new Dictionary<string, SyncedGame>();
        foreach (var property in json.GetProperty("games").EnumerateObject()) games[property.Name] = ParseGame(property.Value);
        var saves = new Dictionary<string, Dictionary<string, SaveRevision>>();
        foreach (var game in json.GetProperty("saves").EnumerateObject())
        {
            var slots = new Dictionary<string, SaveRevision>();
            foreach (var slot in game.Value.EnumerateObject()) slots[slot.Name] = ParseRevision(slot.Value);
            saves[game.Name] = slots;
        }
        // Early catalogs kept the Wii's Mii data beside the saves.
        if (json.TryGetProperty("wiiMiis", out var miis) && miis.ValueKind == JsonValueKind.Object)
        {
            if (!saves.TryGetValue(SyncCatalog.ConsoleKey, out var console)) saves[SyncCatalog.ConsoleKey] = console = new();
            console["wii-miis/RFL_DB.dat"] = ParseRevision(miis);
        }
        return new SyncCatalog(json.GetProperty("format").GetInt32(), json.GetProperty("generation").GetUInt64(),
            json.GetProperty("writer").GetGuid(), games, saves);
    }

    private static SyncedGame ParseGame(JsonElement json) => new(
        json.GetProperty("title").GetString() ?? "",
        json.GetProperty("system").GetString() ?? "",
        json.GetProperty("launch").GetString() ?? "",
        ParseFiles(json.GetProperty("files")),
        json.TryGetProperty("copyID", out var copy) && copy.ValueKind == JsonValueKind.String ? copy.GetGuid() : null);

    private static Dictionary<string, SyncBlob> ParseFiles(JsonElement json)
    {
        var files = new Dictionary<string, SyncBlob>();
        foreach (var file in json.EnumerateObject())
            files[file.Name] = new SyncBlob(file.Value.GetProperty("hash").GetString() ?? "", file.Value.GetProperty("size").GetInt64());
        return files;
    }

    private static SaveRevision ParseRevision(JsonElement json) => new(
        json.GetProperty("id").GetGuid(),
        json.GetProperty("writer").GetGuid(),
        json.GetProperty("deviceName").GetString() ?? "",
        ParseClock(json.GetProperty("clock")),
        ParseDate(json.GetProperty("date")),
        ParseFiles(json.GetProperty("files")));

    /// Swift encodes a dictionary keyed by UUID as an array of alternating keys and values.
    private static Dictionary<Guid, ulong> ParseClock(JsonElement json)
    {
        var clock = new Dictionary<Guid, ulong>();
        if (json.ValueKind == JsonValueKind.Array)
        {
            var items = json.EnumerateArray().ToList();
            for (var i = 0; i + 1 < items.Count; i += 2) clock[items[i].GetGuid()] = items[i + 1].GetUInt64();
        }
        else if (json.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in json.EnumerateObject()) clock[Guid.Parse(entry.Name)] = entry.Value.GetUInt64();
        }
        return clock;
    }

    private static DateTime ParseDate(JsonElement json) => json.ValueKind == JsonValueKind.Number
        ? Reference.AddSeconds(json.GetDouble())
        : DateTime.Parse(json.GetString() ?? "", null, System.Globalization.DateTimeStyles.RoundtripKind);
}
