using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kestrel.Models;

/// Settings › Save backup: every save in one ZIP file, and restoring from one (a port of the iOS SaveBackup).
///
/// What goes in: each game's battery save (Saves\<ID>.sav), the console-wide save places (PlayStation memory cards,
/// GameCube memory cards, Wii game saves and Miis, Switch saves, PS3 save data), and save states if asked for.
/// Never games, firmware, BIOS or keys: the Wii's system titles and the Switch's system saves are left out.
///
/// Layout, the same as the iPhone's:
///   manifest.json  which games the per-game files belong to (their library id, title and console)
///   files\...      each file at its path inside the data folder
///
/// Per-game files are named by the game's library id, which differs on another device or after a game is added
/// again. Restoring matches each game of the backup to a game in this library by id, or else by title and console,
/// and renames its files to match. Files of games that aren't in this library are left out.
public static class SaveBackup
{
    /// Backups are kept in the data folder's Save Backups folder.
    public static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Save Backups"));

    /// Console-wide save places, relative to the data folder ('/' separated). A folder is copied whole.
    private static readonly string[] ConsolePlaces =
    {
        "Saves/User/GC",
        "Saves/User/Wii/title/00010000", "Saves/User/Wii/title/00010001", "Saves/User/Wii/title/00010004",
        "Saves/User/Wii/title/00010005", "Saves/User/Wii/shared2",
        "Emulators/Ryujinx/bis/user/save",
        "Emulators/RPCS3/dev_hdd0/home/00000001/savedata",
    };

    public sealed class Manifest
    {
        public sealed class Entry
        {
            [JsonPropertyName("id")] public Guid Id { get; set; }
            [JsonPropertyName("title")] public string Title { get; set; } = "";
            [JsonPropertyName("system")] public string System { get; set; } = "";
        }
        [JsonPropertyName("version")] public int Version { get; set; } = 1;
        [JsonPropertyName("created")] public DateTime Created { get; set; }
        [JsonPropertyName("includesStates")] public bool IncludesStates { get; set; }
        [JsonPropertyName("games")] public List<Entry> Games { get; set; } = new();
        /// "Windows" for a backup made on a PC (the iPhone ignores it): its console-wide places are the PC's.
        [JsonPropertyName("madeOn")] public string? MadeOn { get; set; }
    }

    public sealed record RestoreResult(int Files, int Games, List<string> SkippedGames);

    public sealed class Problem(string message) : Exception(message);

    /// Writes a backup of every save and returns its path. `name` defaults to "Saves <date>.zip". Runs off the UI thread.
    public static string Create(IReadOnlyList<Game> games, bool includeStates, string? name = null)
    {
        var root = AppPaths.Root;
        var entries = new List<(string relative, string source)>();
        void Add(string relative)
        {
            var source = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(source)) entries.Add((relative, source));
            else if (Directory.Exists(source))
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                    entries.Add((relative + "/" + Path.GetRelativePath(source, file).Replace(Path.DirectorySeparatorChar, '/'), file));
        }
        foreach (var place in ConsolePlaces) Add(place);
        foreach (var card in Directory.EnumerateFiles(AppPaths.Saves, "*.mcd")) Add("Saves/" + Path.GetFileName(card));
        foreach (var game in games)
        {
            var id = game.Id.ToString().ToUpperInvariant();
            Add("Saves/" + id + ".sav");
            // A PS2 game's own memory card (Emulation.Ps2Cards).
            if (game.System == GameSystem.ps2) Add("Saves/" + Emulation.Ps2Cards.Core + "/" + id);
            if (includeStates) Add("States/" + id);
        }
        if (entries.Count == 0) throw new Problem("There are no saves on this PC yet.");

        var manifest = new Manifest
        {
            Created = DateTime.UtcNow, IncludesStates = includeStates, MadeOn = "Windows",
            Games = games.Select(g => new Manifest.Entry { Id = g.Id, Title = g.Title, System = g.System.ToString() }).ToList(),
        };
        var destination = Path.Combine(Folder, name ?? "Saves " + Stamp() + ".zip");
        var partial = destination + ".part";
        using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
        {
            var info = zip.CreateEntry("manifest.json");
            using (var stream = info.Open())
                JsonSerializer.Serialize(stream, manifest, new JsonSerializerOptions { WriteIndented = true });
            foreach (var (relative, source) in entries)
                zip.CreateEntryFromFile(source, "files/" + relative, CompressionLevel.Optimal);
        }
        File.Move(partial, destination, overwrite: true);
        return destination;
    }

    /// Puts the saves of a backup in place, replacing the same files on this PC. Backs up the current saves first (in
    /// the same folder, named "Before restore …"). Close any game first: a running game writes its save on closing.
    public static RestoreResult Restore(string archive, IReadOnlyList<Game> games)
    {
        using var zip = ZipFile.OpenRead(archive);
        var manifestEntry = zip.GetEntry("manifest.json") ?? throw new Problem("That file isn't a Kestrel Lab save backup.");
        Manifest manifest;
        try
        {
            using var stream = manifestEntry.Open();
            manifest = JsonSerializer.Deserialize<Manifest>(stream) ?? throw new Problem("That file isn't a Kestrel Lab save backup.");
        }
        catch (JsonException) { throw new Problem("That file isn't a Kestrel Lab save backup."); }
        if (manifest.Version > 1) throw new Problem("This backup was made by a newer version of Kestrel Lab.");

        // Each game of the backup to a game here: the same id, else the same title and console.
        var byId = games.ToDictionary(g => g.Id);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        foreach (var entry in manifest.Games)
        {
            var match = byId.TryGetValue(entry.Id, out var same) ? same
                : games.FirstOrDefault(g => string.Equals(g.Title, entry.Title, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(g.System.ToString(), entry.System, StringComparison.OrdinalIgnoreCase));
            if (match != null) map[entry.Id.ToString().ToUpperInvariant()] = match.Id.ToString().ToUpperInvariant();
            else skipped.Add(entry.Title);
        }
        var fromPc = manifest.MadeOn == "Windows";

        var plan = new List<(ZipArchiveEntry entry, string relative)>();
        var restoredGames = new HashSet<string>();
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith("files/", StringComparison.Ordinal) || entry.FullName.EndsWith('/')) continue;
            var relative = entry.FullName["files/".Length..];
            var parts = relative.Split('/');
            if (parts.Any(p => p is "" or "." or "..")) continue;
            // A game's own file: Saves/<ID>.sav, or States/<ID>/... from a PC backup (the iPhone's states are its
            // own format), renamed to the matching game here.
            if (parts.Length >= 2 && (parts[0] is "Saves" && parts.Length == 2 && parts[1].EndsWith(".sav", StringComparison.OrdinalIgnoreCase)
                                      || parts[0] is "States" && fromPc))
            {
                var id = parts[0] == "Saves" ? parts[1][..^4] : parts[1];
                if (Guid.TryParse(id, out _))
                {
                    if (!map.TryGetValue(id.ToUpperInvariant(), out var local)) continue;
                    parts[1] = parts[0] == "Saves" ? local + ".sav" : local;
                    restoredGames.Add(local);
                    plan.Add((entry, string.Join('/', parts)));
                    continue;
                }
            }
            // A PS2 game's own memory card from a PC backup: Saves/pcsx2_libretro/<ID>/<card>.
            if (fromPc && parts.Length == 4 && parts[0] == "Saves" && parts[1] == Emulation.Ps2Cards.Core && Guid.TryParse(parts[2], out _))
            {
                if (!map.TryGetValue(parts[2].ToUpperInvariant(), out var local)) continue;
                parts[2] = local;
                restoredGames.Add(local);
                plan.Add((entry, string.Join('/', parts)));
                continue;
            }
            // Console-wide places: only from a PC backup (the iPhone keeps them elsewhere), and only the known ones.
            if (!fromPc) continue;
            if (ConsolePlaces.Any(place => relative.StartsWith(place + "/", StringComparison.Ordinal))
                || parts.Length == 2 && parts[0] == "Saves" && parts[1].EndsWith(".mcd", StringComparison.OrdinalIgnoreCase))
                plan.Add((entry, relative));
        }
        if (plan.Count == 0) throw new Problem(skipped.Count > 0
            ? "None of the games in this backup are in your library. Add them, then restore again."
            : "This backup has no saves this PC can use.");

        try { Create(games, includeStates: manifest.IncludesStates, name: "Before restore " + Stamp() + ".zip"); }
        catch (Problem) { } // nothing here yet to keep

        var root = AppPaths.Root;
        foreach (var (entry, relative) in plan)
        {
            var target = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temporary = target + ".restoring";
            entry.ExtractToFile(temporary, overwrite: true);
            File.Move(temporary, target, overwrite: true);
        }
        return new RestoreResult(plan.Count, restoredGames.Count, skipped);
    }

    /// Backups in the folder, newest first.
    public static List<string> Existing() =>
        Directory.EnumerateFiles(Folder, "*.zip").OrderByDescending(File.GetLastWriteTimeUtc).ToList();

    private static string Stamp() => DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture);
}
