using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// A game's saves wherever its emulator keeps them (P4): the battery save, and the console's own storage for the
/// consoles that keep saves there: a Switch save folder (Ryujinx, Lichii), a Wii title's data, GameCube GCI saves, a
/// PSP SAVEDATA folder, a Vita, Wii U or PS3 save. Found from the game's own ID, so it works before the game has been
/// played here, and from what its sessions wrote (SaveVault) for the rest. Exported as a ZIP of the files at their
/// places in the data folder (as Save History keeps them) with a small manifest, and imported back, on this PC or another.
public static class ConsoleSaves
{
    public const string Manifest = "kestrel-saves.json";
    private const long Largest = 512L << 20;

    private static string Root => AppPaths.Root;
    private static string Full(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
    private static string Relative(string path) => Path.GetRelativePath(Root, path).Replace(Path.DirectorySeparatorChar, '/');
    private static string Emulator(string name) => Path.Combine(Root, "Emulators", name);

    // MARK: Which saves are the game's

    /// The game's saves as they are now, relative to the data folder: files, or folders kept whole. Shared memory cards
    /// (a PS2 card, a GameCube .raw card) are left out: they hold every game's saves.
    public static List<string> UnitsOf(Game game)
    {
        var units = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string path) { if (File.Exists(path) || Directory.Exists(path)) units.Add(Relative(path)); }
        Add(Path.Combine(AppPaths.Saves, game.Id.ToString().ToUpperInvariant() + ".sav"));
        // A PS2 game's own memory card (Ps2Cards).
        if (game.System == GameSystem.ps2) Add(Ps2Cards.Folder(game));
        try
        {
            foreach (var path in ByGameId(game)) Add(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Write($"saves of {game.DisplayTitle}: {error.Message}");
        }
        // What the game's sessions wrote (Save History), where it is still there.
        foreach (var version in SaveVault.Versions(game.Id))
        {
            if (SaveVault.IsShared(version)) continue;
            foreach (var unit in version.Units) Add(Full(unit));
        }
        return units.Where(IsUnit).ToList();
    }

    /// A save as Save History names one: a file, or a folder kept whole.
    private static bool IsUnit(string unit) => SaveVault.Unit(unit) == unit || SaveVault.Unit(unit + "/file") == unit;

    /// The game's ID as its console names its saves: a disc ID (GameCube, Wii), a PSP disc ID, a title ID.
    public static string? GameId(Game game) => game.System switch
    {
        GameSystem.vita => ExternalEmulator.VitaTitleId(game.Path),
        GameSystem.wiiu => WiiUTitleId(game.Path),
        GameSystem.ps3 => Ps3TitleId(game.Path),
        GameSystem.wii or GameSystem.gamecube when game.Path.EndsWith(".wbfs", StringComparison.OrdinalIgnoreCase) => WbfsId(game.Path) ?? TexturePacks.GameId(game),
        _ => TexturePacks.GameId(game),
    };

    /// A WBFS file keeps a copy of the disc's header one HD sector in (its size is 1 << byte 8): the ID starts it.
    private static string? WbfsId(string path)
    {
        using var file = File.OpenRead(path);
        var head = new byte[12];
        if (file.Read(head, 0, 12) < 12 || !head.AsSpan(0, 4).SequenceEqual("WBFS"u8) || head[8] is < 9 or > 16) return null;
        file.Position = 1L << head[8];
        var id = new byte[6];
        if (file.Read(id, 0, 6) < 6) return null;
        var text = Encoding.ASCII.GetString(id);
        return text.All(char.IsAsciiLetterOrDigit) ? text : null;
    }

    private static IEnumerable<string> ByGameId(Game game)
    {
        if (GameId(game) is not string id) yield break;
        switch (game.System)
        {
            case GameSystem.gamecube when id.Length == 6:
                // Dolphin's GCI folders: Saves\User\GC\<region>\Card A\<maker>-<game code>-<name>.gci.
                foreach (var file in Files(Path.Combine(AppPaths.Saves, "User", "GC"), $"{id[4..6]}-{id[..4]}-*.gci", SearchOption.AllDirectories))
                    yield return file;
                break;
            case GameSystem.wii when id.Length == 6:
                // Saves\User\Wii\title\00010000\<the game code's four letters in hex>.
                var low = Convert.ToHexString(Encoding.ASCII.GetBytes(id[..4]));
                foreach (var high in new[] { "00010000", "00010004" })
                    if (Folder(Path.Combine(AppPaths.Saves, "User", "Wii", "title", high), low) is string title) yield return title;
                break;
            case GameSystem.psp:
                foreach (var folder in Folders(Path.Combine(AppPaths.Saves, "PSP", "SAVEDATA"), id + "*")) yield return folder;
                break;
            case GameSystem.vita:
                if (Folder(Path.Combine(Emulator("Vita3K"), "fs", "ux0", "user", "00", "savedata"), id) is string vita) yield return vita;
                break;
            case GameSystem.wiiu when id.Length == 16:
                if (Folder(Path.Combine(Emulator("Cemu"), "mlc01", "usr", "save", id[..8]), id[8..]) is string wiiu) yield return wiiu;
                break;
            case GameSystem.ps3:
                foreach (var folder in Folders(Path.Combine(Emulator("RPCS3"), "dev_hdd0", "home", "00000001", "savedata"), id + "*")) yield return folder;
                break;
            case GameSystem.n3ds when N3dsSaves.TitleId(game) is ulong n3dsTitle:
                // Azahar's virtual SD card: the title's save (title\<high>\<low>, its data folder inside) unless the game
                // is installed there (its content would come too), and its extra data's files.
                var n3dsFolder = N3dsSaves.TitleFolder(n3dsTitle);
                if (Directory.Exists(Path.Combine(n3dsFolder, "data")) && !Directory.Exists(Path.Combine(n3dsFolder, "content"))) yield return n3dsFolder;
                if (N3dsSaves.ExtDataFolder(n3dsTitle, game.Path) is string n3dsExtra)
                {
                    var archive = Path.GetDirectoryName(n3dsExtra)!;
                    foreach (var file in Directory.EnumerateFiles(archive, "*", SearchOption.AllDirectories))
                        if (Path.GetRelativePath(archive, file).Split(Path.DirectorySeparatorChar)[0] is "user" or "boss" or "metadata" or "icon") yield return file;
                }
                break;
            case GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 when ulong.TryParse(id, System.Globalization.NumberStyles.HexNumber, null, out var program):
                foreach (var folder in RyujinxSaves(program)) yield return folder;
                foreach (var folder in LichiiSaves(id)) yield return folder;
                break;
        }
    }

    /// Ryujinx's save folders (bis\user\save\<index>) say whose they are in ExtraData0: the program ID comes first.
    private static IEnumerable<string> RyujinxSaves(ulong program)
    {
        var saves = Path.Combine(Emulator("Ryujinx"), "bis", "user", "save");
        foreach (var folder in Folders(saves, "*"))
            if (RyujinxProgram(folder) == program) yield return folder;
    }

    internal static ulong? RyujinxProgram(string folder)
    {
        var extra = Path.Combine(folder, "ExtraData0");
        if (!File.Exists(extra)) return null;
        using var stream = new FileStream(extra, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> head = stackalloc byte[8];
        return stream.Read(head) == 8 ? BitConverter.ToUInt64(head) : null;
    }

    /// Lichii keeps saves as nand\user\save\<0…0>\<user>\<title ID> (and a device save under a user of zeros).
    private static IEnumerable<string> LichiiSaves(string titleId)
    {
        var saves = Path.Combine(Emulator("Lichii"), "lichii", "nand", "user", "save");
        foreach (var kind in Folders(saves, "*"))
            foreach (var user in Folders(kind, "*"))
                if (Folder(user, titleId) is string title) yield return title;
    }

    private static IEnumerable<string> Files(string folder, string pattern, SearchOption depth) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, pattern, depth) : Enumerable.Empty<string>();

    private static IEnumerable<string> Folders(string folder, string pattern) =>
        Directory.Exists(folder) ? Directory.EnumerateDirectories(folder, pattern) : Enumerable.Empty<string>();

    /// A folder by name, whatever its case (Dolphin writes title folders in lower case, Lichii in upper).
    private static string? Folder(string parent, string name) =>
        Folders(parent, "*").FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));

    /// A Wii U game unpacked as code, content and meta folders: meta\meta.xml names its title ID.
    private static string? WiiUTitleId(string path)
    {
        for (var folder = Path.GetDirectoryName(path); folder != null; folder = Path.GetDirectoryName(folder))
        {
            var meta = Path.Combine(folder, "meta", "meta.xml");
            if (!File.Exists(meta)) continue;
            var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(meta), @"<title_id[^>]*>\s*([0-9A-Fa-f]{16})\s*<");
            return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
        }
        return null;
    }

    /// A PS3 game folder's PARAM.SFO (PS3_GAME\PARAM.SFO, or beside USRDIR's parent) names its title ID.
    private static string? Ps3TitleId(string path)
    {
        for (var folder = Path.GetDirectoryName(path); folder != null; folder = Path.GetDirectoryName(folder))
        {
            var sfo = new[] { Path.Combine(folder, "PARAM.SFO"), Path.Combine(folder, "PS3_GAME", "PARAM.SFO") }.FirstOrDefault(File.Exists);
            if (sfo != null) return SfoValue(File.ReadAllBytes(sfo), "TITLE_ID");
        }
        return null;
    }

    /// One text value of a PARAM.SFO (PS3, PSP, Vita).
    internal static string? SfoValue(byte[] sfo, string key)
    {
        if (sfo.Length < 20 || !sfo.AsSpan(0, 4).SequenceEqual("\0PSF"u8)) return null;
        var keys = BitConverter.ToInt32(sfo, 8);
        var data = BitConverter.ToInt32(sfo, 12);
        var count = BitConverter.ToInt32(sfo, 16);
        for (var i = 0; i < count && 20 + i * 16 + 16 <= sfo.Length; i++)
        {
            var at = 20 + i * 16;
            var nameAt = keys + BitConverter.ToUInt16(sfo, at);
            var end = Array.IndexOf(sfo, (byte)0, nameAt);
            if (nameAt >= sfo.Length || end < 0 || Encoding.ASCII.GetString(sfo, nameAt, end - nameAt) != key) continue;
            var length = BitConverter.ToInt32(sfo, at + 4);
            var valueAt = data + BitConverter.ToInt32(sfo, at + 12);
            if (valueAt + length > sfo.Length) return null;
            return Encoding.UTF8.GetString(sfo, valueAt, length).TrimEnd('\0');
        }
        return null;
    }

    // MARK: Export

    private sealed record ManifestData(int Format, string System, string Title, string? GameId, List<string> Units, DateTime Date);

    /// Writes the game's saves to `zipPath`. Returns how many files went in; 0 when the game has no saves yet.
    public static int Export(Game game, string zipPath)
    {
        var units = UnitsOf(game);
        var files = units.SelectMany(u => FilesOf(u)).ToList();
        if (files.Count == 0) return 0;
        var size = files.Sum(f => new FileInfo(f.path).Length);
        if (size > Largest) throw new InvalidDataException($"its saves come to {size >> 20} MB, more than a save should be");
        var part = zipPath + ".part";
        try
        {
            using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
            {
                var manifest = new ManifestData(1, game.System.RawValue(), game.DisplayTitle, GameId(game), units, DateTime.UtcNow);
                using (var entry = zip.CreateEntry(Manifest).Open())
                    entry.Write(JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions { WriteIndented = true }));
                foreach (var (relative, path) in files)
                {
                    using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var entry = zip.CreateEntry(relative, CompressionLevel.Optimal);
                    entry.LastWriteTime = File.GetLastWriteTime(path);
                    using var target = entry.Open();
                    source.CopyTo(target);
                }
            }
            File.Move(part, zipPath, overwrite: true);
            Log.Write($"saves: exported {files.Count} file(s) of {game.DisplayTitle}");
            return files.Count;
        }
        finally { File.Delete(part); }
    }

    private static IEnumerable<(string relative, string path)> FilesOf(string unit)
    {
        var path = Full(unit);
        if (File.Exists(path)) return new[] { (unit, path) };
        if (!Directory.Exists(path)) return Array.Empty<(string, string)>();
        return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .Select(f => (unit + "/" + Path.GetRelativePath(path, f).Replace(Path.DirectorySeparatorChar, '/'), f))
            .OrderBy(f => f.Item1, StringComparer.Ordinal);
    }

    // MARK: Import

    /// Whether a ZIP is an export of saves (has the manifest).
    public static bool IsExport(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.GetEntry(Manifest) != null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    /// Puts an export's saves in place for `game` (on any PC): the current ones are kept in Save History first, and a
    /// save folder replaces the one there whole. Only while the game isn't running. Returns the saves put in place.
    /// Throws with a sentence for the player when the export can't be used.
    public static List<string> Import(Game game, string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var manifest = zip.GetEntry(Manifest) is { } m
            ? JsonSerializer.Deserialize<ManifestData>(m.Open()) : null;
        if (manifest == null || manifest.Format != 1) throw new InvalidDataException("This file isn't a Kestrel Lab save export.");
        if (manifest.System != game.System.RawValue())
            throw new InvalidDataException($"These saves are for {(Enum.TryParse<GameSystem>(manifest.System, out var s) ? s.Name() : manifest.System)}, not {game.System.Name()}.");
        var gameId = GameId(game);
        if (manifest.GameId != null && gameId != null && !string.Equals(manifest.GameId, gameId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"These saves are for another game ({manifest.Title}).");

        // Where each exported save goes on this PC.
        var places = new Dictionary<string, string>(StringComparer.Ordinal);
        var ryujinx = RyujinxPlaces(game, zip, manifest.Units);
        foreach (var unit in manifest.Units)
            if ((ryujinx.TryGetValue(unit, out var mapped) ? mapped : Place(game, unit)) is string place) places[unit] = place;
        if (places.Count == 0) throw new InvalidDataException("There are no saves in this file for this game.");

        var staging = Path.Combine(Root, "Save History", "importing-" + Guid.NewGuid().ToString("N"));
        try
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            long size = 0;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName == Manifest) continue;
                var unit = places.Keys.FirstOrDefault(u => entry.FullName == u || entry.FullName.StartsWith(u + "/", StringComparison.Ordinal));
                if (unit == null || entry.FullName.Split('/').Any(p => p is "" or "." or ".." || p.Contains(':') || p.Contains('\\'))) continue;
                size += entry.Length;
                if (size > Largest) throw new InvalidDataException("These saves are too large.");
                var path = Path.Combine(staging, places[unit].Replace('/', Path.DirectorySeparatorChar) + entry.FullName[unit.Length..].Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path);
                found.Add(places[unit]);
            }
            if (found.Count == 0) throw new InvalidDataException("There are no saves in this file for this game.");
            // A Ryujinx save folder keeps its own ExtraData files: they name this PC's user and index, not the other's.
            foreach (var unit in found.Where(u => u.StartsWith(RyujinxSaveRoot, StringComparison.OrdinalIgnoreCase)))
                foreach (var extra in Files(Full(unit), "ExtraData*", SearchOption.TopDirectoryOnly))
                    File.Copy(extra, Path.Combine(staging, unit.Replace('/', Path.DirectorySeparatorChar), Path.GetFileName(extra)), overwrite: true);

            SaveVault.KeepBefore(game, found, "Before importing");
            var aside = new List<(string from, string to)>();
            var placed = new List<string>();
            try
            {
                foreach (var unit in found)
                {
                    var (target, old) = (Full(unit), Full(unit) + ".before-import");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Delete(old);
                    if (Directory.Exists(target) || File.Exists(target)) { Move(target, old); aside.Add((target, old)); }
                    Move(Path.Combine(staging, unit.Replace('/', Path.DirectorySeparatorChar)), target);
                    placed.Add(target);
                }
            }
            catch
            {
                foreach (var path in placed) Delete(path);
                foreach (var (from, to) in aside) Move(to, from);
                throw;
            }
            foreach (var (_, old) in aside)
                try { Delete(old); } catch (Exception error) { Log.Write("saves: " + error.Message); }
            Log.Write($"saves: imported {found.Count} save(s) into {game.DisplayTitle}");
            return found.ToList();
        }
        finally { try { Delete(staging); } catch (IOException) { } }
    }

    /// Where an exported save goes here. The same place, but for this game's own battery save, and for Switch saves,
    /// whose folders are named per PC: Ryujinx's by an index of its own (the game must have saved here once, so the
    /// index knows it), Lichii's by the user's profile.
    private const string RyujinxSaveRoot = "Emulators/Ryujinx/bis/user/save/";

    /// Ryujinx's exported folders onto this PC's folders of the same game, paired by the save's kind (ExtraData0: its
    /// type at 0x20 and index at 0x22; the user's ID in it differs from PC to PC).
    private static Dictionary<string, string> RyujinxPlaces(Game game, ZipArchive zip, List<string> units)
    {
        var theirs = units.Where(u => u.StartsWith(RyujinxSaveRoot, StringComparison.OrdinalIgnoreCase)).ToList();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (theirs.Count == 0) return result;
        static string Kind(byte[] extra) => extra.Length >= 0x24 ? Convert.ToHexString(extra, 0x20, 4) : "";
        var mine = GameId(game) is string id && ulong.TryParse(id, System.Globalization.NumberStyles.HexNumber, null, out var program)
            ? RyujinxSaves(program).ToDictionary(f => f, f => Kind(File.ReadAllBytes(Path.Combine(f, "ExtraData0")))) : new();
        foreach (var unit in theirs)
        {
            var extra = zip.GetEntry(unit + "/ExtraData0") is { } entry ? ReadAll(entry) : Array.Empty<byte>();
            var match = mine.Where(m => m.Value == Kind(extra)).Select(m => m.Key).ToList();
            if (match.Count != 1) throw new InvalidDataException("Play the game once on this PC and save in it, then import its saves.");
            result[unit] = Relative(match[0]);
            mine.Remove(match[0]);
        }
        return result;
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static string? Place(Game game, string unit)
    {
        var parts = unit.Split('/');
        if (parts.Any(p => p is "" or "." or ".." || p.Contains(':') || p.Contains('\\'))) return null;
        if (parts.Length == 2 && parts[0] == "Saves" && parts[1].EndsWith(".sav", StringComparison.OrdinalIgnoreCase))
            return "Saves/" + game.Id.ToString().ToUpperInvariant() + ".sav";
        if (unit.StartsWith("Emulators/Lichii/lichii/nand/user/save/", StringComparison.OrdinalIgnoreCase) && parts.Length == 9)
        {
            var user = parts[7];
            if (user.Trim('0').Length == 0) return unit; // the device's save, the same on every PC
            var users = Folders(Full(string.Join('/', parts[..7])), "*").Select(Path.GetFileName).Where(u => u!.Trim('0').Length > 0).ToList();
            if (users.Contains(user, StringComparer.OrdinalIgnoreCase) || users.Count == 0) return unit;
            if (users.Count > 1) throw new InvalidDataException("This PC's Switch has more than one user; import the save from Lichii.");
            return string.Join('/', parts[..7]) + "/" + users[0] + "/" + parts[8];
        }
        return IsUnit(unit) ? unit : null;
    }

    // MARK: Checks

    /// `--saves units|export|import <game file> <zip> <report>`: a library game's saves listed, exported or imported.
    public static int Command(string what, string gamePath, string zip, string report)
    {
        try
        {
            var game = LibraryStore.Load().Games.FirstOrDefault(g => string.Equals(g.Path, gamePath, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("not in the library: " + gamePath);
            var lines = new List<string> { $"game: {game.DisplayTitle} ({game.System.RawValue()}), ID {GameId(game) ?? "none"}" };
            switch (what)
            {
                case "units": lines.AddRange(UnitsOf(game).Select(u => "save: " + u)); break;
                case "export": lines.Add($"exported {Export(game, zip)} file(s)"); break;
                case "import": lines.AddRange(Import(game, zip).Select(u => "imported: " + u)); break;
                default: throw new InvalidOperationException("units, export or import");
            }
            File.WriteAllLines(report, lines);
            return 0;
        }
        catch (Exception error) { File.WriteAllText(report, "failed: " + error.Message); return 1; }
    }

    /// `--storage-check <report>` (CI): made-up GameCube and Wii games and saves in a throwaway data folder, found by the
    /// games' IDs, exported, changed, imported back, and refused for the wrong game.
    public static int SelfCheck(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Expect(bool ok, string what) { lines.Add((ok ? "ok    " : "FAIL  ") + what); failed |= !ok; }
        try
        {
            if (Environment.GetEnvironmentVariable("KESTREL_DATA_FOLDER") is not { Length: > 0 }) throw new InvalidOperationException("needs KESTREL_DATA_FOLDER");
            void Put(string relative, string text) { Directory.CreateDirectory(Path.GetDirectoryName(Full(relative))!); File.WriteAllText(Full(relative), text); }
            string Read(string relative) => File.Exists(Full(relative)) ? File.ReadAllText(Full(relative)) : "";
            Game Disc(GameSystem system, string id)
            {
                var path = Full("Games/" + id + ".iso");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, Encoding.ASCII.GetBytes(id).Concat(new byte[64]).ToArray());
                return new Game { Title = id, System = system, Path = path };
            }
            var cube = Disc(GameSystem.gamecube, "GM4E01");
            var wii = Disc(GameSystem.wii, "RMCE01");
            var otherWii = Disc(GameSystem.wii, "SMNE01");

            var gci = "Saves/User/GC/USA/Card A/01-GM4E-MarioKart.gci";
            Put(gci, "kart");
            Put("Saves/User/GC/USA/Card A/01-GXXE-Other.gci", "another game");
            Put("Saves/User/GC/SRAM.raw", "clock");
            Put("Saves/" + cube.Id.ToString().ToUpperInvariant() + ".sav", "battery");
            var cubeUnits = UnitsOf(cube);
            Expect(cubeUnits.Count == 2 && cubeUnits.Contains(gci), "a GameCube game's GCI save is found by its disc ID, another game's isn't");

            var title = "Saves/User/Wii/title/00010000/524d4345";
            Put(title + "/data/rksys.dat", "day 1");
            Put(title + "/content/banner.bin", "banner");
            Expect(UnitsOf(wii).SequenceEqual(new[] { title }), "a Wii game's title folder is found by its disc ID");
            Expect(UnitsOf(otherWii).Count == 0, "another Wii game has no saves");

            var zip = Full("export.zip");
            Expect(Export(wii, zip) == 2 && IsExport(zip), "exported");
            Put(title + "/data/rksys.dat", "day 2");
            Put(title + "/data/extra.dat", "added later");
            Import(wii, zip);
            Expect(Read(title + "/data/rksys.dat") == "day 1" && !File.Exists(Full(title + "/data/extra.dat")) && Read(title + "/content/banner.bin") == "banner",
                "imported back whole");
            Expect(SaveVault.Versions(wii.Id).FirstOrDefault() is { Reason: "Before importing" } kept && kept.Units.Contains(title), "the save it replaced was kept first");

            string? Refusal(Game game, string file) { try { Import(game, file); return null; } catch (InvalidDataException error) { return error.Message; } }
            Expect(Refusal(otherWii, zip) is string other && other.Contains("another game"), "refused for another game");
            Expect(Refusal(cube, zip) is string console && console.Contains("Wii"), "refused for another console");

            // The same game on another PC (another library ID): its battery save comes in under this ID.
            var cubeZip = Full("cube.zip");
            Export(cube, cubeZip);
            var elsewhere = new Game { Title = cube.Title, System = cube.System, Path = cube.Path };
            File.Delete(Full(gci));
            Import(elsewhere, cubeZip);
            Expect(Read("Saves/" + elsewhere.Id.ToString().ToUpperInvariant() + ".sav") == "battery" && Read(gci) == "kart", "on another PC the battery save takes that PC's game ID");
            Expect(!Directory.EnumerateFileSystemEntries(AppPaths.Root, "*.before-import", SearchOption.AllDirectories).Any()
                && Read("Saves/User/GC/USA/Card A/01-GXXE-Other.gci") == "another game", "nothing is left over and other saves are untouched");
            Expect(SfoValue(Sfo("TITLE_ID", "BLUS30443"), "TITLE_ID") == "BLUS30443", "a PARAM.SFO's title ID is read");

            // A 3DS cartridge image (NCSD, its title ID at 0x108): its save in Azahar's SD card is found by the title ID,
            // exported as a Checkpoint folder and imported back, and its extra data is found by the ID's middle.
            var cart = new byte[0x200];
            "NCSD"u8.CopyTo(cart.AsSpan(0x100));
            BitConverter.GetBytes(0x0004000000055D00UL).CopyTo(cart, 0x108);
            Directory.CreateDirectory(Full("Games"));
            File.WriteAllBytes(Full("Games/Pokemon X.3ds"), cart);
            var n3ds = new Game { Title = "Pokemon X", System = GameSystem.n3ds, Path = Full("Games/Pokemon X.3ds") };
            Expect(N3dsSaves.TitleId(n3ds) == 0x0004000000055D00UL, "a 3DS cartridge's title ID is read");
            var zeros = new string('0', 32);
            var sd = $"Saves/Azahar/sdmc/Nintendo 3DS/{zeros}/{zeros}";
            Put(sd + "/title/00040000/00055d00/data/00000001/main", "pokedex 1");
            Put(sd + "/extdata/00000000/0000055D/user/shared", "shared 1");
            Put(sd + "/extdata/00000000/0000055D/user.before-import/shared", "old");
            var n3dsUnits = UnitsOf(n3ds);
            Expect(n3dsUnits.Contains(sd + "/title/00040000/00055d00") && n3dsUnits.Contains(sd + "/extdata/00000000/0000055D/user/shared")
                && !n3dsUnits.Any(u => u.Contains("before-import")), "a 3DS game's save and extra data are found by its title ID");
            Expect(N3dsSaves.HasSave(0x0004000000055D00UL) && N3dsSaves.InstalledUpdate(0x0004000000055D00UL) == null, "the 3DS save is there, no update installed");
            var exported = N3dsSaves.ExportSave(0x0004000000055D00UL, "Pokemon X", AppPaths.Ensure(Full("exports")));
            Put(sd + "/title/00040000/00055d00/data/00000001/main", "pokedex 2");
            N3dsSaves.ImportSave(exported, 0x0004000000055D00UL);
            Expect(Read(sd + "/title/00040000/00055d00/data/00000001/main") == "pokedex 1" && Path.GetFileName(exported) == "Pokemon X save",
                "a 3DS save goes out as a Checkpoint folder and comes back");
            var extraOut = N3dsSaves.ExportExtData(0x0004000000055D00UL, n3ds.Path, "Pokemon X", Full("exports"));
            Put(sd + "/extdata/00000000/0000055D/user/shared", "shared 2");
            N3dsSaves.ImportExtData(extraOut, 0x0004000000055D00UL, n3ds.Path);
            Expect(Read(sd + "/extdata/00000000/0000055D/user/shared") == "shared 1", "3DS extra data goes out and comes back");
            Put(sd + "/title/0004000e/00055d00/content/00000000.app", "update");
            Expect(N3dsSaves.InstalledUpdate(0x0004000000055D00UL) != null, "an installed update is seen");

            // A GameCube save imported into the region and card chosen, and replaced only when asked.
            var gciBytes = new byte[64 + 0x2000];
            Encoding.ASCII.GetBytes("GM4E01").CopyTo(gciBytes, 0);
            Encoding.ASCII.GetBytes("MarioKart").CopyTo(gciBytes, 8);
            gciBytes[57] = 1;
            File.WriteAllBytes(Full("kart.gci"), gciBytes);
            var first = GameCubeCard.Prepare(Full("kart.gci"), "GM4E01", "EUR", "Card B");
            Expect(!first.ReplacesSave, "a new GameCube save replaces nothing");
            GameCubeCard.Install(first, "GM4E01", replacing: false);
            Expect(File.Exists(Full("Saves/User/GC/EUR/Card B/01-GM4E-MarioKart.gci")), "it goes to the chosen region and card");
            var again = GameCubeCard.Prepare(Full("kart.gci"), "GM4E01", "EUR", "Card B");
            Expect(again.ReplacesSave, "the same save again would replace it");
            string? gcRefusal = null;
            try { GameCubeCard.Install(again, "GM4E01", replacing: false); } catch (GameCubeCard.Problem error) { gcRefusal = error.Message; }
            Expect(gcRefusal != null, "it isn't replaced without asking");
            Expect(GameCubeCard.Entries("GM4E01").Count(e => e.Region == "EUR") == 1, "the card lists the game's save once");
        }
        catch (Exception error) { lines.Add("FAIL  " + error); failed = true; }
        lines.Add(failed ? "FAIL" : "PASS");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }

    /// A PARAM.SFO with one text value, for the check.
    private static byte[] Sfo(string key, string value)
    {
        var keyBytes = Encoding.ASCII.GetBytes(key + "\0\0\0\0").AsSpan(0, (key.Length + 4) & ~3).ToArray();
        var data = new byte[16];
        Encoding.UTF8.GetBytes(value).CopyTo(data, 0);
        var sfo = new byte[20 + 16 + keyBytes.Length + data.Length];
        "\0PSF"u8.CopyTo(sfo);
        BitConverter.GetBytes(0x101).CopyTo(sfo, 4);
        BitConverter.GetBytes(20 + 16).CopyTo(sfo, 8);
        BitConverter.GetBytes(20 + 16 + keyBytes.Length).CopyTo(sfo, 12);
        BitConverter.GetBytes(1).CopyTo(sfo, 16);
        BitConverter.GetBytes((ushort)0).CopyTo(sfo, 20);
        BitConverter.GetBytes((ushort)0x0204).CopyTo(sfo, 22);
        BitConverter.GetBytes(value.Length + 1).CopyTo(sfo, 24);
        BitConverter.GetBytes(16).CopyTo(sfo, 28);
        BitConverter.GetBytes(0).CopyTo(sfo, 32);
        keyBytes.CopyTo(sfo, 36);
        data.CopyTo(sfo, 36 + keyBytes.Length);
        return sfo;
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
}
