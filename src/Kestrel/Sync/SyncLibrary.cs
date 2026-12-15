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
    /// BIOS, texture packs and manuals the device has ("bios", "textures", "manuals" -> path -> blob; docs/sync-format.md).
    public Dictionary<string, Dictionary<string, SyncBlob>> Extras { get; init; } = new();

    /// Devices the player forgot (upper-case ID) and their lists' last generation: those lists are gone on purpose, so
    /// nobody waits for them. Written by the device that forgot them; optional.
    public Dictionary<string, ulong> Forgotten { get; init; } = new();

    /// The generations of the small files beside this list (SyncRequest.cs). Null: a version that doesn't know them.
    public OnRequest? OnRequest { get; init; }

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
    internal static readonly DateTime Reference = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public List<DeviceCatalog> Catalogs { get; } = new();
    public Dictionary<string, SyncedGame> Games { get; } = new();
    public List<string> Problems { get; } = new();
    /// What each device has and hasn't uploaded, which can be asked for.
    public List<(Guid Writer, string Device, SideOffers Offers)> Offers { get; } = new();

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

    /// The newest catalog format this version reads. 1: flat names; 2: the readable layout (Devices/, Games/, Saves/).
    public const int CurrentFormat = 2;

    /// Each device's main catalog, in either format: format 1's `device-<UUID>.json` at the top, format 2's
    /// `Devices/<device name> [<UUID>]/catalog.json`. The device's UUID is the one in the name.
    public static IEnumerable<(string path, Guid id)> CatalogFiles(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "device-*.json"))
        {
            var name = Path.GetFileName(file);
            if (Guid.TryParse(name["device-".Length..^".json".Length], out var id) && name == $"device-{id.ToString().ToUpperInvariant()}.json")
                yield return (file, id);
        }
        var devices = Path.Combine(root, "Devices");
        if (!Directory.Exists(devices)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(devices))
        {
            var name = Path.GetFileName(folder);
            var open = name.LastIndexOf(" [", StringComparison.Ordinal);
            if (open < 0 || !name.EndsWith(']')) continue;
            var text = name[(open + 2)..^1];
            if (!Guid.TryParse(text, out var id) || text != id.ToString().ToUpperInvariant()) continue;
            var file = Path.Combine(folder, "catalog.json");
            if (File.Exists(file)) yield return (file, id);
        }
    }

    /// The catalogs beside a device's main one (the iPhone's SyncLayout.CatalogKind): its Wii Mii data ("miis") and its
    /// Nintendo 3DS extra data ("extdata"), in format 2's device folder (miis.json, 3ds-extdata.json) or under format 1's
    /// flat names (wii-miis-<UUID>.json, 3ds-extdata-<UUID>.json).
    public static IEnumerable<(string path, Guid id, string kind)> SideCatalogFiles(string root)
    {
        foreach (var (prefix, kind) in new[] { ("wii-miis-", "miis"), ("3ds-extdata-", "extdata") })
            foreach (var file in Directory.EnumerateFiles(root, prefix + "*.json"))
            {
                var name = Path.GetFileName(file);
                if (Guid.TryParse(name[prefix.Length..^".json".Length], out var id) && name == prefix + id.ToString().ToUpperInvariant() + ".json")
                    yield return (file, id, kind);
            }
        var devices = Path.Combine(root, "Devices");
        if (!Directory.Exists(devices)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(devices))
        {
            var name = Path.GetFileName(folder);
            var open = name.LastIndexOf(" [", StringComparison.Ordinal);
            if (open < 0 || !name.EndsWith(']')) continue;
            var text = name[(open + 2)..^1];
            if (!Guid.TryParse(text, out var id) || text != id.ToString().ToUpperInvariant()) continue;
            foreach (var (file, kind) in new[] { ("miis.json", "miis"), ("3ds-extdata.json", "extdata") })
                if (File.Exists(Path.Combine(folder, file))) yield return (Path.Combine(folder, file), id, kind);
        }
    }

    /// "Sam's iPhone" from "Devices/Sam's iPhone [<UUID>]".
    public static string DeviceFolderName(string folder)
    {
        var name = folder[(folder.LastIndexOf('/') + 1)..];
        var open = name.LastIndexOf(" [", StringComparison.Ordinal);
        return open > 0 ? name[..open] : name;
    }

    public static SyncLibrary Read(string picked)
    {
        var root = Root(picked);
        var library = new SyncLibrary();
        if (!Directory.Exists(root)) return library;
        // A device that moved to format 2 (or was renamed) can briefly leave an older copy: the newest generation wins.
        var newest = new Dictionary<Guid, DeviceCatalog>();
        foreach (var (file, id) in CatalogFiles(root))
        {
            var name = Path.GetRelativePath(root, file).Replace('\\', '/');
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllBytes(file));
                if (CloudFiles.InICloudDrive(file)) CloudFiles.Free(file); // only names stay on C:
                var catalog = ParseCatalog(document.RootElement);
                if (catalog.Format is < 1 or > CurrentFormat) { library.Problems.Add($"{name} needs a newer Kestrel Lab."); continue; }
                if (catalog.Writer != id) { library.Problems.Add($"{name} belongs to another device."); continue; }
                if (!newest.TryGetValue(id, out var seen) || catalog.Generation > seen.Catalog.Generation) newest[id] = new DeviceCatalog(name, catalog);
            }
            catch (Exception error)
            {
                library.Problems.Add($"{name} couldn't be read ({error.Message}).");
            }
        }
        foreach (var device in newest.Values.OrderBy(d => d.Catalog.Writer.ToString().ToUpperInvariant(), StringComparer.Ordinal))
        {
            library.Catalogs.Add(device);
            foreach (var (key, game) in device.Catalog.Games) library.Games.TryAdd(key, game);
            if (!device.FileName.StartsWith("Devices/", StringComparison.Ordinal)) continue;
            var folder = device.FileName[..device.FileName.LastIndexOf('/')];
            if (SyncSides.Read(Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar)), device.Catalog.Writer).Offers is { } offers)
                library.Offers.Add((device.Catalog.Writer, DeviceFolderName(folder), offers));
        }
        return library;
    }

    /// The SHA-256 a blob's file name carries: format 2 `… [<hash>].ext` (anywhere under Games/ or Saves/), format 1
    /// `rom-<hash>`, `save-<UUID>-<hash>`, `wii-miis-save-<UUID>-<hash>`, `3ds-extdata-save-<UUID>-<hash>`. Without a
    /// `.part-<n>` suffix.
    public static string? HashInName(string name)
    {
        static bool IsHash(string text) => text.Length == 64 && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        if (name.StartsWith("rom-", StringComparison.Ordinal)) return IsHash(name[4..]) ? name[4..] : null;
        foreach (var prefix in new[] { "save-", "wii-miis-save-", "3ds-extdata-save-" })
            if (name.StartsWith(prefix, StringComparison.Ordinal) && name.Length == prefix.Length + 36 + 1 + 64
                && Guid.TryParse(name.AsSpan(prefix.Length, 36), out _))
                return IsHash(name[^64..]) ? name[^64..] : null;
        var open = name.LastIndexOf(" [", StringComparison.Ordinal);
        if (open < 0) return null;
        var close = name.IndexOf(']', open);
        if (close < 0) return null;
        var hash = name[(open + 2)..close];
        return IsHash(hash) ? hash : null;
    }

    /// Where a blob's bytes are in the sync folder (the file, or its first `.part-0`), found by hash wherever they are.
    public static string? Locate(string root, SyncBlob blob)
    {
        IEnumerable<string> Files(string folder, SearchOption depth) =>
            Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*" + blob.Hash + "*", depth) : Enumerable.Empty<string>();
        foreach (var file in Files(Path.Combine(root, "Games"), SearchOption.AllDirectories)
                     .Concat(Files(Path.Combine(root, "Saves"), SearchOption.AllDirectories))
                     .Concat(Files(root, SearchOption.TopDirectoryOnly)))
        {
            var name = Path.GetFileName(file);
            var part = name.LastIndexOf(".part-", StringComparison.Ordinal);
            if (part >= 0 && name[(part + 6)..] != "0") continue;
            if (HashInName(part >= 0 ? name[..part] : name) == blob.Hash) return file;
        }
        return null;
    }

    /// Which pieces of each blob are in the folder, by hash (a file of one piece counts as piece 0). Names only: nothing
    /// is downloaded from iCloud Drive or OneDrive to find out.
    public static Dictionary<string, HashSet<int>> Pieces(string picked)
    {
        var result = new Dictionary<string, HashSet<int>>();
        var root = Root(picked);
        if (!Directory.Exists(root)) return result;
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories);
        foreach (var file in SyncServed.Hosts(root) ? files.Concat(SyncServed.Names()) : files)
        {
            var name = Path.GetFileName(file);
            var at = name.LastIndexOf(".part-", StringComparison.Ordinal);
            var piece = 0;
            if (at >= 0 && int.TryParse(name.AsSpan(at + 6), out var n)) { piece = n; name = name[..at]; }
            if (HashInName(name) is not string hash) continue;
            if (!result.TryGetValue(hash, out var set)) result[hash] = set = new HashSet<int>();
            set.Add(piece);
        }
        return result;
    }

    /// How many of a game's pieces have arrived, of how many (32 MB each).
    public static (int have, int need) Arrived(SyncedGame game, Dictionary<string, HashSet<int>> pieces)
    {
        int have = 0, need = 0;
        foreach (var blob in game.Files.Values)
        {
            var count = blob.Size == 0 ? 1 : (int)((blob.Size - 1) / SyncEngine.PartSize + 1);
            need += count;
            if (pieces.TryGetValue(blob.Hash, out var set)) have += count == 1 ? (set.Count > 0 ? 1 : 0) : set.Count(i => i < count);
        }
        return (have, need);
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

    internal static SyncCatalog ParseCatalog(JsonElement json)
    {
        var games = ParseGames(json);
        var saves = ParseSaves(json);
        // Early catalogs kept the Wii's Mii data beside the saves.
        if (json.TryGetProperty("wiiMiis", out var miis) && miis.ValueKind == JsonValueKind.Object)
        {
            if (!saves.TryGetValue(SyncCatalog.ConsoleKey, out var console)) saves[SyncCatalog.ConsoleKey] = console = new();
            console["wii-miis/RFL_DB.dat"] = ParseRevision(miis);
        }
        var extras = ParseExtras(json);
        OnRequest? request = null;
        if (json.TryGetProperty("onRequest", out var numbers) && numbers.ValueKind == JsonValueKind.Object)
        {
            ulong? Number(string name) => numbers.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetUInt64(out var value) ? value : null;
            request = new OnRequest(Number("wants"), Number("offers"), Number("saves"));
        }
        var forgotten = new Dictionary<string, ulong>();
        if (json.TryGetProperty("forgotten", out var gone) && gone.ValueKind == JsonValueKind.Object)
            foreach (var device in gone.EnumerateObject())
                if (device.Value.ValueKind == JsonValueKind.Number && device.Value.TryGetUInt64(out var last)) forgotten[device.Name] = last;
        return new SyncCatalog(json.GetProperty("format").GetInt32(), json.GetProperty("generation").GetUInt64(),
            json.GetProperty("writer").GetGuid(), games, saves) { Extras = extras, Forgotten = forgotten, OnRequest = request };
    }

    internal static Dictionary<string, SyncedGame> ParseGames(JsonElement json)
    {
        var games = new Dictionary<string, SyncedGame>();
        foreach (var property in json.GetProperty("games").EnumerateObject()) games[property.Name] = ParseGame(property.Value);
        return games;
    }

    internal static Dictionary<string, Dictionary<string, SaveRevision>> ParseSaves(JsonElement json)
    {
        var saves = new Dictionary<string, Dictionary<string, SaveRevision>>();
        foreach (var game in json.GetProperty("saves").EnumerateObject())
        {
            var slots = new Dictionary<string, SaveRevision>();
            foreach (var slot in game.Value.EnumerateObject()) slots[slot.Name] = ParseRevision(slot.Value);
            saves[game.Name] = slots;
        }
        return saves;
    }

    internal static Dictionary<string, Dictionary<string, SyncBlob>> ParseExtras(JsonElement json)
    {
        var extras = new Dictionary<string, Dictionary<string, SyncBlob>>();
        if (json.TryGetProperty("extras", out var kinds) && kinds.ValueKind == JsonValueKind.Object)
            foreach (var kind in kinds.EnumerateObject())
                if (kind.Value.ValueKind == JsonValueKind.Object) extras[kind.Name] = ParseFiles(kind.Value);
        return extras;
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

    internal static SaveRevision ParseRevision(JsonElement json) => new(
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

    /// A date as the files keep it, to the microsecond: at a double's full precision it didn't read back the same, and a
    /// catalog nothing had changed in was written again.
    internal static double Seconds(DateTime date) => Math.Round((date.ToUniversalTime() - Reference).Ticks / 10.0) / 1e6;

    private static DateTime ParseDate(JsonElement json) => json.ValueKind == JsonValueKind.Number
        ? Reference.AddTicks((long)Math.Round(json.GetDouble() * 1e6) * 10)
        : DateTime.Parse(json.GetString() ?? "", null, System.Globalization.DateTimeStyles.RoundtripKind);
}
