using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Sync;

/// Saves that live in a console's storage rather than in a battery file (P4), as Cloud Sync names them: the iPhone's
/// ConsoleSave.rules and gameRules, with where this PC's emulators keep the same saves. Slot names and the files inside
/// a slot are the iPhone's (`wii/00010000/524d4345/data`, `psp/ULUS10041DATA00`, `switch/0100000000010000-1-0`,
/// `dc-vmu/Sonic.A1.bin`), so a save goes between the PC and the phone whatever folder each keeps it in.
///
/// Console rules belong to the `console-saves` entry of a catalog; Wii Miis and 3DS extra data are published in catalogs
/// of their own beside it (miis.json, 3ds-extdata.json), as the iPhone does. Game rules belong to a game's own entry,
/// beside its battery save and states: the files a core writes beside the game (VMUs, Saturn and Neo Geo backup RAM,
/// a home computer's disks, an engine's saves), which this PC keeps in the game's own save folder (Saves\<core>\<ID>).
public static class ConsoleStorage
{
    private abstract record Part
    {
        public abstract bool Matches(string name);
    }

    private sealed record Literal(string Text) : Part { public override bool Matches(string name) => name == Text; }
    private sealed record AnyName : Part { public override bool Matches(string name) => SafeName(name); }
    private sealed record Hex(int Length) : Part
    {
        public override bool Matches(string name) => name.Length == Length && name.All(Uri.IsHexDigit);
    }
    private sealed record OneOf(string[] Names) : Part { public override bool Matches(string name) => Names.Contains(name.ToLowerInvariant()); }
    private sealed record ExtensionOf(string[] Extensions) : Part
    {
        public override bool Matches(string name) => SafeName(name) && Extensions.Contains(System.IO.Path.GetExtension(name).TrimStart('.').ToLowerInvariant());
    }
    /// The Vita mounts savedata0 by the TITLE_ID from param.sfo.
    private sealed record VitaTitle : Part
    {
        public override bool Matches(string name) => name.Length is >= 1 and <= 32 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    /// An iPhone app's bundle ID (com.example.game), the name touchHLE gives its save folder.
    private sealed record BundleId : Part
    {
        public override bool Matches(string name) => SafeName(name) && name.Length <= 155 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }

    /// A Switch save by its owner (SwitchSaves): "<program ID>-<type>-<index>".
    private sealed record SwitchKey : Part { public override bool Matches(string name) => SwitchSaves.IsKey(name); }

    private sealed record Rule(string Id, string Title, string Root, Part[] Path, bool SingleFile);

    public const string SwitchRoot = "Emulators/Ryujinx/bis/user/save";
    private const string N3dsRoot = "Saves/Azahar/sdmc/Nintendo 3DS";

    private static readonly Rule[] Rules =
    {
        new("ps2-card", "PS2 memory card", "System/pcsx2/memcards", new Part[] { new ExtensionOf(new[] { "ps2", "mcd", "bin" }) }, true),
        new("ps2-folder", "PS2 folder card", "System/pcsx2/memcards", new Part[] { new AnyName() }, false),
        new("psp", "PSP save", "Saves/PSP/SAVEDATA", new Part[] { new AnyName() }, false),
        new("vita", "Vita save", "Emulators/Vita3K/fs/ux0/user/00/savedata", new Part[] { new VitaTitle() }, false),
        new("wiiu", "Wii U save", "Emulators/Cemu/mlc01/usr/save", new Part[] { new OneOf(new[] { "00050000", "00050002", "0005000c", "0005000e" }), new Hex(8) }, false),
        new("gc-card", "GameCube memory card", "Saves/User/GC", new Part[] { new ExtensionOf(new[] { "raw", "gcp" }) }, true),
        new("gc-gci", "GameCube save", "Saves/User/GC", new Part[] { new AnyName(), new AnyName(), new ExtensionOf(new[] { "gci" }) }, true),
        new("wii", "Wii save", "Saves/User/Wii/title", new Part[] { new OneOf(new[] { "00010000", "00010001", "00010004", "00010005" }), new Hex(8), new Literal("data") }, false),
        // Dolphin keeps the characters game saves refer to in one shared NAND file.
        new("wii-miis", "Wii Mii characters", "Saves/User/Wii/shared2/menu/FaceLib", new Part[] { new Literal("RFL_DB.dat") }, true),
        // Matched by the game that owns them, not by their folder number, which each device hands out in its own order.
        new("switch", "Switch save", SwitchRoot, new Part[] { new SwitchKey() }, false),
        new("3ds-extdata", "Nintendo 3DS extra data", N3dsRoot,
            new Part[] { new Hex(32), new Hex(32), new Literal("extdata"), new Hex(8), new Hex(8) }, false),
        // touchHLE keeps each old iPhone game's whole sandbox (Documents, Library/Preferences…) by bundle ID.
        new("iphoneos-save", "iPhone OS save", "Emulators/touchHLE/Saves", new Part[] { new BundleId() }, false),
        new("3ds", "Nintendo 3DS save", N3dsRoot,
            new Part[] { new Hex(32), new Hex(32), new Literal("title"), new OneOf(new[] { "00040000", "00040002", "0004000e" }), new Hex(8), new Literal("data") }, false),
    };

    // MARK: Game slots

    /// A game rule: the core whose save folder holds it (by the game; null when the game doesn't use one), and the folder
    /// inside that ("Disks" for a computer's own copies of its disks).
    private sealed record GameRule(string Id, string Title, Func<Game?, string?> Core, string Inside, Part[] Path, bool SingleFile);

    private static Func<Game?, string?> Fixed(string core) => _ => core;

    private static readonly string[] C64Disks = { "d64", "d71", "d81", "g64", "x64" };

    private static readonly GameRule[] GameRules =
    {
        new("game-ps2-card", "PS2 memory card", Fixed("pcsx2_libretro"), "", new Part[] { new ExtensionOf(new[] { "ps2", "mcd", "bin" }) }, true),
        new("game-ps2-folder", "PS2 folder card", Fixed("pcsx2_libretro"), "", new Part[] { new AnyName() }, false),
        new("dc-vmu", "Dreamcast VMU", Fixed("flycast_libretro"), "", new Part[] { new ExtensionOf(new[] { "bin" }) }, true),
        new("saturn-save", "Saturn save", Fixed("mednafen_saturn_libretro"), "", new Part[] { new AnyName() }, true),
        new("segacd-save", "Sega CD save", Fixed("clownmdemu_libretro"), "", new Part[] { new ExtensionOf(new[] { "brm" }) }, true),
        new("ngp-save", "Neo Geo Pocket save", Fixed("mednafen_ngp_libretro"), "", new Part[] { new ExtensionOf(new[] { "flash" }) }, true),
        new("lynx-save", "Lynx save", game => game != null && CoreCatalog.CoreName(game) == "mednafen_lynx_libretro" ? "mednafen_lynx_libretro" : "handy_libretro",
            "", new Part[] { new ExtensionOf(new[] { "eeprom" }) }, true),
        new("neogeo-save", "Neo Geo save", Fixed("geolith_libretro"), "", new Part[] { new ExtensionOf(new[] { "nv", "srm", "mcr", "brm" }) }, true),
        new("pokemini-save", "Pokémon Mini save", Fixed("pokemini_libretro"), "", new Part[] { new ExtensionOf(new[] { "eep" }) }, true),
        // Home computers: blueMSX's cartridge SRAM, each game's own copies of its disks, PUAE's redirected floppy writes,
        // DOSBox Pure's save of the game's changed files.
        new("msx-save", "MSX save", Fixed("bluemsx_libretro"), "", new Part[] { new AnyName() }, true),
        new("c64-disk", "Commodore 64 disk", Fixed("vice_x64sc_libretro"), "Disks", new Part[] { new ExtensionOf(C64Disks) }, true),
        new("amiga-save", "Amiga disk save", Fixed("puae_libretro"), "", new Part[] { new ExtensionOf(new[] { "adf" }) }, true),
        new("dos-save", "DOS save", Fixed("dosbox_pure_libretro"), "", new Part[] { new ExtensionOf(new[] { "zip" }) }, true),
        // Game engines' own save files.
        new("scummvm-save", "ScummVM save", Fixed("scummvm_libretro"), "", new Part[] { new AnyName() }, true),
        new("doom-save", "Doom save", Fixed("prboom_libretro"), "", new Part[] { new AnyName(), new AnyName() }, true),
        new("quake-save", "Quake save", Fixed("tyrquake_libretro"), "", new Part[] { new AnyName(), new AnyName() }, true),
        new("wolf3d-save", "Wolfenstein 3D save", Fixed("ecwolf_libretro"), "", new Part[] { new AnyName() }, true),
        new("cavestory-save", "Cave Story save", Fixed("nxengine_libretro"), "", new Part[] { new AnyName() }, true),
        new("vic20-disk", "VIC-20 disk", Fixed("vice_xvic_libretro"), "Disks", new Part[] { new ExtensionOf(C64Disks) }, true),
        new("c128-disk", "Commodore 128 disk", Fixed("vice_x128_libretro"), "Disks", new Part[] { new ExtensionOf(C64Disks) }, true),
        new("plus4-disk", "Plus/4 disk", Fixed("vice_xplus4_libretro"), "Disks", new Part[] { new ExtensionOf(C64Disks) }, true),
        new("pet-disk", "PET disk", Fixed("vice_xpet_libretro"), "Disks", new Part[] { new ExtensionOf(new[] { "d64", "d80", "d82", "g64" }) }, true),
        new("cpc-disk", "Amstrad CPC disk", Fixed("cap32_libretro"), "Disks", new Part[] { new ExtensionOf(new[] { "dsk" }) }, true),
        new("appleii-disk", "Apple II disk", Fixed("applewin_libretro"), "Disks",
            new Part[] { new ExtensionOf(new[] { "dsk", "do", "po", "nib", "woz", "2mg", "2img", "hdv" }) }, true),
        new("atari8bit-disk", "Atari 8-bit disk", Fixed("atari800_libretro"), "Disks", new Part[] { new ExtensionOf(new[] { "atr", "xfd", "atx" }) }, true),
        new("atarist-disk", "Atari ST disk", Fixed("hatari_libretro"), "Disks", new Part[] { new ExtensionOf(new[] { "st", "msa", "dim", "stx" }) }, true),
        new("mac-disk", "Macintosh disk", Fixed("minivmac_libretro"), "Disks", new Part[] { new ExtensionOf(new[] { "dsk", "img", "hvf", "image" }) }, true),
        new("x1-disk", "Sharp X1 disk", Fixed("x1_libretro"), "Disks",
            new Part[] { new ExtensionOf(new[] { "d88", "88d", "2d", "2hd", "hdm", "xdf", "dup", "dx1" }) }, true),
        new("pc98-disk", "PC-98 disk", Fixed("np2kai_libretro"), "Disks",
            new Part[] { new ExtensionOf(new[] { "d88", "88d", "d98", "98d", "fdi", "xdf", "hdm", "dup", "2hd", "nfd", "fdd", "hdi", "nhd", "thd", "hdd" }) }, true),
        // The cores that write files of their own beside a game under fixed names (Vircon32's memory card, fake-08's cart
        // data, Uzebox EEPROM...): whichever of them plays the game.
        new("more-save", "Game save", game => game != null && CoreCatalog.CoreName(game) is string core && CoreCatalog.SaveFolderCores.Contains(core) ? core : null,
            "", new Part[] { new AnyName() }, true),
    };

    private static bool SafeName(string name) =>
        name.Length > 0 && name is not ("." or "..") && !name.StartsWith('.') && name.IndexOfAny(new[] { '/', '\\', ':', '\0' }) < 0;

    private static bool SafePath(string path) => path.Split('/').All(SafeName);

    private static bool Fits(Part[] path, string[] parts) =>
        parts.Length == path.Length + 1 && path.Select((part, i) => part.Matches(parts[i + 1])).All(ok => ok);

    private static (Rule Rule, string Relative)? Location(string slot)
    {
        var parts = slot.Split('/');
        var rule = Rules.FirstOrDefault(r => r.Id == parts[0]);
        if (rule == null || !Fits(rule.Path, parts)) return null;
        // Dolphin's clock and settings: written every time a GameCube game runs, never a save.
        if (rule.Id == "gc-card" && parts[1].Equals("SRAM.raw", StringComparison.OrdinalIgnoreCase)) return null;
        return (rule, string.Join('/', parts[1..]));
    }

    private static (GameRule Rule, string Relative)? GameLocation(string slot)
    {
        var parts = slot.Split('/');
        var rule = GameRules.FirstOrDefault(r => r.Id == parts[0]);
        return rule != null && Fits(rule.Path, parts) ? (rule, string.Join('/', parts[1..])) : null;
    }

    /// A console slot this PC keeps (others' slots of other kinds are left alone).
    public static bool Known(string slot) => Location(slot) != null;

    /// A slot of a game's own entry that this PC keeps (beside "battery" and states).
    public static bool KnownGameSlot(string slot) => GameLocation(slot) != null;

    /// Whether one of a game's own slots has a place here for this game (a "Game save" only for a game whose core keeps
    /// one): others are left alone, never taken for deleted.
    public static bool Applies(string slot, Game game) => GameLocation(slot) is { } at && GameRoot(at.Rule, game) != null;

    public static bool IsExtdata(string slot) => slot.StartsWith("3ds-extdata/", StringComparison.Ordinal);
    public const string Miis = "wii-miis/RFL_DB.dat";

    private static bool ExtdataFile(string path) => SafePath(path) && (path is "metadata" or "icon" || path.StartsWith("user/", StringComparison.Ordinal) || path.StartsWith("boss/", StringComparison.Ordinal));

    private static string Disk(string relative) =>
        System.IO.Path.Combine(AppPaths.Root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// Where a console slot is on this PC. A Switch save is the committed copy ("0") inside the folder of the game that
    /// owns it, which exists only once the game has saved here.
    public static string Place(string slot)
    {
        if (Location(slot) is not { } at) throw new SyncException("An unknown console save.");
        if (at.Rule.Id == "switch")
            return SwitchSaves.Folders(Disk(SwitchRoot)).TryGetValue(at.Relative, out var folder)
                ? System.IO.Path.Combine(folder, SwitchSaves.Committed)
                : throw new SyncException("Start this Switch game once on this PC, then sync again to bring its save over.");
        return Disk(at.Rule.Root + "/" + at.Relative);
    }

    private static string? GameRoot(GameRule rule, Game game) =>
        rule.Core(game) is string core
            ? System.IO.Path.Combine(CoreSaveFolders.Folder(core, game.Id), rule.Inside)
            : null;

    public static bool Valid(string slot, IReadOnlyDictionary<string, SyncBlob> files)
    {
        if (Location(slot) is { } at)
        {
            if (at.Rule.Id == "3ds-extdata") return files.Keys.All(ExtdataFile);
            return at.Rule.SingleFile ? files.Count == 0 || (files.Count == 1 && files.ContainsKey("save")) : files.Keys.All(SafePath);
        }
        if (GameLocation(slot) is { } game)
            return game.Rule.SingleFile ? files.Count == 0 || (files.Count == 1 && files.ContainsKey("save")) : files.Keys.All(SafePath);
        return false;
    }

    /// "Wii save · 524d4345", as the iPhone titles them.
    public static string Title(string slot)
    {
        string title, relative;
        if (Location(slot) is { } at) (title, relative) = (at.Rule.Title, at.Relative);
        else if (GameLocation(slot) is { } game) (title, relative) = (game.Rule.Title, game.Relative);
        else return slot;
        var parts = relative.Split('/');
        return title + " · " + (parts[^1] == "data" && parts.Length >= 2 ? parts[^2] : parts[^1]);
    }

    /// Every console save on this PC: slot → its files (`save` for one file; paths inside the folder for a folder).
    public static Dictionary<string, Dictionary<string, string>> Slots()
    {
        var slots = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var rule in Rules)
        {
            if (rule.Id == "switch")
            {
                foreach (var (key, folder) in SwitchSaves.Folders(Disk(SwitchRoot)))
                    if (Tree(System.IO.Path.Combine(folder, SwitchSaves.Committed)) is { } files) slots[rule.Id + "/" + key] = files;
                continue;
            }
            Walk(Disk(rule.Root), rule.Id, rule.Path, rule.SingleFile, slots, slot => Location(slot) != null);
        }
        return slots;
    }

    /// The game's own console slots on this PC (its VMUs, disks, an engine's saves).
    public static Dictionary<string, Dictionary<string, string>> GameSlots(Game game)
    {
        var slots = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var rule in GameRules)
            if (GameRoot(rule, game) is string root) Walk(root, rule.Id, rule.Path, rule.SingleFile, slots, slot => GameLocation(slot) != null);
        return slots;
    }

    private static void Walk(string top, string id, Part[] path, bool single, Dictionary<string, Dictionary<string, string>> slots, Func<string, bool> known)
    {
        void Into(string folder, int depth, string slot)
        {
            if (!Directory.Exists(folder) || new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            var last = depth + 1 == path.Length;
            var children = last && single ? Directory.EnumerateFiles(folder) : Directory.EnumerateDirectories(folder);
            foreach (var child in children)
            {
                var name = System.IO.Path.GetFileName(child);
                if (!path[depth].Matches(name)) continue;
                var inner = slot + "/" + name;
                if (!last) { Into(child, depth + 1, inner); continue; }
                if (!known(inner)) continue;
                if (single)
                {
                    if (!File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)) slots[inner] = new() { ["save"] = child };
                }
                else if (Tree(child, extdata: id == "3ds-extdata") is { } files) slots[inner] = files;
            }
        }
        Into(top, 0, id);
    }

    /// A save folder's files by their paths inside it; null when one can't be synced (a link, an odd name). 3DS extra
    /// data keeps only the archive's own four entries (user, boss, metadata, icon).
    private static Dictionary<string, string>? Tree(string folder, bool extdata = false)
    {
        if (!Directory.Exists(folder)) return null;
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var relative = System.IO.Path.GetRelativePath(folder, file).Replace(System.IO.Path.DirectorySeparatorChar, '/');
            // Hidden files and locks aren't part of a save (the iPhone skips them too).
            if (relative.Split('/').Any(p => p.StartsWith('.')) || relative.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) continue;
            if (extdata && !(relative is "metadata" or "icon" || relative.StartsWith("user/", StringComparison.Ordinal) || relative.StartsWith("boss/", StringComparison.Ordinal))) continue;
            if (!SafePath(relative) || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) return null;
            files[relative] = file;
        }
        return files;
    }

    /// Puts a downloaded save in place: a file replaced, a folder replaced whole, or removed when the save was deleted
    /// elsewhere. The previous one comes back if a step fails. A Switch save is never removed (sync doesn't delete
    /// Switch saves), and its working copy ("1") goes so the game next opens exactly what arrived. 3DS extra data keeps
    /// whatever the game put beside the archive's own entries.
    public static void Install(string slot, SaveRevision revision, string staged)
    {
        var at = Location(slot) ?? throw new SyncException("An unknown console save.");
        if (at.Rule.Id == "switch" && revision.Files.Count == 0) return;
        var target = Place(slot);
        if (at.Rule.Id == "switch")
        {
            Replace(target, true, revision.Date, staged, single: false);
            var working = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(target)!, SwitchSaves.Working);
            if (Directory.Exists(working)) Directory.Delete(working, recursive: true);
            return;
        }
        if (at.Rule.Id == "3ds-extdata")
        {
            if (revision.Files.Count > 0)
                foreach (var name in new[] { "user", "boss" }) Directory.CreateDirectory(System.IO.Path.Combine(staged, name));
            Directory.CreateDirectory(staged);
            if (Directory.Exists(target))
                foreach (var child in Directory.EnumerateFileSystemEntries(target))
                {
                    var name = System.IO.Path.GetFileName(child);
                    if (name is "user" or "boss" or "metadata" or "icon") continue;
                    CopyAll(child, System.IO.Path.Combine(staged, name));
                }
            var keep = Directory.EnumerateFileSystemEntries(staged).Any();
            Replace(target, keep, revision.Date, staged, single: false);
            return;
        }
        Replace(target, revision.Files.Count > 0, revision.Date, staged, at.Rule.SingleFile);
    }

    /// The same for one of a game's own slots, into the save folder of the core that plays it here.
    public static void InstallGame(string slot, Game game, SaveRevision revision, string staged)
    {
        var at = GameLocation(slot) ?? throw new SyncException("An unknown save.");
        var root = GameRoot(at.Rule, game) ?? throw new SyncException("This game doesn't keep that save here.");
        Replace(System.IO.Path.Combine(root, at.Relative.Replace('/', System.IO.Path.DirectorySeparatorChar)), revision.Files.Count > 0, revision.Date, staged, at.Rule.SingleFile);
    }

    private static void Replace(string target, bool present, DateTime date, string staged, bool single)
    {
        var aside = target + ".sync-previous";
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        Remove(aside);
        var had = File.Exists(target) || Directory.Exists(target);
        if (had) Move(target, aside);
        try
        {
            if (present)
            {
                var source = single ? System.IO.Path.Combine(staged, "save") : staged;
                if (single) File.SetLastWriteTimeUtc(source, date);
                Move(source, target);
            }
        }
        catch
        {
            Remove(target);
            if (had) Move(aside, target);
            throw;
        }
        try { Remove(aside); } catch (IOException error) { Log.Write("sync: " + error.Message); }
    }

    private static void CopyAll(string from, string to)
    {
        if (File.Exists(from)) { File.Copy(from, to, overwrite: true); return; }
        Directory.CreateDirectory(to);
        foreach (var child in Directory.EnumerateFileSystemEntries(from)) CopyAll(child, System.IO.Path.Combine(to, System.IO.Path.GetFileName(child)));
    }

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    private static void Remove(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else if (File.Exists(path)) File.Delete(path);
    }
}

/// Switch saves for Cloud Sync (the iPhone's SwitchSaves.swift). Ryujinx keeps each save in bis\user\save\<16-digit
/// number>, numbered on each device in the order games first create them, so the same number is a different game on
/// another device. Every save folder records its owner in ExtraData0 (LibHac's SaveDataAttribute: program ID, user ID,
/// static save ID, type, rank, index): sync names a save "<program ID>-<type>-<index>" and finds the local folder with
/// the same owner. Inside a folder "0" is the committed save and "1" the working copy the game writes to.
public static class SwitchSaves
{
    public const string Committed = "0";
    public const string Working = "1";

    /// The game's own save (Account) and saves shared by all users (Device).
    private static readonly byte[] SyncedTypes = { 1, 3 };

    public static bool IsKey(string name)
    {
        var parts = name.Split('-');
        return parts.Length == 3 && parts[0].Length == 16 && parts[0].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
            && byte.TryParse(parts[1], out var type) && SyncedTypes.Contains(type) && type.ToString() == parts[1]
            && ushort.TryParse(parts[2], out var index) && index.ToString() == parts[2];
    }

    /// A save folder's owner key from ExtraData0 (the committed copy's), or ExtraData1; null for a system save.
    public static string? Owner(string folder)
    {
        foreach (var name in new[] { "ExtraData0", "ExtraData1" })
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) continue;
            var data = new byte[0x40];
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                if (stream.ReadAtLeast(data, 0x40, throwOnEndOfStream: false) < 0x40) continue;
            var program = BitConverter.ToUInt64(data, 0);
            var type = data[0x20];
            var index = BitConverter.ToUInt16(data, 0x22);
            if (program == 0 || !SyncedTypes.Contains(type)) return null;
            return $"{program:x16}-{type}-{index}";
        }
        return null;
    }

    /// Every syncable save here, by key. Two folders with one owner (two users' saves of a game): the one changed last.
    public static Dictionary<string, string> Folders(string root)
    {
        var found = new Dictionary<string, (string Folder, DateTime Date)>(StringComparer.Ordinal);
        if (!Directory.Exists(root)) return new();
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var info = new DirectoryInfo(folder);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Name.StartsWith('.')) continue;
            string? owner;
            try { owner = Owner(folder); } catch (IOException) { continue; }
            if (owner == null) continue;
            var data = new DirectoryInfo(Path.Combine(folder, Committed));
            if (!data.Exists || data.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var date = data.LastWriteTimeUtc;
            if (found.TryGetValue(owner, out var existing) && existing.Date >= date) continue;
            found[owner] = (folder, date);
        }
        return found.ToDictionary(p => p.Key, p => p.Value.Folder, StringComparer.Ordinal);
    }
}
