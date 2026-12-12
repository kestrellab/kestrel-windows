using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kestrel.Models;

/// A game's save history: after each session, a copy of the saves that session wrote, kept in Save History\<game id>\
/// as small ZIP files, each of which can be put back. Which files are the game's is seen from what changed while it
/// played, so it works the same for a core's battery save, a memory card and a hosted emulator's storage. A save made of
/// several files (a Switch, Wii or PS3 save folder) is always kept and put back whole. Save states have their own list.
public static class SaveVault
{
    public sealed class Version
    {
        public string File { get; set; } = "";
        public DateTime Date { get; set; }
        /// The player's own name for it; a named version is never removed by itself.
        public string? Name { get; set; }
        /// What made it when it wasn't closing the game: "Before restoring", "Before importing".
        public string? Reason { get; set; }
        /// The saves in it, relative to the data folder: a file, or a folder kept whole.
        public List<string> Units { get; set; } = new();
        public string Hash { get; set; } = "";
        public long Size { get; set; }
    }

    private static readonly object Gate = new();
    /// A save bigger than this isn't a save (a DOS game's whole drive).
    private const long Largest = 512L << 20;

    private static string FolderOf(Guid game) => Path.Combine(AppPaths.Root, "Save History", game.ToString().ToUpperInvariant());
    private static string IndexOf(Guid game) => Path.Combine(FolderOf(game), "index.json");
    private static string Full(string relative) => Path.Combine(AppPaths.Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// Newest first.
    public static List<Version> Versions(Guid game)
    {
        lock (Gate) return Load(game);
    }

    private static List<Version> Load(Guid game)
    {
        var index = IndexOf(game);
        if (!File.Exists(index)) return new();
        try
        {
            return (JsonSerializer.Deserialize<List<Version>>(File.ReadAllText(index)) ?? new())
                .Where(v => File.Exists(Path.Combine(FolderOf(game), v.File))).OrderByDescending(v => v.Date).ToList();
        }
        catch (Exception error) when (error is JsonException or IOException) { Log.Write("save history: " + error.Message); return new(); }
    }

    private static void Store(Guid game, List<Version> versions) =>
        AtomicFile.Write(IndexOf(game), JsonSerializer.SerializeToUtf8Bytes(versions, new JsonSerializerOptions { WriteIndented = true }));

    // MARK: Which files are saves

    /// Folders where saves are, and how many folder levels below each make one save (0: every file is one).
    private static readonly (string folder, int levels)[] Places =
    {
        ("Saves/User/GC", 0),
        ("Saves/User/Wii/title/00010000", 1), ("Saves/User/Wii/title/00010001", 1), ("Saves/User/Wii/title/00010004", 1), ("Saves/User/Wii/title/00010005", 1),
        ("System/pcsx2/memcards", 0),
        ("Emulators/Ryujinx/bis/user/save", 1),
        ("Emulators/Lichii/lichii/nand/user/save", 3),
        ("Emulators/RPCS3/dev_hdd0/home/00000001/savedata", 1),
        ("Emulators/Cemu/mlc01/usr/save", 2),
        ("Emulators/Vita3K/fs/ux0/user/00/savedata", 1),
        ("Emulators/Xenia/content", 4),
    };

    /// The save a file belongs to (itself, or the folder kept whole), relative to the data folder; null when the file
    /// isn't a save.
    internal static string? Unit(string relative)
    {
        var parts = relative.Split('/');
        if (parts.Any(p => p is "" or "." or ".." || p.Contains(':') || p.Contains('\\'))) return null;
        var extension = Path.GetExtension(relative).ToLowerInvariant();
        // GameCube's clock and settings, written every time a game runs.
        if (parts[^1].Equals("SRAM.raw", StringComparison.OrdinalIgnoreCase)) return null;
        if (extension is ".tmp" or ".bak" or ".lock" or ".log" or ".part" or ".restoring" or ".before-import") return null;
        foreach (var (folder, levels) in Places)
        {
            if (!relative.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)) continue;
            var depth = folder.Split('/').Length + levels;
            // Xenia: <profile>/<title>/<kind>/<save>; only kind 00000001 is a save (2 is downloaded content).
            if (folder.EndsWith("Xenia/content") && (parts.Length <= depth || parts[5] != "00000001")) return null;
            return levels == 0 ? relative : parts.Length > depth ? string.Join('/', parts[..depth]) : null;
        }
        if (parts[0] != "Saves" || parts.Length < 2 || parts[1] == "User") return null;
        if (parts.Any(p => p.Contains("cache", StringComparison.OrdinalIgnoreCase) || p.Contains("shader", StringComparison.OrdinalIgnoreCase))) return null;
        if (parts.Length == 2) return relative;
        // PSP: Saves/PSP/SAVEDATA/<save>. A core with a folder for each game: Saves/<core>/<game id>.
        if (parts.Length > 4 && parts[2] == "SAVEDATA") return string.Join('/', parts[..4]);
        if (parts.Length > 3 && Guid.TryParse(parts[2], out _)) return string.Join('/', parts[..3]);
        // 3DS: .../title/<kind>/<id>/data.
        var title = Array.IndexOf(parts, "title");
        if (title > 0 && parts.Length > title + 3) return string.Join('/', parts[..(title + 3)]);
        return relative;
    }

    /// One card that many games save to: putting it back takes every game on it back.
    public static bool IsShared(Version version) => version.Units.Any(u =>
        u.StartsWith("System/pcsx2/memcards/", StringComparison.OrdinalIgnoreCase) || u.EndsWith(".mcd", StringComparison.OrdinalIgnoreCase)
        || u.StartsWith("Saves/User/GC/", StringComparison.OrdinalIgnoreCase) && u.EndsWith(".raw", StringComparison.OrdinalIgnoreCase));

    /// The saves written since `since`. Another game's battery save (Cloud Sync may bring one in meanwhile) isn't this game's.
    private static List<string> Changed(Guid game, DateTime since)
    {
        var units = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        void Look(string folder, SearchOption depth)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", depth))
            {
                if (file.LastWriteTimeUtc < since) continue;
                if (Unit(Path.GetRelativePath(AppPaths.Root, file.FullName).Replace(Path.DirectorySeparatorChar, '/')) is not string unit) continue;
                if (unit.Split('/').Select(p => Path.GetFileNameWithoutExtension(p)).Any(p => Guid.TryParseExact(p, "D", out var id) && id != game)) continue;
                units.Add(unit);
            }
        }
        foreach (var (folder, _) in Places) Look(Full(folder), SearchOption.AllDirectories);
        Look(AppPaths.Saves, SearchOption.TopDirectoryOnly);
        foreach (var folder in Directory.EnumerateDirectories(AppPaths.Saves))
            if (Path.GetFileName(folder) != "User") Look(folder, SearchOption.AllDirectories);
        return units.ToList();
    }

    private static IEnumerable<(string relative, string path)> FilesOf(string unit)
    {
        var path = Full(unit);
        if (File.Exists(path)) return new[] { (unit, path) };
        if (!Directory.Exists(path)) return Array.Empty<(string, string)>();
        return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            .Select(f => (unit + "/" + Path.GetRelativePath(path, f).Replace(Path.DirectorySeparatorChar, '/'), f))
            .Where(f => !f.f.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) && !f.f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Item1, StringComparer.Ordinal);
    }

    // MARK: Keeping

    /// After a session that began at `started`: keeps the saves it wrote, unless they are the same as a version already
    /// kept. Runs off the UI thread; never throws.
    public static void KeepAfterPlaying(Game game, DateTime started)
    {
        if ((AppSettings.Shared?.SaveVersionsKept ?? 20) <= 0) return;
        try { lock (Gate) Keep(game.Id, Changed(game.Id, started), null); }
        catch (Exception error) { Log.Write($"save history of {game.DisplayTitle}: {error.Message}"); }
    }

    /// Before the game's battery save is replaced by an imported one.
    public static void KeepBefore(Game game, string reason)
    {
        try { lock (Gate) Keep(game.Id, new List<string> { "Saves/" + game.Id.ToString().ToUpperInvariant() + ".sav" }, reason); }
        catch (Exception error) { Log.Write($"save history of {game.DisplayTitle}: {error.Message}"); }
    }

    /// Before saves in the console's storage (a Switch save folder, a Wii title, a GCI file) are replaced by imported
    /// ones: `units` as Unit names them, relative to the data folder.
    public static void KeepBefore(Game game, IEnumerable<string> units, string reason)
    {
        try { lock (Gate) Keep(game.Id, units.ToList(), reason); }
        catch (Exception error) { Log.Write($"save history of {game.DisplayTitle}: {error.Message}"); }
    }

    private static void Keep(Guid game, List<string> units, string? reason)
    {
        var files = units.SelectMany(FilesOf).ToList();
        if (files.Count == 0) return;
        var size = files.Sum(f => new FileInfo(f.path).Length);
        if (size > Largest) { Log.Write($"save history: {size >> 20} MB is too large to keep"); return; }
        var folder = AppPaths.Ensure(FolderOf(game));
        var date = DateTime.UtcNow;
        var name = date.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture) + ".zip";
        var target = Path.Combine(folder, name);
        string hash;
        try
        {
            using (var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                using (var zip = ZipFile.Open(target + ".part", ZipArchiveMode.Create))
                    foreach (var (relative, path) in files)
                    {
                        // Read once, so what is hashed is what is kept.
                        byte[] bytes;
                        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            bytes = new byte[stream.Length];
                            stream.ReadExactly(bytes);
                        }
                        all.AppendData(Encoding.UTF8.GetBytes(relative + "\0" + bytes.Length + "\0"));
                        all.AppendData(bytes);
                        using var entry = zip.CreateEntry(relative, CompressionLevel.Optimal).Open();
                        entry.Write(bytes);
                    }
                hash = Convert.ToHexString(all.GetHashAndReset());
            }
            var versions = Load(game);
            if (versions.Any(v => v.Hash == hash)) return;
            File.Move(target + ".part", target);
            versions.Insert(0, new Version { File = name, Date = date, Reason = reason, Units = units.Where(u => FilesOf(u).Any()).ToList(), Hash = hash, Size = size });
            var kept = Math.Max(1, AppSettings.Shared?.SaveVersionsKept ?? 20);
            var extra = versions.Where(v => v.Name == null).Skip(kept).ToList();
            Store(game, versions.Except(extra).ToList());
            foreach (var old in extra) File.Delete(Path.Combine(folder, old.File));
            Log.Write($"save history: kept {files.Count} file(s), {size >> 10} KB");
        }
        finally { File.Delete(target + ".part"); }
    }

    // MARK: Putting one back

    /// Puts a version's saves in place of the current ones, which are kept first. Only while no game is running.
    public static void Restore(Guid game, Version version)
    {
        lock (Gate)
        {
            var staging = Path.Combine(FolderOf(game), "restoring-" + Guid.NewGuid().ToString("N"));
            try
            {
                // All of it is unpacked before anything is touched; a damaged file stops here.
                var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var zip = ZipFile.OpenRead(Path.Combine(FolderOf(game), version.File)))
                    foreach (var entry in zip.Entries)
                    {
                        var unit = version.Units.FirstOrDefault(u => entry.FullName == u || entry.FullName.StartsWith(u + "/", StringComparison.Ordinal));
                        if (unit == null || entry.FullName.Split('/').Any(p => p is "" or "." or ".." || p.Contains(':') || p.Contains('\\'))) continue;
                        var path = Path.Combine(staging, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        entry.ExtractToFile(path);
                        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                        found.Add(unit);
                    }
                if (found.Count == 0) throw new InvalidDataException("there is no save in it");

                Keep(game, found.ToList(), "Before restoring");

                var aside = new List<(string from, string to)>();
                var placed = new List<string>();
                try
                {
                    foreach (var unit in found)
                    {
                        var (target, old) = (Full(unit), Full(unit) + ".restoring");
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        Delete(old);
                        if (Directory.Exists(target) || File.Exists(target)) { Move(target, old); aside.Add((target, old)); }
                        Move(Path.Combine(staging, unit.Replace('/', Path.DirectorySeparatorChar)), target);
                        placed.Add(target);
                    }
                }
                catch
                {
                    // Back as it was: never half of one save and half of another.
                    foreach (var path in placed) Delete(path);
                    foreach (var (from, to) in aside) Move(to, from);
                    throw;
                }
                foreach (var (_, old) in aside)
                    try { Delete(old); } catch (Exception error) { Log.Write("save history: " + error.Message); }
                Log.Write($"save history: put back the version of {version.Date:u}");
            }
            finally { try { Delete(staging); } catch (IOException) { } }
        }
    }

    /// `--vault-check <report>` (CI): made-up saves in a throwaway data folder, kept after a session and put back.
    public static int SelfCheck(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Expect(bool ok, string what) { lines.Add((ok ? "ok    " : "FAIL  ") + what); failed |= !ok; }
        try
        {
            if (Environment.GetEnvironmentVariable("KESTREL_DATA_FOLDER") is not { Length: > 0 }) throw new InvalidOperationException("needs KESTREL_DATA_FOLDER");
            var game = new Game { Title = "Made up", System = GameSystem.nintendoSwitch, Path = "x" };
            var battery = "Saves/" + game.Id.ToString().ToUpperInvariant() + ".sav";
            const string folder = "Emulators/Ryujinx/bis/user/save/0000000000000007";
            void Put(string relative, string text) { Directory.CreateDirectory(Path.GetDirectoryName(Full(relative))!); File.WriteAllText(Full(relative), text); }
            string Read(string relative) => File.Exists(Full(relative)) ? File.ReadAllText(Full(relative)) : "";

            Put("Saves/User/GC/USA/Card A/01-OLD.gci", "another game");
            File.SetLastWriteTimeUtc(Full("Saves/User/GC/USA/Card A/01-OLD.gci"), DateTime.UtcNow.AddDays(-1));
            var start = DateTime.UtcNow.AddSeconds(-5);
            Put(battery, "one");
            Put(folder + "/0/main.dat", "day 1");
            Put(folder + "/0/steady.dat", "never changes");
            File.SetLastWriteTimeUtc(Full(folder + "/0/steady.dat"), DateTime.UtcNow.AddDays(-1));
            Put("Saves/" + Guid.NewGuid().ToString().ToUpperInvariant() + ".sav", "synced for another game");
            Put("Saves/User/GC/SRAM.raw", "clock");
            KeepAfterPlaying(game, start);
            var kept = Versions(game.Id);
            Expect(kept.Count == 1 && kept[0].Units.Count == 2 && kept[0].Units.Contains(battery) && kept[0].Units.Contains(folder), "only this session's saves are kept, a save folder whole");
            KeepAfterPlaying(game, start);
            Expect(Versions(game.Id).Count == 1, "the same saves aren't kept twice");

            Put(battery, "two");
            Put(folder + "/0/main.dat", "day 2");
            Put(folder + "/0/new.dat", "added on day 2");
            KeepAfterPlaying(game, start);
            Expect(Versions(game.Id).Count == 2, "a changed save is a new version");
            Put(battery, "three");
            Restore(game.Id, Versions(game.Id).Last());
            Expect(Read(battery) == "one" && Read(folder + "/0/main.dat") == "day 1" && Read(folder + "/0/steady.dat") == "never changes", "the first version is back");
            Expect(!File.Exists(Full(folder + "/0/new.dat")), "a file added later is gone from the save folder");
            var current = Versions(game.Id).First();
            Expect(current.Reason == "Before restoring", "the save it replaced was kept first");
            Restore(game.Id, current);
            Expect(Read(battery) == "three" && Read(folder + "/0/new.dat") == "added on day 2", "and can be put back");
            Expect(!Directory.EnumerateFileSystemEntries(AppPaths.Root, "*.restoring", SearchOption.AllDirectories).Any() && Read("Saves/User/GC/USA/Card A/01-OLD.gci") == "another game", "nothing is left over and other saves are untouched");

            File.WriteAllText(Path.Combine(FolderOf(game.Id), Versions(game.Id).Last().File), "damaged");
            var refused = false;
            try { Restore(game.Id, Versions(game.Id).Last()); } catch (Exception) { refused = true; }
            Expect(refused && Read(battery) == "three", "a damaged version changes nothing");

            Rename(game.Id, Versions(game.Id).Last(), "First");
            for (var i = 0; i < 25; i++) { Put(battery, "many " + i); KeepAfterPlaying(game, start); }
            var all = Versions(game.Id);
            Expect(all.Count == 21 && all[^1].Name == "First", "the oldest go, named ones stay");
            Expect(Unit("Emulators/Xenia/content/0000000000000000/545408A7/00000002/Pack/a") == null && Unit("Saves/../x.sav") == null, "downloads and odd paths aren't saves");
        }
        catch (Exception error) { lines.Add("FAIL  " + error); failed = true; }
        lines.Add(failed ? "FAIL" : "PASS");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else if (File.Exists(path)) File.Delete(path);
    }

    public static void Rename(Guid game, Version version, string? name)
    {
        lock (Gate)
        {
            var versions = Load(game);
            if (versions.FirstOrDefault(v => v.File == version.File) is not { } found) return;
            found.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            Store(game, versions);
        }
    }

    public static void Remove(Guid game, Version version)
    {
        lock (Gate)
        {
            Store(game, Load(game).Where(v => v.File != version.File).ToList());
            File.Delete(Path.Combine(FolderOf(game), version.File));
        }
    }
}
