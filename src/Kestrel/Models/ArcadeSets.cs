using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kestrel.Emulation;

namespace Kestrel.Models;

/// One MAME ROM set the arcade core can run, from arcade_games.json (the iPhone app's Tools/arcade/make_game_list.py,
/// made from MAME's own game list for the drivers built into the core). Status is MAME's driver status: g good, i imperfect,
/// p preliminary (not fully working).
public sealed record ArcadeSet(string Title, string? Parent, string? Bios, bool IsGame, string[] Devices, uint[] Crcs, string[] Discs, string[] Undumped,
    string? Status = null, bool States = false);

/// Arcade ROM sets: MAME's, and those of Sega's NAOMI and Sammy's Atomiswave, which Flycast runs (the iPhone's
/// ArcadeSets, ArcadeDisks and NaomiSets).
///
/// Both cores open a game by its set name (the zip's name) and look for its parent set beside it; MAME also looks in
/// System/mame/bios and System/mame/roms. The library keeps files where they are, under any name, so a game whose zip
/// is renamed, or whose parent set or disc is elsewhere, starts from a folder in the cache that has them all under
/// MAME's names (hard links where the drive allows, else copies).
public static class ArcadeSets
{
    public sealed record KnownSet(string Name, string Driver, string Title);

    private static readonly Lazy<(string mame, Dictionary<string, ArcadeSet> sets)> Table = new(() =>
    {
        var sets = new Dictionary<string, ArcadeSet>(StringComparer.Ordinal);
        using var stream = Resource("arcade_games.json");
        using var json = JsonDocument.Parse(stream);
        foreach (var item in json.RootElement.GetProperty("sets").EnumerateObject())
        {
            string? Text(string key) => item.Value.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            string[] Words(string key) => Text(key)?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
            sets[item.Name] = new ArcadeSet(Text("t") ?? item.Name, Text("p"), Text("b"), Text("x") == null, Words("d"),
                Words("c").Select(crc => Convert.ToUInt32(crc, 16)).ToArray(), Words("h"), Words("u"), Text("s"),
                item.Value.TryGetProperty("v", out var states) && states.ValueKind == JsonValueKind.Number && states.GetInt32() == 1);
        }
        return (json.RootElement.GetProperty("mame").GetString() ?? "", sets);
    });

    public static IReadOnlyDictionary<string, ArcadeSet> Sets => Table.Value.sets;

    /// The MAME version the core and its game list come from. ROM sets must match it.
    public static string MameVersion => Table.Value.mame;

    /// Which sets each ROM belongs to, by its CRC-32.
    private static readonly Lazy<Dictionary<uint, List<string>>> SetsByCrc = new(() =>
    {
        var index = new Dictionary<uint, List<string>>();
        foreach (var (name, set) in Sets)
            foreach (var crc in set.Crcs)
            {
                if (!index.TryGetValue(crc, out var names)) index[crc] = names = new List<string>();
                names.Add(name);
            }
        return index;
    });

    /// Every MAME set that takes coins, not only those the core runs (the iPhone's mame_all_sets.bin).
    private static readonly Lazy<Dictionary<string, KnownSet>> AllSets = new(() =>
    {
        var sets = new Dictionary<string, KnownSet>(StringComparer.Ordinal);
        using var packed = new DeflateStream(Resource("mame_all_sets.bin"), CompressionMode.Decompress);
        using var reader = new StreamReader(packed, Encoding.UTF8);
        while (reader.ReadLine() is string line)
        {
            var fields = line.Split('\t', 4);
            if (line.StartsWith('#') || fields.Length < 4) continue;
            sets[fields[0]] = new KnownSet(fields[0], fields[1], fields[3]);
        }
        return sets;
    });

    private static Stream Resource(string name) =>
        typeof(ArcadeSets).Assembly.GetManifestResourceStream("Kestrel.Models.Arcade." + name) ?? throw new FileNotFoundException(name);

    /// The boards' BIOS sets, by MAME's names (Flycast's naomi_roms.cpp). The player's own; none is shipped.
    public static readonly string[] NaomiBiosNames = { "naomi", "naomi2", "naomigd", "hod2bios", "f355dlx", "f355bios", "airlbios", "awbios" };

    /// The set name in a file's name. The American Laser Games BIOS is often found as algbios.zip.
    private static string Stem(string path) =>
        Path.GetFileNameWithoutExtension(path).ToLowerInvariant() is var stem && stem == "algbios" ? "alg_bios" : stem;

    private static bool SameFolder(string a, string b) => string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    // MARK: Which set a file is

    /// Whether only a console uses this file type: an archive with one inside is a console game, whatever its name.
    private static bool IsConsoleFile(string name)
    {
        var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return ext is not ("" or "bin" or "rom" or "img" or "prg" or "int" or "min" or "cv" or "col" or "abs" or "o" or "sg" or "ws" or "gb" or "md" or "neo" or "chd")
            && RomIdentifier.CartridgeSystem(ext) != null;
    }

    private static readonly Dictionary<string, (long size, DateTime time, string? set)> ByContents = new(StringComparer.OrdinalIgnoreCase);

    /// The set an archive is: by its name, else by its ROMs' checksums ("Robotron 2084.zip"). Null when it's neither.
    public static string? Name(string path) =>
        !Archives.IsArchive(path) ? null : Sets.ContainsKey(Stem(path)) ? Stem(path) : SetByContents(path);

    /// Two or more files, at least half of them ROMs of one set, and nothing only a console uses.
    private static string? SetByContents(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        lock (ByContents)
            if (ByContents.TryGetValue(path, out var known) && known.size == info.Length && known.time == info.LastWriteTimeUtc) return known.set;
        string? found = null;
        if (Archives.Checksums(path) is { Count: >= 2 } files && !files.Any(file => IsConsoleFile(file.name)))
        {
            var counts = new Dictionary<string, int>();
            foreach (var (_, crc) in files)
                if (SetsByCrc.Value.TryGetValue(crc, out var names))
                    foreach (var name in names) counts[name] = counts.GetValueOrDefault(name) + 1;
            // The most matching ROMs; on a tie a game before a BIOS set, then the shorter (parent) name.
            var best = counts.OrderByDescending(c => c.Value).ThenByDescending(c => Sets[c.Key].IsGame).ThenBy(c => c.Key.Length)
                .ThenBy(c => c.Key, StringComparer.Ordinal).FirstOrDefault();
            if (best.Key != null && best.Value >= 2 && best.Value * 2 >= files.Count) found = best.Key;
        }
        lock (ByContents) ByContents[path] = (info.Length, info.LastWriteTimeUtc, found);
        return found;
    }

    /// The set the core knows this archive as. Its name is a MAME set's and it holds a ROM of that set, so a zipped
    /// console game that shares a set's name ("pacman.zip") isn't one. `strict` (a whole-drive scan) takes nothing on its
    /// name alone.
    private static string? Recognised(string path, bool strict)
    {
        if (Name(path) is not string name || Archives.Checksums(path) is not { } files) return null;
        // The set's own ROMs, or its clones' for a merged parent set.
        var known = Sets[name].Crcs.Concat(Sets.Values.Where(other => other.Parent == name).SelectMany(other => other.Crcs)).ToHashSet();
        if (files.Any(file => known.Contains(file.crc))) return name;
        // Named after the set, with ROMs from another MAME version: the name decides when it holds several files and none
        // that only a console or a PC program uses.
        return !strict && files.Count >= 2 && !files.Any(file => IsConsoleFile(file.name)
            || Path.GetExtension(file.name).ToLowerInvariant() is ".exe" or ".com" or ".bat") ? name : null;
    }

    /// The arcade system an archive is a game for, or null.
    public static GameSystem? SystemFor(string path, bool strict = false)
    {
        try
        {
            if (!Archives.IsArchive(path)) return null;
            if (NaomiSet(path) is KnownSet naomi)
            {
                if (Archives.Checksums(path) is not { } files || files.Count < (strict ? 2 : 1) || files.Any(file => IsConsoleFile(file.name))) return null;
                return naomi.Driver == "dc_atomiswave" ? GameSystem.atomiswave : GameSystem.naomi;
            }
            return Recognised(path, strict) is string name && Sets[name].IsGame ? GameSystem.arcade : null;
        }
        catch (Exception) { return null; }
    }

    /// A NAOMI or Atomiswave game's set, by the archive's name (BIOS sets left out).
    private static KnownSet? NaomiSet(string path) =>
        Archives.IsArchive(path) && !NaomiBiosNames.Contains(Stem(path)) && AllSets.Value.TryGetValue(Stem(path), out var set)
            && set.Driver is "naomi" or "dc_atomiswave" ? set : null;

    /// A BIOS or device set (neogeo.zip, qsound_hle.zip): not a game, MAME reads it for the games that need it. By its
    /// name, as this is asked of every file in a folder.
    public static bool IsSupportFile(string path) =>
        Archives.IsArchive(path) && Sets.TryGetValue(Stem(path), out var set) && !set.IsGame && Recognised(path, strict: false) != null;

    /// MAME's title, as its game list has it: what cover art is filed under. Null for anything else.
    public static string? FullTitle(string path, GameSystem system) => system switch
    {
        GameSystem.arcade => Name(path) is string name ? Sets[name].Title : null,
        GameSystem.naomi or GameSystem.atomiswave => NaomiSet(path)?.Title,
        _ => null,
    };

    /// The title for the library, without the region and revision after it.
    public static string? Title(string path, GameSystem system)
    {
        if (FullTitle(path, system) is not string full) return null;
        var title = Regex.Replace(full, @"\s*\([^()]*\)", "").Trim();
        return title.Length == 0 ? full : title;
    }

    /// For an arcade set MAME knows but the core here doesn't include: a sentence for the player. Null for anything else.
    public static string? NotIncluded(string path)
    {
        if (!Archives.IsArchive(path) || Sets.ContainsKey(Stem(path)) || NaomiSet(path) != null
            || !AllSets.Value.TryGetValue(Stem(path), out var set)) return null;
        if (Archives.Checksums(path) is not { Count: >= 2 } files || files.Any(file => IsConsoleFile(file.name))) return null;
        return $"{set.Title} ({Path.GetFileName(path)}) is an arcade game that Kestrel Lab's MAME doesn't include";
    }

    // MARK: BIOS and device sets, and discs

    private static string MameFolder => Path.Combine(AppPaths.SystemFiles, "mame");
    /// BIOS and device sets the player added.
    public static string BiosFolder => Path.Combine(MameFolder, "bios");
    /// Discs the player added, each in a folder named after its set: roms/sfiii3/cap-33s-2.chd.
    public static string RomsFolder => Path.Combine(MameFolder, "roms");
    /// The player's GD-ROM disc images, by MAME's names (gdl-0001.chd).
    public static string NaomiDiscs => Path.Combine(AppPaths.Root, "NAOMI", "disks");

    /// Everything the player added for MAME, as full paths.
    public static IEnumerable<string> Installed()
    {
        var sets = Directory.Exists(BiosFolder) ? Directory.EnumerateFiles(BiosFolder).Where(Archives.IsArchive).OrderBy(path => path) : Enumerable.Empty<string>();
        var discs = Directory.Exists(RomsFolder)
            ? Directory.EnumerateDirectories(RomsFolder).SelectMany(folder => Directory.EnumerateFiles(folder, "*.chd")).OrderBy(path => path) : Enumerable.Empty<string>();
        return sets.Concat(discs).ToList();
    }

    /// Keeps a BIOS or device set, or a disc, where the core looks. Returns the name it is kept under.
    public static string Install(string path)
    {
        if (DiscPlacement(path) is { } placement)
        {
            var first = Path.Combine(RomsFolder, placement.sets[0], placement.disc + ".chd");
            Copy(path, first);
            // The same disc for another set: a hard link, so it takes no more space.
            foreach (var set in placement.sets.Skip(1)) Put(first, Path.Combine(RomsFolder, set, placement.disc + ".chd"));
            return placement.disc + ".chd";
        }
        if (!Archives.IsArchive(path) || Recognised(path, strict: false) is not string name || Sets[name].IsGame)
            throw new InvalidDataException($"{Path.GetFileName(path)} isn't an arcade BIOS, device set or disc Kestrel Lab knows. Use MAME {MameVersion} sets with MAME's names, such as neogeo.zip.");
        var ext = Path.GetExtension(path).ToLowerInvariant();
        Copy(path, Path.Combine(BiosFolder, name + ext));
        // One copy per set: a .zip replaces a .7z of the same set and the other way round.
        File.Delete(Path.Combine(BiosFolder, name + (ext == ".zip" ? ".7z" : ".zip")));
        return name + ext;
    }

    private static void Copy(string path, string target)
    {
        if (Path.GetFullPath(path).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        try { File.Copy(path, part, overwrite: true); File.Move(part, target, overwrite: true); }
        finally { File.Delete(part); }
    }

    /// A set and its parents, nearest first.
    private static List<string> Lineage(string name)
    {
        var chain = new List<string>();
        for (string? next = name; next != null && Sets.TryGetValue(next, out var set) && !chain.Contains(next); next = set.Parent) chain.Add(next);
        return chain;
    }

    /// Every other set a game reads ROMs from: its parents, their BIOS, and its device sets.
    private static List<string> Needs(string name)
    {
        var chain = Lineage(name);
        return chain.Skip(1).Concat(chain.Select(member => Sets[member].Bios).OfType<string>())
            .Concat(Sets[name].Devices.Where(device => Sets.TryGetValue(device, out var set) && set.Crcs.Length > 0))
            .Where(set => set != name).Distinct().ToList();
    }

    /// The sets whose folders should hold a disc: for each game that names it, the oldest ancestor that names it too.
    private static readonly Lazy<Dictionary<string, List<string>>> DiscOwners = new(() =>
    {
        var owners = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, set) in Sets.Where(s => s.Value.IsGame))
            foreach (var disc in set.Discs)
            {
                var owner = Lineage(name).TakeWhile(member => Sets[member].Discs.Contains(disc, StringComparer.OrdinalIgnoreCase)).Last();
                if (!owners.TryGetValue(disc, out var list)) owners[disc] = list = new List<string>();
                if (!list.Contains(owner)) list.Add(owner);
            }
        return owners;
    });

    /// The disc a CHD is and the sets it is for: by MAME's name for the disc (cap-33s-2.chd), or the only disc of the
    /// set its folder is named after. Null for any other file.
    private static (string disc, List<string> sets)? DiscPlacement(string path)
    {
        if (!path.EndsWith(".chd", StringComparison.OrdinalIgnoreCase)) return null;
        var disc = Stem(path);
        if (!DiscOwners.Value.ContainsKey(disc))
        {
            var folder = Path.GetFileName(Path.GetDirectoryName(path) ?? "").ToLowerInvariant();
            if (!Sets.TryGetValue(folder, out var set) || !set.IsGame || set.Discs.Length != 1) return null;
            disc = set.Discs[0];
        }
        return (disc, DiscOwners.Value[disc]);
    }

    /// A disc image an arcade game needs, rather than a console's disc.
    public static bool IsDisc(string path) => DiscPlacement(path) != null;

    /// Whether an arcade disc is already where MAME finds it: under its own name, in a folder named after its set with
    /// the set beside that folder.
    public static bool IsDiscInPlace(string path)
    {
        if (DiscPlacement(path) is not { } placement || !Stem(path).Equals(placement.disc, StringComparison.OrdinalIgnoreCase)) return false;
        var folder = Path.GetDirectoryName(path) ?? "";
        return Sets.TryGetValue(Path.GetFileName(folder).ToLowerInvariant(), out var game) && game.Discs.Contains(placement.disc, StringComparer.OrdinalIgnoreCase)
            && (File.Exists(folder + ".zip") || File.Exists(folder + ".7z"));
    }

    // MARK: Starting a game

    /// The library's arcade, NAOMI and Atomiswave files, for a parent set kept in another folder (AppModel sets it).
    public static Func<IReadOnlyList<string>> Library { get; set; } = () => Array.Empty<string>();

    private static string StageFolder => Path.Combine(AppPaths.Root, "Cache", "Arcade");

    /// The file the core opens: the game's own, or one in the cache with everything it needs beside it.
    public static string LaunchFile(Game game)
    {
        try
        {
            if ((game.System == GameSystem.arcade ? MamePlan(game.Path) : NaomiPlan(game.Path)) is not { } plan) return game.Path;
            Directory.CreateDirectory(StageFolder);
            foreach (var old in Directory.EnumerateFiles(StageFolder, "*", SearchOption.AllDirectories).ToList())
                if (!plan.files.ContainsKey(Path.GetRelativePath(StageFolder, old))) TryDelete(old);
            foreach (var (name, source) in plan.files) Put(source, Path.Combine(StageFolder, name));
            Log.Write($"arcade: {Path.GetFileName(game.Path)} starts as {plan.open}, with {plan.files.Count - 1} more files beside it");
            return Path.Combine(StageFolder, plan.open);
        }
        catch (Exception error)
        {
            Log.Write($"arcade: {Path.GetFileName(game.Path)} starts from its own folder: {error.Message}");
            return game.Path;
        }
    }

    private static (string open, Dictionary<string, string> files)? MamePlan(string path)
    {
        if (Name(path) is not string name) return null;
        var sets = Needs(name).Select(set => (set, found: Find(set, path))).Where(s => s.found != null).Select(s => (s.set, s.found!.Value.file, s.found.Value.inPlace)).ToList();
        if (sets.All(s => s.inPlace) && Path.GetFileNameWithoutExtension(path).Equals(name, StringComparison.OrdinalIgnoreCase)) return null;
        // Started from the cache, the game's own folder isn't looked in: what it holds for this game comes along.
        var files = sets.ToDictionary(s => s.set + Path.GetExtension(s.file).ToLowerInvariant(), s => s.file, StringComparer.OrdinalIgnoreCase);
        var folder = Path.GetDirectoryName(path) ?? "";
        foreach (var set in Lineage(name))
            foreach (var disc in Sets[set].Discs)
                if (Path.Combine(folder, set, disc + ".chd") is var chd && File.Exists(chd)) files[Path.Combine(set, disc + ".chd")] = chd;
        var open = name + Path.GetExtension(path).ToLowerInvariant();
        files[open] = path;
        return (open, files);
    }

    /// Where a set is, and whether MAME finds it there by itself.
    private static (string file, bool inPlace)? Find(string set, string game)
    {
        foreach (var folder in new[] { Path.GetDirectoryName(game) ?? "", BiosFolder, RomsFolder })
            foreach (var ext in new[] { ".zip", ".7z" })
                if (Path.Combine(folder, set + ext) is var file && File.Exists(file)) return (file, true);
        // The arcade BIOS added for the Neo Geo serves both.
        if (set == "neogeo" && Path.Combine(AppPaths.SystemFiles, "neogeo.zip") is var shared && File.Exists(shared)) return (shared, false);
        return Library().FirstOrDefault(file => File.Exists(file) && Name(file) == set) is string other ? (other, false) : null;
    }

    /// Flycast finds a clone's parent beside the game and a GD-ROM game's disc in a folder named after its set.
    private static (string open, Dictionary<string, string> files)? NaomiPlan(string path)
    {
        if (NaomiSet(path) is not KnownSet set) return null;
        var folder = Path.GetDirectoryName(path) ?? "";
        var own = Path.Combine(folder, set.Name);
        // A disc beside the game or already in its folder wins over one in Settings › System files.
        var discs = new List<string>();
        if (Directory.Exists(NaomiDiscs)) discs.AddRange(Directory.EnumerateFiles(NaomiDiscs, "*.chd"));
        discs.AddRange(Directory.EnumerateFiles(folder, "gd*.chd"));
        if (Directory.Exists(own)) discs.AddRange(Directory.EnumerateFiles(own, "*.chd"));
        var elsewhere = Library().Where(file => NaomiSet(file) != null && File.Exists(file) && !SameFolder(Path.GetDirectoryName(file) ?? "", folder)).ToList();
        if (elsewhere.Count == 0 && discs.All(disc => SameFolder(Path.GetDirectoryName(disc) ?? "", own))) return null;
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Which set is the game's parent is only in Flycast's own list, so every set comes along.
        foreach (var file in elsewhere.Concat(Directory.EnumerateFiles(folder).Where(file => NaomiSet(file) != null))) files[Path.GetFileName(file).ToLowerInvariant()] = file;
        foreach (var disc in discs) files[Path.Combine(set.Name, Path.GetFileName(disc).ToLowerInvariant())] = disc;
        var open = Path.GetFileName(path).ToLowerInvariant();
        files[open] = path;
        return (open, files);
    }

    /// Puts a file in the cache: a hard link on the same drive, else a copy, kept while the original is unchanged.
    private static void Put(string source, string target)
    {
        var from = new FileInfo(source);
        var there = new FileInfo(target);
        if (there.Exists && there.Length == from.Length && there.LastWriteTimeUtc == from.LastWriteTimeUtc) return;
        TryDelete(target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (!Engines.CreateHardLinkW(target, source, IntPtr.Zero)) File.Copy(source, target);
    }

    private static void TryDelete(string path)
    {
        // A link to a read-only file can't be deleted without changing the player's own file: it stays.
        try { File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    // MARK: What a game is missing

    /// What an arcade game still needs, for its page and for when it doesn't start. Null when nothing is missing.
    public static string? Missing(Game game)
    {
        if (game.System != GameSystem.arcade) return null;
        try
        {
            if (Name(game.Path) is not string name || Archives.Checksums(game.Path) is not { } own) return null;
            var present = own.Select(file => file.crc).ToHashSet();
            var required = Sets[name].Crcs.ToHashSet();
            var absent = new List<string>();
            foreach (var set in Needs(name))
            {
                // A BIOS set's own ROMs count too (alg_bios is one ROM): a game's archive never holds them.
                if (!Sets[set].IsGame) required.UnionWith(Sets[set].Crcs);
                if (Find(set, game.Path) is not { } found) absent.Add(set);
                else if (Archives.Checksums(found.file) is { } files) present.UnionWith(files.Select(file => file.crc));
                else return null;
            }
            var missing = required.Count(crc => !present.Contains(crc));
            var lines = new List<string>();
            if (missing > 0)
            {
                lines.Add($"{missing} of its {required.Count} ROM files are missing or don't match MAME {MameVersion}, so it may not start.");
                if (absent.Count > 0) lines.Add($"It also needs {string.Join(", ", absent.Select(set => $"{set}.zip ({Sets[set].Title})"))}. Add it like a game.");
            }
            var roots = new[] { Path.GetDirectoryName(game.Path) ?? "", BiosFolder, RomsFolder };
            var discs = Sets[name].Discs.Where(disc => !roots.Any(root => Lineage(name).Any(set => File.Exists(Path.Combine(root, set, disc + ".chd"))))).ToList();
            if (discs.Count > 0)
                lines.Add(discs.All(Sets[name].Undumped.Contains)
                    ? "MAME has no good dump of this game's laserdisc yet, so it can't run."
                    : $"It also needs its disc image, {string.Join(", ", discs.Select(disc => disc + ".chd"))}. Add it like a game.");
            return lines.Count == 0 ? null : string.Join(" ", lines);
        }
        catch (Exception error) { Log.Write($"arcade: {Path.GetFileName(game.Path)}: {error.Message}"); return null; }
    }

    /// The BIOS and device sets (neogeo, qsound_hle...) an arcade game needs that aren't beside it or in System files,
    /// for the game page's "Add BIOS…". Empty when none are missing.
    public static List<string> MissingSupport(Game game)
    {
        if (game.System != GameSystem.arcade) return new List<string>();
        try
        {
            if (Name(game.Path) is not string name) return new List<string>();
            return Needs(name).Where(set => !Sets[set].IsGame && Find(set, game.Path) == null).ToList();
        }
        catch (Exception) { return new List<string>(); }
    }

    /// The game page's notes for an arcade game (the iPhone's arcadeNotice): a light gun game's hint, and MAME's own
    /// marks for a driver that isn't finished. Empty for a set MAME runs well with a joystick.
    public static List<string> Notes(Game game)
    {
        var notes = new List<string>();
        try
        {
            // The gun list is LightGuns' (MAME's lightgun sets and the NAOMI and Atomiswave gun games).
            if (LightGuns.Uses(game)) notes.Add("Light gun: click the picture to shoot there. Right-click to reload.");
            if (game.System != GameSystem.arcade || Name(game.Path) is not string name || !Sets.TryGetValue(name, out var set)) return notes;
            if (set.Status == "i") notes.Add("MAME marks this game's emulation as imperfect: some of its sound or graphics may be wrong.");
            if (set.Status == "p") notes.Add("MAME lists this game as not fully working yet.");
        }
        catch (Exception) { }
        return notes;
    }

    // MARK: Online rooms

    /// The set MAME keeps an arcade game's NVRAM under (<save dir>/mame/nvram/<set>/), or null for any other game.
    public static string? NvramName(Game game) => game.System == GameSystem.arcade ? Name(game.Path) : null;

    /// Whether MAME can save states for this game's set (arcade_games.json "v"): one that can't can't host a room.
    public static bool CanKeepPlace(Game game) => NvramName(game) is string set && Sets.TryGetValue(set, out var known) && known.States;

    /// An arcade game in an online room (the Android app's ArcadeSets.onlineKey, docs/online-cores.md): `mame:<set>:` and
    /// the SHA-256 of the CRC-32s MAME's list gives for the set and the sets it reads (parents, their BIOS, device sets
    /// with ROMs) that are among the player's files, sorted, each as eight lower-case hex digits and a line feed. So the
    /// same ROMs match however they are zipped or named. Null when the set's own archive can't be read.
    public static string? OnlineKey(Game game)
    {
        try
        {
            if (game.System != GameSystem.arcade || Name(game.Path) is not string name || Archives.Checksums(game.Path) is not { } own) return null;
            var wanted = Sets[name].Crcs.ToHashSet();
            var present = own.Select(file => file.crc).ToHashSet();
            foreach (var set in Needs(name))
            {
                wanted.UnionWith(Sets[set].Crcs);
                if (Find(set, game.Path) is { } found && Archives.Checksums(found.file) is { } files) present.UnionWith(files.Select(file => file.crc));
            }
            var lines = string.Concat(wanted.Where(present.Contains).Select(crc => crc.ToString("x8")).OrderBy(text => text, StringComparer.Ordinal).Select(text => text + "\n"));
            var sha = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(lines));
            return $"mame:{name}:" + Convert.ToHexString(sha).ToLowerInvariant();
        }
        catch (Exception error) { Log.Write($"arcade: {Path.GetFileName(game.Path)}: no online key: {error.Message}"); return null; }
    }

    /// MAME's options in a room, forced and announced as the host's (the same in every app; also the iPhone's and
    /// Android's defaults outside rooms).
    public static readonly IReadOnlyDictionary<string, string> RoomOptions = new Dictionary<string, string>
    {
        ["mame_rotation_mode"] = "internal", ["mame_softlists_enable"] = "disabled", ["mame_mouse_enable"] = "disabled",
        ["mame_buttons_profiles"] = "disabled", ["mame_cheats_enable"] = "disabled", ["mame_boot_to_osd"] = "disabled",
    };

    /// The message for an arcade game the core couldn't start.
    public static string LoadProblem(Game game)
    {
        var file = Path.GetFileName(game.Path);
        if (game.System != GameSystem.arcade)
            return $"{game.DisplayTitle} couldn't start. Check that its BIOS set is in Settings › System files, with its disc if it's a GD-ROM game, and that {file} has MAME's name for the game.";
        if (Name(game.Path) is null)
            return $"MAME {MameVersion} doesn't know a game called {file}. Arcade games are ZIP files named the way MAME names them (sf2.zip, mslug.zip).";
        return $"{game.DisplayTitle} couldn't start. " + (Missing(game) ?? $"The ROM set may be from a different MAME version (this one runs {MameVersion} sets) or damaged.");
    }
}
