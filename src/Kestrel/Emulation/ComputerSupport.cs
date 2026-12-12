using Kestrel.Models;

namespace Kestrel.Emulation;

/// What the home computer cores need around them (the iPhone's ComputerSupport.swift, ComputerSupport2.swift and the
/// computers of ExtrasBatch.swift): the folder each core reads its ROMs from, the core options Kestrel Lab starts them
/// with that follow the game file, the player's own ROMs a game still needs, the disk a game boots from, and the ports
/// their keyboards sit on. The options every game of a core starts with are in CoreOptions.
///
/// Kestrel Lab ships no system ROM of these machines. MSX cartridges boot on C-BIOS (free, built from blueMSX's source
/// with the core), Amiga games on AROS (built into PUAE); DOSBox Pure, Fuse, Caprice32, 81 and Atari800 (Altirra's OS)
/// need none. Everything else is the player's own, added in Settings › System files (SystemFiles.cs installs each file
/// under the name and in the folder listed here).
public static class Computers
{
    private static string SystemRoot => AppPaths.SystemFiles;

    // MARK: Folders

    /// Cores that get a folder of their own as their system directory: blueMSX reads its machines and databases there,
    /// Atari800 scans the whole folder for ROMs by checksum, Hatari reads tos.img and writes a temporary state file
    /// there, and Mini vMac keeps its ROM there. The others read the shared System folder (VICE from vice\<machine>,
    /// AppleWin from applewin, X Millennium from xmil, Neko Project II Kai from np2kai, b2 from b2, and so on).
    public static string? SystemFolder(string core) => core switch
    {
        "bluemsx_libretro" => Path.Combine(SystemRoot, "bluemsx"),
        "atari800_libretro" => Path.Combine(SystemRoot, "atari800"),
        "hatari_libretro" => Path.Combine(SystemRoot, "hatari"),
        "minivmac_libretro" => Path.Combine(SystemRoot, "minivmac"),
        _ => null,
    };

    /// The home computer cores of this build (each game keeps its saves, disk copies and the core's own files in a
    /// folder of its own, Saves\<core>\<game>, as the iPhone's MemoryCards\<computer>\<game>).
    public static readonly HashSet<string> Cores = new()
    {
        "bluemsx_libretro", "vice_x64sc_libretro", "puae_libretro", "dosbox_pure_libretro",
        "fuse_libretro", "cap32_libretro", "atari800_libretro", "hatari_libretro", "vice_xvic_libretro", "vice_x128_libretro",
        "vice_xplus4_libretro", "vice_xpet_libretro", "81_libretro", "minivmac_libretro", "x1_libretro", "np2kai_libretro",
        "applewin_libretro",
        "geartowns_libretro", "b2_libretro", "x16emu_libretro", "m2000_libretro", "bk_libretro", "ep128emu_core_libretro", "virtualxt_libretro",
    };

    // MARK: The player's own ROMs

    /// When a ROM is needed: for every game, only for disks, or never (it improves or widens what runs).
    public enum Need { Always, Disks, Optional }

    /// One ROM file a core opens by name (Computers.ROM): its folder under System, the name, and the machine models
    /// (the core option's values) it is needed for; none means every model. "" is the model when the player chose none.
    public sealed record Rom(string Folder, string File, string Title, Need When = Need.Always, string[]? Models = null)
    {
        public string FullPath => Path.Combine(SystemRoot, Folder, File);
    }

    private const string Drives = @"vice\DRIVES";
    private static readonly Rom Drive1541II = new(Drives, "dos1541ii-251968-03.bin", "1541-II drive", Need.Disks);
    private static readonly Rom Drive1541 = new(Drives, "dos1541-325302-01+901229-05.bin", "1541 drive", Need.Optional);

    /// The C64's ROMs: the KERNAL, BASIC and character ROM for every game, and the 1541-II drive VICE emulates for
    /// disks (a plain 1541 ROM is installed under that name too, SystemFiles.InstallRom).
    private static readonly Rom[] C64Roms =
    {
        new(@"vice\C64", "kernal-901227-03.bin", "KERNAL"), new(@"vice\C64", "basic-901226-01.bin", "BASIC"),
        new(@"vice\C64", "chargen-901225-01.bin", "Character ROM"), Drive1541II, Drive1541,
    };

    /// Every ROM of the player's own each computer's core can use (Computers.roms and extrasROMs).
    public static Rom[] Roms(GameSystem system)
    {
        string[] enhanced = { "", "Apple //e (enhanced)" };
        string[] bk0010 = { "", "BK-0010", "BK-0010.01", "BK-0010.01 + FDD" };
        string[] bk0011 = { "BK-0011M + FDD" };
        return system switch
        {
            GameSystem.c64 => C64Roms,
            GameSystem.vic20 => new Rom[]
            {
                new(@"vice\VIC20", "kernal.901486-07.bin", "KERNAL"), new(@"vice\VIC20", "basic-901486-01.bin", "BASIC"),
                new(@"vice\VIC20", "chargen-901460-03.bin", "Character ROM"), Drive1541II, Drive1541,
            },
            GameSystem.c128 => new Rom[]
            {
                new(@"vice\C128", "kernal-318020-05.bin", "KERNAL"), new(@"vice\C128", "basiclo-318018-04.bin", "BASIC (low)"),
                new(@"vice\C128", "basichi-318019-04.bin", "BASIC (high)"), new(@"vice\C128", "chargen-390059-01.bin", "Character ROM"),
                new(@"vice\C128", "basic-901226-01.bin", "C64 BASIC"), new(@"vice\C128", "kernal-901227-03.bin", "C64 KERNAL"),
                new(Drives, "dos1571-310654-05.bin", "1571 drive", Need.Disks),
            },
            GameSystem.plus4 => new Rom[]
            {
                new(@"vice\PLUS4", "kernal-318004-05.bin", "KERNAL"), new(@"vice\PLUS4", "basic-318006-01.bin", "BASIC"),
                new(@"vice\PLUS4", "3plus1-317053-01.bin", "3-plus-1 (low)"), new(@"vice\PLUS4", "3plus1-317054-01.bin", "3-plus-1 (high)"),
                Drive1541II, Drive1541,
            },
            GameSystem.pet => new Rom[]
            {
                new(@"vice\PET", "kernal-4.901465-22.bin", "KERNAL 4"), new(@"vice\PET", "basic-4.901465-23-20-21.bin", "BASIC 4"),
                new(@"vice\PET", "edit-4-80-b-50Hz.901474-04_.bin", "Editor (8032)"), new(@"vice\PET", "characters-2.901447-10.bin", "Character ROM"),
                new(Drives, "dos2031-901484-03+05.bin", "2031 drive", Need.Disks),
            },
            // Only the Pentagon's ROMs and TR-DOS, for .trd and .scl disks; every Amstrad-era model is built into Fuse.
            GameSystem.zxSpectrum => new Rom[]
            {
                new("", "128p-0.rom", "Pentagon 128 ROM 0", Need.Optional), new("", "128p-1.rom", "Pentagon 128 ROM 1", Need.Optional),
                new("", "trdos.rom", "TR-DOS", Need.Optional),
            },
            GameSystem.atari8bit => new Rom[]
            {
                new("atari800", "ATARIXL.ROM", "XL/XE OS", Need.Optional), new("atari800", "ATARIOSB.ROM", "400/800 OS B", Need.Optional),
                new("atari800", "ATARIBAS.ROM", "BASIC", Need.Optional),
            },
            GameSystem.atariST => new Rom[] { new("hatari", "tos-own.img", "TOS", Need.Optional) },
            GameSystem.mac => new Rom[] { new("minivmac", "MacII.ROM", "Macintosh II ROM") },
            GameSystem.x1 => new Rom[] { new("xmil", "IPLROM.X1", "IPL ROM") },
            // Recommended, not needed: Neko Project II Kai simulates the BIOS, but text needs the font.
            GameSystem.pc98 => new Rom[]
            {
                new("np2kai", "font.rom", "Font", Need.Optional), new("np2kai", "bios.rom", "BIOS", Need.Optional),
                new("np2kai", "itf.rom", "ITF", Need.Optional), new("np2kai", "sound.rom", "Sound BIOS", Need.Optional),
            },
            GameSystem.appleII => new Rom[]
            {
                new("applewin", "Apple2e_Enhanced.rom", "Apple IIe Enhanced ROM", Models: enhanced),
                new("applewin", "Apple2e_Enhanced_Video.rom", "Apple IIe Enhanced video ROM", Models: enhanced),
                new("applewin", "DISK2.rom", "Disk II controller", Need.Disks),
                new("applewin", "Apple2e.rom", "Apple IIe ROM", Models: new[] { "Apple //e (original)" }),
                new("applewin", "Apple2_Plus.rom", "Apple II Plus ROM", Models: new[] { "Apple II Plus" }),
                new("applewin", "Apple2_Video.rom", "Apple II video ROM", Models: new[] { "Apple II Plus" }),
            },
            GameSystem.fmTowns => new Rom[]
            {
                new("geartowns", "FMT_SYS.ROM", "System ROM"), new("geartowns", "FMT_DOS.ROM", "DOS ROM"),
                new("geartowns", "FMT_FNT.ROM", "Font ROM"), new("geartowns", "FMT_DIC.ROM", "Dictionary ROM"),
                new("geartowns", "FMT_F20.ROM", "20-dot font ROM", Need.Optional),
            },
            // The Model B with Acorn's 1770 disc interface, b2's default machine. The other models' ROMs are optional.
            GameSystem.bbcMicro => new Rom[]
            {
                new("b2", "os12.rom", "MOS 1.20"), new("b2", "basic2.rom", "BASIC II"), new("b2", "dfs226.rom", "Acorn 1770 DFS"),
                new("b2", "bpmos.rom", "B+ MOS", Need.Optional),
                new("b2", "mos320.rom", "Master MOS 3.20", Need.Optional, new[] { "Master 128 (MOS 3.20)" }),
            },
            GameSystem.commanderX16 => new Rom[] { new("x16", "rom.bin", "KERNAL ROM (rom.bin)") },
            GameSystem.p2000t => new Rom[] { new("m2000", "P2000ROM.bin", "Monitor ROM"), new("m2000", "BASIC.bin", "BASIC cartridge") },
            // bk-emulator's names. The BK-0010 starts on its monitor with FOCAL, the BK-0010.01 with BASIC; the disk
            // models need the disk controller's ROM, and the BK-0011M its own four.
            GameSystem.bk => new Rom[]
            {
                new("bk", "MONIT10.ROM", "Monitor", Models: bk0010),
                new("bk", "FOCAL10.ROM", "FOCAL", Models: new[] { "", "BK-0010" }),
                new("bk", "BASIC10.ROM", "BASIC", Models: new[] { "BK-0010.01" }),
                new("bk", "DISK_327.ROM", "Disk controller", Models: new[] { "BK-0010.01 + FDD", "BK-0011M + FDD" }),
                new("bk", "B11M_BOS.ROM", "BK-0011M BOS", Models: bk0011), new("bk", "B11M_EXT.ROM", "BK-0011M extension", Models: bk0011),
                new("bk", "BAS11M_0.ROM", "BK-0011M BASIC 0", Models: bk0011), new("bk", "BAS11M_1.ROM", "BK-0011M BASIC 1", Models: bk0011),
            },
            GameSystem.enterprise => new Rom[]
            {
                new(@"ep128emu\roms", "exos21.rom", "EXOS 2.1"), new(@"ep128emu\roms", "basic21.rom", "IS-BASIC 2.1"),
                new(@"ep128emu\roms", "exdos13.rom", "EXDOS 1.3", Need.Disks),
            },
            _ => Array.Empty<Rom>(),
        };
    }

    /// The core option that picks the machine, for the computers where a game can need a particular one
    /// (Computers.modelChoices): the player chooses it in the game's core options.
    public static string? ModelKey(GameSystem system) => system switch
    {
        GameSystem.zxSpectrum => "fuse_machine",
        GameSystem.amstradCPC => "cap32_model",
        GameSystem.atari8bit => "atari800_system",
        GameSystem.atariST => "hatari_machinetype",
        GameSystem.appleII => "applewin_machine",
        GameSystem.bk => "bk_model",
        _ => null,
    };

    /// The model a game starts on: the player's choice in its core options, otherwise "" (the default).
    public static string Model(GameSystem system, IReadOnlyDictionary<string, string> options) =>
        ModelKey(system) is string key && options.TryGetValue(key, out var chosen) ? chosen : "";

    /// The ROMs still missing before this game can start, for the model chosen. Empty when it can.
    public static List<Rom> MissingRoms(GameSystem system, string file, string model)
    {
        if (system == GameSystem.c64) return MissingC64Roms(file);
        var disk = IsDiskGame(file, system);
        return Roms(system).Where(rom => (rom.When == Need.Always || rom.When == Need.Disks && disk)
                                         && (rom.Models == null || rom.Models.Contains(model))
                                         && !File.Exists(rom.FullPath)).ToList();
    }

    /// KERNAL, BASIC and character ROM always, the 1541-II drive ROM for disk games (Computers.missingC64ROMs).
    private static List<Rom> MissingC64Roms(string file)
    {
        var needed = C64Roms.Take(3).ToList();
        var ext = Extension(file);
        if (C64DiskExtensions.Contains(ext) || ext == "m3u") needed.Add(Drive1541II);
        return needed.Where(rom => !File.Exists(rom.FullPath)).ToList();
    }

    // MARK: MSX

    private static readonly string[] MsxBiosNames = { "MSX2P.rom", "MSX2PEXT.rom", "PANASONICDISK.rom" };

    /// The MSX2+ BIOS, its extension and the disk ROM, all three: disks and tapes need them; cartridges run on C-BIOS.
    private static bool HasMsxBios =>
        MsxBiosNames.All(name => File.Exists(Path.Combine(SystemRoot, "bluemsx", "Machines", "Shared Roms", name)));

    // MARK: Amiga

    private static readonly string[] KickstartFiles = { "kick34005.A500", "kick40068.A1200", "kick37175.A500", "kick40063.A600" };

    private static HashSet<string> InstalledKickstarts =>
        KickstartFiles.Where(name => File.Exists(Path.Combine(SystemRoot, name))).ToHashSet();

    /// Games that boot from a hard disk (WHDLoad archives and hard disk images) rather than a floppy.
    private static bool AmigaBootsFromHardDisk(string file) => Extension(file) is "lha" or "hdf" or "hdz";

    // MARK: Disks

    public static readonly HashSet<string> C64DiskExtensions = new()
    {
        "d64", "d71", "d81", "g64", "x64", "g41", "d6z", "d7z", "d8z", "g6z", "g4z", "x6z", "nib", "nbz", "d80", "d82", "d2m", "d4m",
    };

    /// Games on disks, which need a drive's ROM and get a copy of their disks to write to (Computers.isDiskGame).
    public static bool IsDiskGame(string file, GameSystem system)
    {
        var ext = Extension(file);
        if (ext == "m3u" && PlaylistEntries(file).FirstOrDefault() is string first) return IsDiskGame(first, system);
        return system switch
        {
            GameSystem.vic20 or GameSystem.c128 or GameSystem.plus4 or GameSystem.pet => C64DiskExtensions.Contains(ext),
            GameSystem.appleII => ext is "dsk" or "do" or "po" or "nib" or "woz" or "2mg" or "2img" or "gz",
            _ => false,
        };
    }

    /// Disk images each core writes into the file it was given: the game plays its own copy, kept in its save folder
    /// (Computers.writtenDisks and extrasWrittenDisks). PUAE redirects its writes itself (puae_floppy_write_redirect).
    private static HashSet<string>? WrittenDisks(string core) => core switch
    {
        "vice_x64sc_libretro" or "vice_xvic_libretro" or "vice_x128_libretro" or "vice_xplus4_libretro" or "vice_xpet_libretro" => C64DiskExtensions,
        "hatari_libretro" => new() { "st", "msa", "dim", "stx" },
        "atari800_libretro" => new() { "atr", "xfd", "atx" },
        "minivmac_libretro" => new() { "dsk", "img", "hvf", "image" },
        "x1_libretro" => new() { "d88", "88d", "2d", "2hd", "hdm", "xdf", "dup", "dx1" },
        "np2kai_libretro" => new() { "d88", "88d", "d98", "98d", "fdi", "xdf", "hdm", "dup", "2hd", "nfd", "fdd", "hdi", "nhd", "thd", "hdd" },
        "cap32_libretro" => new() { "dsk" },
        "applewin_libretro" => new() { "dsk", "do", "po", "nib", "woz", "2mg", "2img", "hdv" },
        "x16emu_libretro" or "virtualxt_libretro" => new() { "img" },
        "b2_libretro" => new() { "ssd", "dsd" },
        "ep128emu_core_libretro" => new() { "img", "dsk" },
        "geartowns_libretro" => new() { "d77", "d88", "hdm", "xdf", "img", "mfm", "hdd", "h0", "h1" },
        _ => null,
    };

    /// The file the core opens: for a core that writes to its disks, the game's own copy of them in its save folder
    /// (copied on its first start, kept after), so the player's file stays as it was. Otherwise the file itself
    /// (Computers.launchFile and workingCopy).
    public static string LaunchFile(string core, string file, string saveFolder)
    {
        if (WrittenDisks(core) is not { } disks || Directory.Exists(file)) return file;
        var ext = Extension(file);
        var copies = Path.Combine(saveFolder, "Disks");
        try
        {
            if (disks.Contains(ext))
            {
                var copy = Path.Combine(copies, Path.GetFileName(file));
                if (!File.Exists(copy))
                {
                    Directory.CreateDirectory(copies);
                    File.Copy(file, copy);
                }
                return copy;
            }
            if (ext == "m3u")
            {
                var images = PlaylistEntries(file);
                if (images.Count == 0 || !images.All(image => disks.Contains(Extension(image)) && File.Exists(image))) return file;
                Directory.CreateDirectory(copies);
                foreach (var image in images)
                {
                    var copy = Path.Combine(copies, Path.GetFileName(image));
                    if (!File.Exists(copy)) File.Copy(image, copy);
                }
                // The playlist names the disks by file name, which the copies keep.
                var list = Path.Combine(copies, Path.GetFileName(file));
                File.WriteAllText(list, string.Join("\n", images.Select(image => Path.GetFileName(image))) + "\n");
                return list;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write($"couldn't copy the disk {Path.GetFileName(file)}: {error.Message}");
        }
        return file;
    }

    /// The files an .m3u playlist names, as full paths beside it (comments and blank lines skipped).
    public static List<string> PlaylistEntries(string playlist)
    {
        try
        {
            var folder = Path.GetDirectoryName(playlist) ?? "";
            return File.ReadAllLines(playlist).Select(line => line.Trim().TrimStart('﻿'))
                .Where(line => line.Length > 0 && !line.StartsWith('#'))
                .Select(line => Path.GetFullPath(Path.Combine(folder, line))).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { return new List<string>(); }
    }

    // MARK: Before a game starts

    /// Sets up what a core reads at start (Computers.prepareSecondSet): the Atari ST's TOS as tos.img (the player's
    /// own), and the C64 BASIC and KERNAL a C128 shares with the C64 when the player added them for the C64.
    public static void Prepare(string core)
    {
        try
        {
            switch (core)
            {
                case "hatari_libretro":
                {
                    var folder = AppPaths.Ensure(Path.Combine(SystemRoot, "hatari"));
                    var own = Path.Combine(folder, "tos-own.img");
                    var target = Path.Combine(folder, "tos.img");
                    if (!File.Exists(own)) return;
                    var data = File.ReadAllBytes(own);
                    if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(data)) AtomicFile.Write(target, data);
                    break;
                }
                case "vice_x128_libretro":
                    foreach (var name in new[] { "basic-901226-01.bin", "kernal-901227-03.bin" })
                    {
                        var target = Path.Combine(SystemRoot, "vice", "C128", name);
                        var c64 = Path.Combine(SystemRoot, "vice", "C64", name);
                        if (File.Exists(target) || !File.Exists(c64) || new FileInfo(c64).Length != 8192) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(c64, target);
                    }
                    break;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write($"{core}: {error.Message}");
        }
    }

    // MARK: Core options

    /// Options that follow the game file and the player's own system files (Computers.optionDefaults(for:file:) and
    /// secondSetOptionDefaults(for:file:)). They sit under the game's own options; the options every game of a core
    /// starts with are CoreOptions.Defaults.
    public static Dictionary<string, string> FileOptions(GameSystem system, string core, string file)
    {
        var ext = Extension(file);
        switch (core)
        {
            case "geolith_libretro": return NeoGeoBios.Options(system);
            case "puae_libretro" when system == GameSystem.cd32:
                // A CD32 disc starts on a CD32 (PUAE's preset: Kickstart 3.1 with its extended ROM, the CD32 pad), never
                // AROS, which can't run CD32 games.
                return new() { ["puae_model"] = "CD32", ["puae_model_cd"] = "CD32", ["puae_kickstart"] = "auto" };
            case "puae_libretro":
            {
                // The model PUAE picks for the file wants a Kickstart; with none, AROS (built in). When the player has only
                // the other machine's Kickstart, the machine follows it rather than falling back to AROS.
                var installed = InstalledKickstarts;
                var hardDisk = AmigaBootsFromHardDisk(file);
                if (installed.Contains(hardDisk ? "kick40068.A1200" : "kick34005.A500")) return new();
                if (!hardDisk && installed.Contains("kick40068.A1200")) return new() { ["puae_model"] = "A1200" };
                if (hardDisk && installed.Contains("kick34005.A500")) return new() { ["puae_model"] = "A500" };
                return new() { ["puae_kickstart"] = "aros" };
            }
            // A Spectrum disk needs the model with its drive: the +3 for .dsk, the Pentagon for TR-DOS.
            case "fuse_libretro" when ext == "dsk": return new() { ["fuse_machine"] = "Spectrum +3" };
            case "fuse_libretro" when ext is "trd" or "scl": return new() { ["fuse_machine"] = "Pentagon 128K" };
            // A CPC cartridge needs the CPC Plus.
            case "cap32_libretro" when ext == "cpr": return new() { ["cap32_model"] = "6128+" };
            default: return new();
        }
    }

    // MARK: Load problems

    /// Why a computer game can't start, when it is something the player can fix: said before the core starts
    /// (Computers.loadProblem, secondSetLoadProblem). `options` are the game's own core options (for the model chosen).
    public static string? LoadProblem(GameSystem system, string core, string file, IReadOnlyDictionary<string, string> options)
    {
        var ext = Extension(file);
        switch (core)
        {
            case "bluemsx_libretro" when ext is "dsk" or "cas" or "m3u" && !HasMsxBios:
                return "MSX disks and tapes need an MSX2+ BIOS from your own computer (MSX2P.rom, MSX2PEXT.rom and PANASONICDISK.rom). Add them in Settings › System files. Cartridges run without them.";
            case "puae_libretro" when ext == "ipf":
                return "This build can't open IPF disk images. Use an ADF copy of the disk instead.";
            case "hatari_libretro" when ext == "ipf":
                return "This build can't open IPF disk images. Use an ST or MSA copy of the disk instead.";
            case "hatari_libretro" when !File.Exists(Path.Combine(SystemRoot, "hatari", "tos-own.img")) && !File.Exists(Path.Combine(SystemRoot, "hatari", "tos.img")):
                // The iPhone starts these on EmuTOS; this build doesn't include it yet.
                return "Atari ST games need a TOS: this build of Kestrel Lab doesn't include EmuTOS yet. Add a TOS from your own ST in Settings › System files.";
        }
        var model = Model(system, options);
        if (core == "fuse_libretro" && (ext is "trd" or "scl" || model == "Pentagon 128K")
            && Roms(GameSystem.zxSpectrum).Any(rom => !File.Exists(rom.FullPath)))
            return "TR-DOS disks run on the Pentagon 128, whose ROMs aren't included: add 128p-0.rom, 128p-1.rom and trdos.rom in Settings › System files.";
        var missing = MissingRoms(system, file, model);
        if (missing.Count == 0) return null;
        return $"Add your {system.Name()} ROMs in Settings › System files to play this game. Still missing: {string.Join(", ", missing.Select(rom => rom.Title))}.";
    }

    // MARK: Controller ports

    /// The libretro device of each port these cores take where it isn't the plain joypad, and the ports past the
    /// players' that hold the keyboard (Computers.portDevice and keyboardPorts): Fuse's Kempston joystick, the second
    /// player's Sinclair keys and its keyboard on port 3; 81's joystick and its keyboard on port 2. Plugged in after
    /// the game loads (81 forgets its devices then).
    public static (uint Port, uint Device)[] PortDevices(string core) => core switch
    {
        "fuse_libretro" => new[] { (0u, 0x201u), (1u, 0x401u), (2u, 0x103u) },
        "81_libretro" => new[] { (0u, 0x101u), (1u, 0x103u) },
        _ => Array.Empty<(uint, uint)>(),
    };

    private static string Extension(string file) => Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
}
