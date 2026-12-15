namespace Kestrel.Models;

/// Which console a file belongs to: by its extension (the iOS app's RomIdentifier), and by the disc header when the
/// extension is shared. .iso, .rvz and .wia are read the way the iOS importer reads them (Texel/Import/RomIdentifier.swift
/// sniffDisc and sniffWIA), plus PlayStation 1, Sega CD and Saturn discs, which name themselves too. A disc that names
/// no console (a Windows or Linux installer, a backup) is not a game and is left out.
/// A .zip or .7z holding a cartridge game counts as that game (Archives); one holding a DOS program is a DOS game. The
/// later batches (second batch, computers, third and extras batches, engines) follow RomIdentifier.swift's classify:
/// their own extensions in the table, shared ones (.rom, .tap, .dsk, .img...) told apart by their headers. Still to
/// come: .elf, MAME and NAOMI sets by name (the iPhone's ArcadeSets and NaomiSets read MAME's own game lists). Engine
/// games kept as folders are found by the file their engine opens (EngineLaunchFile).
public static class RomIdentifier
{
    private static readonly Dictionary<string, GameSystem> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nes"] = GameSystem.nes, ["fds"] = GameSystem.nes, ["unf"] = GameSystem.nes, ["unif"] = GameSystem.nes,
        ["sfc"] = GameSystem.snes, ["smc"] = GameSystem.snes, ["fig"] = GameSystem.snes, ["swc"] = GameSystem.snes, ["bs"] = GameSystem.snes,
        ["n64"] = GameSystem.n64, ["z64"] = GameSystem.n64, ["v64"] = GameSystem.n64,
        ["gb"] = GameSystem.gb, ["sgb"] = GameSystem.gb,
        ["gbc"] = GameSystem.gbc,
        ["gba"] = GameSystem.gba,
        ["nds"] = GameSystem.nds, ["dsi"] = GameSystem.nds, ["ids"] = GameSystem.nds,
        ["gen"] = GameSystem.genesis, ["smd"] = GameSystem.genesis,
        ["sms"] = GameSystem.masterSystem,
        ["gg"] = GameSystem.gameGear,
        ["sg"] = GameSystem.sg1000, ["mv"] = GameSystem.sg1000,
        ["pce"] = GameSystem.pcEngine,
        ["a26"] = GameSystem.atari2600,
        ["lnx"] = GameSystem.lynx, ["lyx"] = GameSystem.lynx,
        ["ngp"] = GameSystem.ngp, ["ngc"] = GameSystem.ngp, ["ngpc"] = GameSystem.ngp, ["npc"] = GameSystem.ngp,
        ["ws"] = GameSystem.wonderSwan, ["wsc"] = GameSystem.wonderSwan, ["pc2"] = GameSystem.wonderSwan,
        ["vb"] = GameSystem.virtualBoy, ["vboy"] = GameSystem.virtualBoy,
        ["j64"] = GameSystem.jaguar, ["jag"] = GameSystem.jaguar, ["abs"] = GameSystem.jaguar, ["cof"] = GameSystem.jaguar,
        ["neo"] = GameSystem.neoGeo,
        ["3ds"] = GameSystem.n3ds, ["3dsx"] = GameSystem.n3ds, ["z3dsx"] = GameSystem.n3ds, ["cci"] = GameSystem.n3ds, ["zcci"] = GameSystem.n3ds,
        ["cxi"] = GameSystem.n3ds, ["zcxi"] = GameSystem.n3ds, ["cia"] = GameSystem.n3ds, ["axf"] = GameSystem.n3ds, ["bcci"] = GameSystem.n3ds, ["bcxi"] = GameSystem.n3ds,
        ["gcm"] = GameSystem.gamecube, ["gcz"] = GameSystem.gamecube, ["tgc"] = GameSystem.gamecube,
        ["wbfs"] = GameSystem.wii,
        ["cdi"] = GameSystem.dreamcast, ["gdi"] = GameSystem.dreamcast,
        ["wud"] = GameSystem.wiiu, ["wux"] = GameSystem.wiiu, ["wua"] = GameSystem.wiiu, ["rpx"] = GameSystem.wiiu, ["tmd"] = GameSystem.wiiu,
        ["nsp"] = GameSystem.nintendoSwitch, ["nro"] = GameSystem.nintendoSwitch, ["xci"] = GameSystem.nintendoSwitch,
        // Compressed packages (CompressedPackages): unpacked for Ryujinx when played, opened as they are by Lichii.
        ["nsz"] = GameSystem.nintendoSwitch, ["xcz"] = GameSystem.nintendoSwitch,
        // NUP ("NX Package"): a Switch 2 game with its updates and DLC in one file, which Lichii opens.
        ["nup"] = GameSystem.nintendoSwitch2,
        // VPK: a PS Vita game (a zip with sce_sys/param.sfo), which Vita3K installs the first time it starts.
        ["vpk"] = GameSystem.vita,
        ["cbn"] = GameSystem.ps1, ["pbp"] = GameSystem.ps1,
        ["cso"] = GameSystem.psp,
        ["wad"] = GameSystem.wii,
        // The second batch. Their cores also open .bin and .rom, which other consoles share (SniffBin, SniffRom).
        ["a78"] = GameSystem.atari7800, ["cdf"] = GameSystem.atari7800, ["a52"] = GameSystem.atari5200,
        // ADAM data packs (.ddp) run on Gearcoleco's ColecoVision with the ADAM.
        ["col"] = GameSystem.colecoVision, ["cv"] = GameSystem.colecoVision, ["ddp"] = GameSystem.colecoVision,
        ["int"] = GameSystem.intellivision, ["min"] = GameSystem.pokemonMini,
        // The third and fourth batches' own extensions. Their .bin, .rom and disc images are shared with other systems.
        ["sgx"] = GameSystem.superGrafx, ["vec"] = GameSystem.vectrex, ["mgw"] = GameSystem.gameAndWatch, ["chf"] = GameSystem.channelF,
        ["sv"] = GameSystem.supervision, ["duck"] = GameSystem.megaDuck, ["cart"] = GameSystem.superCassetteVision,
        ["p8"] = GameSystem.pico8, ["tic"] = GameSystem.tic80, ["wasm"] = GameSystem.wasm4, ["nx"] = GameSystem.lowResNX,
        ["hex"] = GameSystem.arduboy, ["arduboy"] = GameSystem.arduboy, ["uze"] = GameSystem.uzebox, ["v32"] = GameSystem.vircon32,
        ["lutro"] = GameSystem.lutro, ["love"] = GameSystem.lutro, ["ch8"] = GameSystem.chip8, ["sc8"] = GameSystem.chip8, ["xo8"] = GameSystem.chip8,
        ["myv"] = GameSystem.myVision, ["vms"] = GameSystem.vmu, ["dci"] = GameSystem.vmu, ["uw8"] = GameSystem.microW8, ["gtr"] = GameSystem.gameTank,
        // Doom's WADs by their own names; a plain .wad is told from a Wii WAD by its header (Classify).
        ["iwad"] = GameSystem.doom, ["pwad"] = GameSystem.doom,
        // The extras batch's own extensions (RomIdentifier.extrasSystem).
        ["bin777"] = GameSystem.cassetteVision, ["ptn777"] = GameSystem.cassetteVision,
        ["8xp"] = GameSystem.ti83, ["8xk"] = GameSystem.ti83, ["8xg"] = GameSystem.ti83,
        ["dmy"] = GameSystem.dice,
        ["mrboom"] = GameSystem.freeGames, ["jnb"] = GameSystem.freeGames, ["craft"] = GameSystem.freeGames, ["2048"] = GameSystem.freeGames,
        ["ay"] = GameSystem.gameMusic, ["gbs"] = GameSystem.gameMusic, ["gym"] = GameSystem.gameMusic, ["hes"] = GameSystem.gameMusic,
        ["kss"] = GameSystem.gameMusic, ["nsf"] = GameSystem.gameMusic, ["nsfe"] = GameSystem.gameMusic, ["sap"] = GameSystem.gameMusic,
        ["spc"] = GameSystem.gameMusic, ["vgm"] = GameSystem.gameMusic, ["vgz"] = GameSystem.gameMusic,
        ["ssd"] = GameSystem.bbcMicro, ["dsd"] = GameSystem.bbcMicro,
        ["dtf"] = GameSystem.enterprise, ["trn"] = GameSystem.enterprise, ["128"] = GameSystem.enterprise,
        ["bkd"] = GameSystem.bk, ["d77"] = GameSystem.fmTowns,
        // Home computers' own extensions (RomIdentifier.computer and secondComputer). The ones they share with each other
        // (.tap, .dsk, .crt, .prg, .cas, .nib, .fdi, .sna, .d88) are told apart in SniffSharedFile.
        ["mx1"] = GameSystem.msx, ["mx2"] = GameSystem.msx, ["ri"] = GameSystem.msx,
        ["d64"] = GameSystem.c64, ["d71"] = GameSystem.c64, ["d81"] = GameSystem.c64, ["g64"] = GameSystem.c64, ["x64"] = GameSystem.c64,
        ["t64"] = GameSystem.c64, ["d80"] = GameSystem.c64, ["d82"] = GameSystem.c64, ["g41"] = GameSystem.c64, ["p00"] = GameSystem.c64,
        ["d6z"] = GameSystem.c64, ["d7z"] = GameSystem.c64, ["d8z"] = GameSystem.c64, ["g6z"] = GameSystem.c64, ["g4z"] = GameSystem.c64,
        ["x6z"] = GameSystem.c64, ["nbz"] = GameSystem.c64, ["d2m"] = GameSystem.c64, ["d4m"] = GameSystem.c64, ["tcrt"] = GameSystem.c64,
        ["adf"] = GameSystem.amiga, ["adz"] = GameSystem.amiga, ["dms"] = GameSystem.amiga, ["hdf"] = GameSystem.amiga, ["hdz"] = GameSystem.amiga,
        ["lha"] = GameSystem.amiga,
        // A DOS game's folder zipped and renamed .dosz, and DOS floppy, hard disk and PCjr cartridge images.
        ["dosz"] = GameSystem.dos, ["ima"] = GameSystem.dos, ["vhd"] = GameSystem.dos, ["jrc"] = GameSystem.dos,
        ["tzx"] = GameSystem.zxSpectrum, ["z80"] = GameSystem.zxSpectrum, ["szx"] = GameSystem.zxSpectrum, ["rzx"] = GameSystem.zxSpectrum,
        ["trd"] = GameSystem.zxSpectrum, ["scl"] = GameSystem.zxSpectrum, ["dck"] = GameSystem.zxSpectrum,
        ["cdt"] = GameSystem.amstradCPC, ["cpr"] = GameSystem.amstradCPC,
        ["atr"] = GameSystem.atari8bit, ["xfd"] = GameSystem.atari8bit, ["atx"] = GameSystem.atari8bit, ["car"] = GameSystem.atari8bit,
        ["dcm"] = GameSystem.atari8bit,
        ["st"] = GameSystem.atariST, ["msa"] = GameSystem.atariST, ["stx"] = GameSystem.atariST, ["dim"] = GameSystem.atariST,
        ["p"] = GameSystem.zx81, ["t81"] = GameSystem.zx81,
        ["hvf"] = GameSystem.mac,
        ["do"] = GameSystem.appleII, ["po"] = GameSystem.appleII, ["woz"] = GameSystem.appleII, ["2mg"] = GameSystem.appleII,
        ["2img"] = GameSystem.appleII, ["hdv"] = GameSystem.appleII,
        ["2d"] = GameSystem.x1, ["dx1"] = GameSystem.x1,
        ["d98"] = GameSystem.pc98, ["98d"] = GameSystem.pc98, ["hdi"] = GameSystem.pc98, ["nhd"] = GameSystem.pc98, ["thd"] = GameSystem.pc98,
        ["nfd"] = GameSystem.pc98, ["fdd"] = GameSystem.pc98,
        // Disks both Japanese computers' cores open: the iPhone files them under the PC-98 as a guess (an X1 disk is most
        // often a 2D one, which has its own extension).
        ["tfd"] = GameSystem.pc98, ["2hd"] = GameSystem.pc98, ["hdm"] = GameSystem.pc98, ["xdf"] = GameSystem.pc98, ["dup"] = GameSystem.pc98,
    };

    /// Extensions that only mean a game in a folder the player chose. A whole-drive scan skips them: other programs use
    /// them too (.abs, .cof and .axf for object files, .tmd for tool metadata, .mv for video, .bs for scripts...).
    private static readonly HashSet<string> Ambiguous = new(StringComparer.OrdinalIgnoreCase)
    {
        "abs", "cof", "axf", "tmd", "rpx", "mv", "bs", "fig", "swc", "ids", "sg", "neo", "j64", "jag", "ngc", "pc2", "unf", "unif",
        // The later batches' names that other programs use too (Intel hex, SystemVerilog, WebAssembly, LÖVE, NetCDF,
        // Hyper-V disks, gettext .po, DICOM .dcm, PKCS #7 .spc...), and the shared files read by header, whose guesses a
        // whole-drive scan shouldn't believe.
        "cdf", "ddp", "int", "min", "cv", "col", "sv", "cart", "wasm", "nx", "hex", "love", "vms", "dci", "gtr", "vec",
        "dmy", "ay", "hes", "sap", "spc", "gym", "ssd", "dsd", "128", "dtf", "trn", "bkd", "craft", "2048",
        "dim", "st", "p", "do", "po", "hdv", "car", "dcm", "z80", "dck", "cpr", "lha", "vhd", "ima", "hdf", "hdz", "dms",
        "2d", "tfd", "2hd", "hdm", "xdf", "dup", "fdd", "thd", "nhd", "hdi",
        "img", "rom", "dsk", "tap", "cas", "crt", "prg", "sna", "nib", "fdi", "d88", "88d", "pak",
    };

    /// BIOS, boot ROM and firmware files that sit beside games and share their extensions (RomIdentifier.systemFileNames).
    /// They belong in System files, not in the library.
    private static readonly HashSet<string> SystemFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "colecovision.rom", "coleco.rom", "5200.rom", "pcfx.rom", "exec.bin", "grom.bin", "lynxboot.img", "bios.sms", "bios.gg",
        "msx2p.rom", "msx2pext.rom", "panasonicdisk.rom", "msx.rom", "msx2.rom", "msx2ext.rom", "disk.rom", "kanji.rom",
        "jagboot.rom", "sega_101.bin", "mpr-17933.bin", "bios_cd_u.bin", "bios_cd_e.bin", "bios_cd_j.bin", "dc_boot.bin",
        "dc_flash.bin", "gba_bios.bin", "gb_bios.bin", "gbc_bios.bin", "sgb_bios.bin", "bios7.bin", "bios9.bin", "firmware.bin",
        "dsi_bios7.bin", "dsi_bios9.bin", "dsi_firmware.bin", "bios.min", "syscard1.pce", "syscard2.pce", "syscard3.pce",
        "amiga-os-130.rom", "amiga-os-204.rom", "amiga-os-310-a1200.rom", "amiga-os-310-a600.rom",
        "kernal-901227-03.bin", "basic-901226-01.bin", "chargen-901225-01.bin", "dos1541ii-251968-03.bin",
        "dos1541-325302-01+901229-05.bin", "7800 bios (u).rom", "7800 bios (e).rom",
        "kernal.901486-07.bin", "basic-901486-01.bin", "chargen-901460-03.bin", "kernal-318020-05.bin", "basiclo-318018-04.bin",
        "basichi-318019-04.bin", "chargen-390059-01.bin", "dos1571-310654-05.bin", "kernal-318004-05.bin", "basic-318006-01.bin",
        "3plus1-317053-01.bin", "3plus1-317054-01.bin", "kernal-4.901465-22.bin", "basic-4.901465-23-20-21.bin",
        "edit-4-80-b-50hz.901474-04_.bin", "characters-2.901447-10.bin", "dos2031-901484-03+05.bin",
        "128p-0.rom", "128p-1.rom", "trdos.rom", "atarixl.rom", "atariosb.rom", "ataribas.rom", "tos.img", "macii.rom",
        "iplrom.x1", "font.rom", "itf.rom", "sound.rom", "apple2e_enhanced.rom", "apple2e_enhanced_video.rom", "disk2.rom",
        "apple2e.rom", "apple2_plus.rom", "apple2_video.rom",
        "o2rom.bin", "c52.bin", "g7400.bin", "jopac.bin", "sl31253.bin", "sl31254.bin", "sl90025.bin", "upd7801g.s01",
        "kick40060.cd32", "kick40060.cd32.ext", "dmg_boot.bin", "cgb_boot.bin", "sgb_boot.bin", "disksys.rom",
        "cdi200.rom", "cdi220b.rom", "vmpega.rom", "bioscv.rom",
        "fmt_sys.rom", "fmt_dos.rom", "fmt_fnt.rom", "fmt_dic.rom", "fmt_f20.rom", "os12.rom", "basic2.rom", "dfs226.rom", "bpmos.rom",
        "mos320.rom", "p2000rom.bin", "monit10.rom", "focal10.rom", "basic10.rom", "disk_327.rom", "b11m_bos.rom", "b11m_ext.rom",
        "bas11m_0.rom", "bas11m_1.rom", "exos21.rom", "basic21.rom", "exdos13.rom", "ti83.rom", "ti83plus.rom", "ti83se.rom",
    };

    /// The extensions each console's engine opens (RomIdentifier.coreExtensions), for the cores this build has.
    public static readonly Dictionary<GameSystem, string[]> CoreExtensions = new()
    {
        [GameSystem.nes] = new[] { "nes", "fds", "unf", "unif" },
        [GameSystem.snes] = new[] { "sfc", "smc", "fig", "swc", "bs" },
        [GameSystem.gb] = new[] { "gb", "sgb" },
        [GameSystem.gbc] = new[] { "gbc" },
        [GameSystem.gba] = new[] { "gba" },
        [GameSystem.genesis] = new[] { "md", "gen", "smd", "bin" },
        [GameSystem.segaCD] = new[] { "cue", "chd", "iso" },
        [GameSystem.ps1] = new[] { "cue", "bin", "chd", "pbp", "m3u", "img", "iso", "exe" },
        [GameSystem.nds] = new[] { "nds", "dsi" },
    };

    /// A NUP container starts "NUP" 0x01 (Lichii's file_sys/nup_container.h).
    private static bool IsNup(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var magic = new byte[4];
            return stream.Read(magic, 0, 4) == 4 && magic[0] == 'N' && magic[1] == 'U' && magic[2] == 'P' && magic[3] == 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public static GameSystem? Classify(string path, bool strict = false)
    {
        var ext = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (SystemFileNames.Contains(System.IO.Path.GetFileName(path))) return null;
        if (EngineLaunchFile(path, ext, strict) is GameSystem engine) return engine;
        // Atari 8-bit programs share .xex with Xbox 360 executables: an Atari DOS load file opens with FF FF.
        if (ext == "xex" && Head(path, 0, 2) is [0xFF, 0xFF]) return GameSystem.atari8bit;
        // PS3 and Xbox 360 games kept as folders (ConsoleFolders): EBOOT.BIN beside PARAM.SFO, default.xex, packages.
        if (ext == "bin" && System.IO.Path.GetFileName(path).Equals("EBOOT.BIN", StringComparison.OrdinalIgnoreCase) && ConsoleFolders.Ps3Root(path) != null)
            return GameSystem.ps3;
        // The original Xbox: disc images only (xemu runs a disc, not a game's folder of files).
        if (ext == "xiso") return ConsoleFolders.IsXboxDisc(path) ? GameSystem.xbox : null;
        // Old iPhone games: an .ipa (a zip) or an .app folder, listed by its Info.plist.
        if (ext == "ipa") return Head(path, 0, 2) is [0x50, 0x4B] ? GameSystem.iphoneOS : null;
        if (ext == "plist") return ConsoleFolders.IsIphoneApp(path) ? GameSystem.iphoneOS : null;
        if (ext == "xex") return !strict || System.IO.Path.GetFileName(path).Equals("default.xex", StringComparison.OrdinalIgnoreCase) ? GameSystem.xbox360 : null;
        if (ext.Length == 0) return ConsoleFolders.IsXboxPackage(path) ? GameSystem.xbox360 : null;
        if (strict && Ambiguous.Contains(ext)) return null;
        // Switch updates and DLC go with their game rather than being listed (SwitchContent).
        if (ext is "nsp" or "nsz" && SwitchContent.IsAddOn(path)) return null;
        // 3DS updates and DLC are installed into the core's SD card for their game (N3dsContent), not listed.
        if (ext == "cia" && Emulation.N3dsContent.IsAddOn(path)) return null;
        if (ext == "nup") return IsNup(path) ? GameSystem.nintendoSwitch2 : null;
        // Nor is a Wii U update or DLC: it goes into Cemu (WiiUContent).
        if (ext == "rpx" && Emulation.WiiUContent.IsInAddOn(path)) return null;
        // An Xbox 360 install disc isn't a game of its own: its packages go into Xenia (XboxContent).
        if (ext == "iso" && Emulation.XboxContent.IsInstallDisc(path)) return null;
        // Switch 2 games carry a program ID starting 04 (Switch games 01); the name tells when it has the ID in it.
        if (ext is "nsp" or "xci" or "nsz" or "xcz" && SwitchContent.IsSwitch2(path)) return GameSystem.nintendoSwitch2;
        switch (ext)
        {
            case "md": return IsMegaDriveImage(path) ? GameSystem.genesis : null;
            case "iso": return SniffDisc(path);
            case "rvz": case "wia": return SniffWia(path);
            case "cue": return SniffCue(path, strict);
            // A disc an arcade game needs is kept with its set (ArcadeSets), not listed.
            case "chd": return ArcadeSets.IsDisc(path) ? null : SniffChd(path);
            case "m3u": return SniffPlaylist(path, strict);
            case "bin": return SniffBin(path, strict);
            case "zip" or "7z":
                // Arcade sets first, by their ROMs: a board's chips can be named like a cartridge game's file.
                if (ArcadeSets.SystemFor(path, strict) is GameSystem arcade) return arcade;
                if (ArcadeSets.IsSupportFile(path)) return null;
                if (Archives.GameInside(path) is { } inside) return !(strict && Ambiguous.Contains(inside.ext)) ? inside.system : null;
                // A ZIP of a DOS game's folder (DOSGames.isGame), only from a folder the player chose: a whole-drive scan
                // would take every zipped program for one.
                return !strict && ext == "zip" && IsDosZip(path) ? GameSystem.dos : null;
            // Doom's WADs open with "IWAD" or "PWAD"; the Wii's WAD packages don't, and go on to the table (and its header
            // check) below.
            case "wad" when Head(path, 0, 4) is [(byte)'I' or (byte)'P', (byte)'W', (byte)'A', (byte)'D']: return GameSystem.doom;
            case "pak": return IsFirstPak(path) ? SniffPak(path) : null;
            // The six SuperGrafx games come as .pce too; Beetle SuperGrafx's own list of their checksums tells them apart.
            case "pce" when IsSuperGrafxCard(path): return GameSystem.superGrafx;
            // PICO-8 carts are pictures named .p8.png; other pictures aren't games.
            case "png": return path.EndsWith(".p8.png", StringComparison.OrdinalIgnoreCase) ? GameSystem.pico8 : null;
            case "ccd": return SniffCloneCd(path);
            // A Wii channel's title.tmd (the Mii Channel in Kestrel Lab's Wii storage, WiiNand) is a Wii title: its title
            // id at 0x18C is 0001xxxx (Wii U titles are 0005xxxx and stay Wii U).
            case "tmd" when Head(path, 0x18C, 2) is [0x00, 0x01]: return GameSystem.wii;
            case "rom" or "img" or "tap" or "cas" or "dsk" or "nib" or "fdi" or "crt" or "prg" or "sna" or "d88" or "88d": return SniffSharedFile(path, ext, strict);
        }
        if (!ByExtension.TryGetValue(ext, out var system)) return null;
        if (ext == "pce" && SystemFile.IsPceCardName(System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant())) return null;
        // A whole-drive scan believes a cartridge extension only with the console's header behind it: other programs
        // use the same names (Unity's Burst cache writes thousands of .gbc files).
        return strict && !HeaderMatches(system, ext, path) ? null : system;
    }

    /// Engine games kept as folders, by the file in the folder their engine opens (EngineGames.game(inFolder:)): RPG
    /// Maker's database, Cave Story's program beside its data folder, Wolfenstein 3D's and Spear of Destiny's VSWAP,
    /// Doom 3's first pack in its base folder, and a ScummVM game's .scummvm file or the files its games are known by
    /// (ScummVMLaunchFile). Doom's WADs and Quake's packs are told apart by their headers below.
    private static GameSystem? EngineLaunchFile(string path, string ext, bool strict)
    {
        var name = System.IO.Path.GetFileName(path).ToLowerInvariant();
        var folder = System.IO.Path.GetDirectoryName(path) ?? "";
        if (name == "rpg_rt.ldb") return GameSystem.rpgMaker;
        if (name == "doukutsu.exe" && Directory.Exists(System.IO.Path.Combine(folder, "data"))) return GameSystem.caveStory;
        if (name.StartsWith("vswap.", StringComparison.Ordinal) && ext is "wl6" or "wl1" or "sod" or "sdm" or "n3d") return GameSystem.wolf3d;
        if (name == "pak000.pk4" && System.IO.Path.GetFileName(folder).Equals("base", StringComparison.OrdinalIgnoreCase)) return GameSystem.doom3;
        if (ext == "scummvm") return GameSystem.scummvm;
        if (IsScummVMSignature(name, folder, strict) && ScummVMLaunchFile(folder, strict) is string launch
            && launch.Equals(path, StringComparison.OrdinalIgnoreCase)) return GameSystem.scummvm;
        return null;
    }

    /// Files a ScummVM game folder is known by (EngineGames.scummvmSignatures): the SCUMM games' index files (000.LFL,
    /// MONKEY.000 with MONKEY.001, COMI.LA0, the Humongous .HE0), Sierra's RESOURCE.MAP and AGI's LOGDIR, and the main
    /// file of other engines' games. A whole-drive scan believes only the names no other program uses.
    private static readonly HashSet<string> ScummVMDistinctive = new(StringComparer.Ordinal)
    {
        "000.lfl", "00.lfl", "sky.dsk", "swordres.rif", "queen.1", "queen.1c", "simon.gme", "dw.scn", "dw2.scn", "touche.dat",
    };
    private static readonly HashSet<string> ScummVMGeneric = new(StringComparer.Ordinal)
    {
        "resource.map", "logdir", "gamepc", "intro.stk", "packet.001", "disk1.vga",
    };

    private static bool IsScummVMSignature(string name, string folder, bool strict)
    {
        if (ScummVMDistinctive.Contains(name)) return true;
        var ext = System.IO.Path.GetExtension(name).TrimStart('.');
        if (ext is "he0" or "la0") return true;
        if (strict) return false;
        if (ScummVMGeneric.Contains(name) || ext == "clu") return true;
        // SCUMM v5 and v6 games: MONKEY.000 (the index) with MONKEY.001 (the data).
        return ext == "000" && File.Exists(System.IO.Path.Combine(folder, System.IO.Path.GetFileNameWithoutExtension(name) + ".001"));
    }

    /// The one file a ScummVM folder is opened by: its first signature file by name, so a folder with several (Broken
    /// Sword II's .clu files) is one game, as on the iPhone where a game folder is kept as one unit.
    private static string? ScummVMLaunchFile(string folder, bool strict)
    {
        try
        {
            return Directory.EnumerateFiles(folder)
                .Where(file => !File.GetAttributes(file).HasFlag(FileAttributes.Hidden))
                .OrderBy(file => System.IO.Path.GetFileName(file), StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(file => IsScummVMSignature(System.IO.Path.GetFileName(file).ToLowerInvariant(), folder, strict));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Checks the header each console's own hardware checks, where it has one.
    public static bool HeaderMatches(GameSystem system, string ext, string path)
    {
        try
        {
            switch (system)
            {
                case GameSystem.gb or GameSystem.gbc:
                {
                    // The boot ROM refuses a cartridge whose header checksum (0x14D, over 0x134-0x14C) is wrong.
                    var header = Read(path, 0x134, 0x1A);
                    if (header.Length < 0x1A) return false;
                    byte sum = 0;
                    for (var i = 0; i < 0x19; i++) sum = (byte)(sum - header[i] - 1);
                    return sum == header[0x19];
                }
                case GameSystem.nes:
                {
                    var magic = Read(path, 0, 16);
                    if (magic.Length < 4) return false;
                    if (ext is "nes") return magic[0] == 'N' && magic[1] == 'E' && magic[2] == 'S' && magic[3] == 0x1A;
                    if (ext is "fds") return (magic[0] == 'F' && magic[1] == 'D' && magic[2] == 'S' && magic[3] == 0x1A)
                        || System.Text.Encoding.ASCII.GetString(magic, 1, Math.Min(14, magic.Length - 1)) == "*NINTENDO-HVC*";
                    return true;
                }
                case GameSystem.gba:
                {
                    var fixedByte = Read(path, 0xB2, 1);
                    return fixedByte.Length == 1 && fixedByte[0] == 0x96;
                }
                case GameSystem.n64:
                {
                    var magic = Read(path, 0, 4);
                    if (magic.Length < 4) return false;
                    var word = (uint)(magic[0] << 24 | magic[1] << 16 | magic[2] << 8 | magic[3]);
                    return word is 0x80371240 or 0x37804012 or 0x40123780;
                }
                case GameSystem.masterSystem or GameSystem.gameGear:
                    foreach (var at in new[] { 0x7FF0, 0x3FF0, 0x1FF0 })
                        if (System.Text.Encoding.ASCII.GetString(Read(path, at, 8)) == "TMR SEGA") return true;
                    return false;
                case GameSystem.lynx:
                    return ext != "lnx" || System.Text.Encoding.ASCII.GetString(Read(path, 0, 4)) == "LYNX";
                case GameSystem.nds:
                {
                    // CRC of the Nintendo logo, the same in every cartridge.
                    var crc = Read(path, 0x15C, 2);
                    return crc.Length == 2 && crc[0] == 0x56 && crc[1] == 0xCF;
                }
                default:
                    return true;
            }
        }
        catch (Exception) { return false; }
    }

    /// Extensions the add-files picker offers.
    /// The consoles a file could be for, for the player to pick from when Classify can't tell (or guessed wrong): the
    /// console its extension names first, then every console whose core opens files of that type, by the cores' own
    /// lists (cores\extensions.json, written by the package check). Empty when nothing here opens it.
    public static IReadOnlyList<GameSystem> PossibleSystems(string path)
    {
        var ext = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (Archives.IsArchive(path) && Archives.GameInside(path) is { } inside) ext = inside.ext;
        var list = new List<GameSystem>();
        if (FromExtension(ext) is GameSystem named) list.Add(named);
        if (ext == "md") list.Add(GameSystem.genesis);
        foreach (var system in Enum.GetValues<GameSystem>())
        {
            if (list.Contains(system) || system.IsEngine() || Emulation.CoreCatalog.CoreName(system) is not string core) continue;
            if (CoreFileTypes.Value.TryGetValue(core, out var types) && types.Contains(ext)) list.Add(system);
        }
        // Disc images the whole emulators (ExternalEmulator) open too.
        if (ext == "iso")
            foreach (var system in new[] { GameSystem.xbox360, GameSystem.xbox, GameSystem.ps3 })
                if (!list.Contains(system) && Emulation.ExternalEmulator.For(system) is { Available: true }) list.Add(system);
        return list;
    }

    private static readonly Lazy<Dictionary<string, HashSet<string>>> CoreFileTypes = new(() =>
    {
        try
        {
            var file = System.IO.Path.Combine(AppPaths.Cores, "extensions.json");
            var read = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(file)) ?? new();
            return read.ToDictionary(p => p.Key, p => new HashSet<string>(p.Value, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception) { return new(StringComparer.OrdinalIgnoreCase); }
    });

    /// The console an extension always means, without reading the file (null for disc images and other shared ones).
    public static GameSystem? FromExtension(string ext) => ByExtension.TryGetValue(ext.TrimStart('.'), out var system) ? system : null;

    public static IEnumerable<string> KnownExtensions => ByExtension.Keys.Concat(new[]
    {
        "md", "iso", "rvz", "wia", "cue", "chd", "m3u", "bin", "zip", "7z", "xex", "xiso", "ipa", "plist",
        // Shared by the later batches and told apart by their headers.
        "rom", "img", "tap", "cas", "dsk", "nib", "fdi", "crt", "prg", "sna", "d88", "88d", "ccd", "pak",
    });

    /// The console a cartridge file inside an archive belongs to, by its name (headers are checked once unpacked). Not the
    /// engines' files or DOS's (a zipped DOS game is opened whole), nor the later systems' names other programs use too,
    /// which a zipped program could hold (a DOS game's .int or .hex file).
    public static GameSystem? CartridgeSystem(string ext) => ext switch
    {
        "md" => GameSystem.genesis,
        _ => ByExtension.TryGetValue(ext, out var system) && system is not (GameSystem.ps1 or GameSystem.psp or GameSystem.gamecube
            or GameSystem.wii or GameSystem.wiiu or GameSystem.dreamcast or GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 or GameSystem.n3ds
            or GameSystem.dos) && !system.IsEngine() && !(MoreSystems.Name(system) != null && Ambiguous.Contains(ext)) ? system : null,
    };

    // MARK: CD images (the iPhone importer's rules, plus a look at the disc itself)

    /// The files a .cue or .m3u names, beside it.
    public static List<string> Companions(string sheet)
    {
        var folder = System.IO.Path.GetDirectoryName(sheet) ?? "";
        var files = new List<string>();
        foreach (var raw in File.ReadLines(sheet).Take(400))
        {
            var line = raw.Trim();
            string? name = null;
            if (System.IO.Path.GetExtension(sheet).Equals(".cue", StringComparison.OrdinalIgnoreCase))
            {
                if (!line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase)) continue;
                var rest = line[5..].Trim();
                if (rest.StartsWith('"')) { var end = rest.IndexOf('"', 1); name = end > 0 ? rest[1..end] : null; }
                else name = rest.Split(' ')[0];
            }
            else if (line.Length > 0 && !line.StartsWith('#')) name = line;
            if (name == null) continue;
            var full = System.IO.Path.Combine(folder, name);
            if (File.Exists(full)) files.Add(full);
        }
        return files;
    }

    /// A cue sheet: the first track's data says the console; a PlayStation CD is the default, as on iPhone.
    private static GameSystem? SniffCue(string path, bool strict)
    {
        try
        {
            var tracks = Companions(path);
            if (tracks.Count == 0) return null;
            // PC-FX discs open, like PC Engine CDs, with an audio track; their first data track carries the PC-FX mark.
            if (IsPcfxCue(path)) return GameSystem.pcfx;
            if (IsPcEngineCd(path)) return GameSystem.pcEngine;
            var found = SniffDisc(tracks[0]);
            if (found is GameSystem.segaCD or GameSystem.dreamcast or GameSystem.saturn or GameSystem.ps1 or GameSystem.ps2 or GameSystem.cd32 or GameSystem.cdi) return found;
            // A Neo Geo CD keeps its boot list, IPL.TXT, in the root of the Mode 1 data track that opens the disc.
            if (CueTrackTypes(path).FirstOrDefault() is string type && type.StartsWith("MODE1", StringComparison.Ordinal)
                && HasNeoGeoBootFile(tracks[0], type.EndsWith("2048", StringComparison.Ordinal) ? 2048 : 2352)) return GameSystem.neoGeoCD;
            if (found == null && strict) return null;
            return GameSystem.ps1;
        }
        catch (Exception) { return null; }
    }

    /// A PC Engine CD: its first data track's second sector starts its boot program with "PC Engine CD-ROM SYSTEM"
    /// at 0x20 (the check Mednafen makes). The data track is found from the cue sheet (its own file, or an INDEX 01
    /// time into a single .bin).
    private static bool IsPcEngineCd(string cue)
    {
        var folder = System.IO.Path.GetDirectoryName(cue) ?? "";
        string? file = null;
        foreach (var raw in File.ReadLines(cue).Take(400))
        {
            var line = raw.Trim();
            if (line.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[5..].Trim();
                file = rest.StartsWith('"') && rest.IndexOf('"', 1) is var end && end > 0 ? rest[1..end] : rest.Split(' ')[0];
                continue;
            }
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && parts[0].Equals("TRACK", StringComparison.OrdinalIgnoreCase))
            {
                if (!parts[2].StartsWith("MODE1", StringComparison.OrdinalIgnoreCase)) continue;
                var sectorSize = parts[2].EndsWith("2048") ? 2048 : 2352;
                var dataOffset = sectorSize == 2048 ? 0 : 16;
                // The INDEX 01 that follows gives where the track starts in its file.
                long start = 0;
                foreach (var next in File.ReadLines(cue).SkipWhile(l => l.Trim() != line).Skip(1).Take(4))
                {
                    var index = next.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (index.Length == 3 && index[0].Equals("INDEX", StringComparison.OrdinalIgnoreCase) && index[1] == "01")
                    {
                        var time = index[2].Split(':');
                        if (time.Length == 3) start = (long.Parse(time[0]) * 60 * 75 + long.Parse(time[1]) * 75 + long.Parse(time[2])) * sectorSize;
                        break;
                    }
                }
                if (file == null) return false;
                var full = System.IO.Path.Combine(folder, file);
                if (!File.Exists(full)) return false;
                var sector = Read(full, start + sectorSize + dataOffset, 0x40);
                return sector.Length == 0x40 && System.Text.Encoding.ASCII.GetString(sector, 0x20, 23) == "PC Engine CD-ROM SYSTEM";
            }
        }
        return false;
    }

    /// CHD: Dreamcast when its metadata has a GD-ROM track. A disc whose first track is music and which has a MODE1
    /// data track is a PC Engine CD or a PC-FX (every one starts with a warning track; PlayStation, Sega CD and Saturn
    /// discs start with data): the PC-FX's mark at the start of its first data track tells them apart (ChdSector reads
    /// the compressed sector). A first track of MODE1 data is a Sega CD or Saturn disc, told apart by the boot header in
    /// its first sector; one that reads with no Sega header is a Neo Geo CD. When the sector can't be read (an unusual
    /// codec) the folder's name decides ("Saturn" in it), and Sega CD otherwise. The rest are PlayStation (iPhone rule).
    private static GameSystem? SniffChd(string path)
    {
        try
        {
            var (version, gdRom, tracks) = ChdTracks(path);
            if (version == 0) return null;
            if (version is < 3 or > 5) return GameSystem.ps1;
            if (gdRom) return GameSystem.dreamcast;
            if (tracks.Count > 0)
            {
                var first = tracks[0].Type;
                if (first == "AUDIO" && tracks.Any(track => track.Type.StartsWith("MODE1", StringComparison.Ordinal)))
                    return IsPcfxChd(path, tracks) ? GameSystem.pcfx : GameSystem.pcEngine;
                if (first.StartsWith("MODE1", StringComparison.Ordinal))
                {
                    if (ChdSector.Bytes(path) is { } head) return SegaDiscSystem(head) ?? GameSystem.neoGeoCD;
                    return path.Contains("saturn", StringComparison.OrdinalIgnoreCase) ? GameSystem.saturn : GameSystem.segaCD;
                }
            }
            return GameSystem.ps1;
        }
        catch (Exception) { return null; }
    }

    /// A CHD track record: its type ("MODE1_RAW", "AUDIO"...), its length in frames and its pregap, and whether the
    /// pregap's sectors are stored in the CHD (PGTYPE starting with V).
    private sealed record ChdTrack(string Type, int Frames, int Pregap, bool PregapStored);

    /// A CHD's version (0 when it isn't one), whether it holds a GD-ROM, and its tracks in order, from the metadata chain.
    private static (uint version, bool gdRom, List<ChdTrack> tracks) ChdTracks(string path)
    {
        using var file = File.OpenRead(path);
        var header = Read(file, 0, 56);
        if (header == null || System.Text.Encoding.ASCII.GetString(header, 0, 8) != "MComprHD") return (0, false, new List<ChdTrack>());
        var version = (uint)(header[12] << 24 | header[13] << 16 | header[14] << 8 | header[15]);
        if (version is < 3 or > 5) return (version, false, new List<ChdTrack>());
        var field = version == 5 ? 48 : 36;
        ulong offset = 0;
        for (var i = 0; i < 8; i++) offset = offset << 8 | header[field + i];
        var visited = new HashSet<ulong>();
        var tracks = new SortedDictionary<int, ChdTrack>();
        while (offset != 0 && visited.Count < 128 && visited.Add(offset))
        {
            var record = Read(file, (long)offset, 16);
            if (record == null) break;
            var tag = System.Text.Encoding.ASCII.GetString(record, 0, 4);
            if (tag is "CHGD" or "CHGT") return (version, true, new List<ChdTrack>());
            var length = record[5] << 16 | record[6] << 8 | record[7];
            if (tag is "CHT2" or "CHTR" && length is > 0 and < 512 && Read(file, (long)offset + 16, length) is { } text)
            {
                // "TRACK:1 TYPE:AUDIO SUBTYPE:NONE FRAMES:... PREGAP:150 PGTYPE:VAUDIO ..."
                var fields = new Dictionary<string, string>();
                foreach (var pair in System.Text.Encoding.ASCII.GetString(text).TrimEnd('\0').Split(' ').Select(word => word.Split(':')))
                    if (pair.Length == 2) fields.TryAdd(pair[0], pair[1]);
                int Field(string key) => fields.TryGetValue(key, out var value) && int.TryParse(value, out var count) ? Math.Max(0, count) : 0;
                if (fields.TryGetValue("TRACK", out var number) && int.TryParse(number, out var track) && fields.TryGetValue("TYPE", out var type))
                    tracks[track] = new ChdTrack(type, Field("FRAMES"), Field("PREGAP"), fields.TryGetValue("PGTYPE", out var pregapType) && pregapType.StartsWith('V'));
            }
            offset = 0;
            for (var i = 8; i < 16; i++) offset = offset << 8 | record[i];
        }
        // Track 1 must be there, or the list says nothing.
        return (version, false, tracks.ContainsKey(1) ? tracks.Values.ToList() : new List<ChdTrack>());
    }

    /// The PC-FX's mark at the start of its first data track (mednafen's pcfx.cpp looks for the same).
    private static readonly byte[] PcfxMark = System.Text.Encoding.ASCII.GetBytes("PC-FX:Hu_CD-ROM");

    /// The first sector of a CHD's first Mode 1 track carries the PC-FX mark. chdman stores every track padded to a
    /// multiple of four frames, and a track's pregap ahead of it when the pregap's type starts with V, so both the start
    /// of the stored track and the point after its pregap are tried (the iPhone's isPCFXCHD).
    private static bool IsPcfxChd(string path, List<ChdTrack> tracks)
    {
        var frame = 0;
        foreach (var track in tracks)
        {
            if (!track.Type.StartsWith("MODE1", StringComparison.Ordinal))
            {
                frame += (track.Frames + 3) / 4 * 4;
                continue;
            }
            var skip = track.Type == "MODE1" ? 0 : 16;
            var starts = new List<int> { frame };
            if (track.PregapStored && track.Pregap > 0) starts.Insert(0, frame + track.Pregap);
            return starts.Any(start => ChdSector.Sector(path, start, skip + PcfxMark.Length) is { } sector && sector.AsSpan(skip).SequenceEqual(PcfxMark));
        }
        return false;
    }

    /// Sega's two CD consoles open their first data sector with a boot header: "SEGADISCSYSTEM" (or "SEGABOOTDISC") on
    /// the Sega CD, "SEGA SEGASATURN " on the Saturn, at the start of a 2048-byte sector or after the 16-byte sync and
    /// header of a raw 2352-byte one.
    private static GameSystem? SegaDiscSystem(byte[] header)
    {
        foreach (var start in new[] { 0, 16 })
        {
            if (header.Length < start + 16) continue;
            var text = System.Text.Encoding.ASCII.GetString(header, start, 16);
            if (text.StartsWith("SEGA SEGASATURN ", StringComparison.Ordinal)) return GameSystem.saturn;
            if (text.StartsWith("SEGADISCSYSTEM", StringComparison.Ordinal) || text.StartsWith("SEGABOOTDISC", StringComparison.Ordinal)) return GameSystem.segaCD;
        }
        return null;
    }

    /// A multi-disc playlist: the first disc's console.
    private static GameSystem? SniffPlaylist(string path, bool strict)
    {
        try
        {
            var discs = Companions(path);
            if (discs.Count == 0) return null;
            var ext = System.IO.Path.GetExtension(discs[0]).TrimStart('.').ToLowerInvariant();
            if (ext == "m3u") return null;
            return Classify(discs[0], strict) ?? (strict ? null : GameSystem.ps1);
        }
        catch (Exception) { return null; }
    }

    /// .bin: a track a .cue beside it names belongs to that cue. Otherwise a small file is a Mega Drive cartridge
    /// (checked for its SEGA header) and a large one a disc track.
    private static GameSystem? SniffBin(string path, bool strict)
    {
        try
        {
            var folder = System.IO.Path.GetDirectoryName(path) ?? "";
            foreach (var cue in Directory.EnumerateFiles(folder, "*.cue").Take(200))
                if (Companions(cue).Any(track => System.IO.Path.GetFullPath(track).Equals(System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))) return null;
            if (IsSystemFile(path)) return null;
            var size = new FileInfo(path).Length;
            if (size <= 8 * 1024 * 1024)
            {
                // Cartridge headers (RomIdentifier.classify's .bin rules): the Mega Drive's "SEGA" at 0x100, the Atari 7800's
                // "ATARI7800", the ColecoVision's AA 55 (or 55 AA) in at most 32 KB.
                if (HasMegaDriveHeader(path)) return GameSystem.genesis;
                if (Text(path, 1, 9) == "ATARI7800") return GameSystem.atari7800;
                if (Head(path, 0, 2) is [0xAA, 0x55] or [0x55, 0xAA] && size <= 32 * 1024) return GameSystem.colecoVision;
                // No header: the folder it is in may name its console (Kestrel Lab's own Games\atari7800, or a player's
                // "Atari 7800" or "Atari 2600" folder) before any guess.
                if (BinFolderSystem(path) is GameSystem named) return named;
                // Headerless Atari 2600 and 7800 dumps, by size and the 6502's vectors at the end: a guess, so only for
                // files the player chose.
                if (!strict && AtariCartridge(path, size) is GameSystem atari) return atari;
                return IsMegaDriveImage(path) ? GameSystem.genesis : strict ? null : GameSystem.genesis;
            }
            return SniffDisc(path) ?? (strict ? null : GameSystem.ps1);
        }
        catch (Exception) { return null; }
    }

    // MARK: Discs

    /// GameCube and Wii discs carry magic words in their first 32 bytes. ISO 9660 discs name their console in the
    /// primary volume descriptor's system field (sector 16): "PSP GAME", "PLAYSTATION" (PS1 and PS2, told apart by
    /// SYSTEM.CNF's BOOT2 or BOOT line, as the iOS GameIdentifier does). Sega discs start with their own header.
    /// Images of 2048-byte sectors and of raw 2352-byte sectors (MODE1 and MODE2) are both read.
    private static GameSystem? SniffDisc(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var head = Read(file, 0, 0x30);
            if (head == null) return null;
            if (head[0x1C] == 0xC2 && head[0x1D] == 0x33 && head[0x1E] == 0x9F && head[0x1F] == 0x3D) return GameSystem.gamecube;
            if (head[0x18] == 0x5D && head[0x19] == 0x1C && head[0x1A] == 0x9E && head[0x1B] == 0xA3) return GameSystem.wii;
            if (ConsoleFolders.IsXbox360Disc(file)) return GameSystem.xbox360;
            if (ConsoleFolders.IsXboxDisc(file)) return GameSystem.xbox;
            foreach (var start in new[] { 0, 0x10 })
            {
                var text = System.Text.Encoding.ASCII.GetString(head, start, 0x30 - start);
                if (text.StartsWith("SEGADISCSYSTEM", StringComparison.Ordinal)) return GameSystem.segaCD;
                if (text.StartsWith("SEGA SEGASATURN", StringComparison.Ordinal)) return GameSystem.saturn;
                if (text.StartsWith("SEGA SEGAKATANA", StringComparison.Ordinal)) return GameSystem.dreamcast;
            }
            // Sector layouts: plain 2048-byte sectors, raw MODE1 (data at 16), raw MODE2 form 1 (data at 24).
            foreach (var (size, data) in new[] { (2048, 0), (2352, 24), (2352, 16) })
            {
                var descriptor = Read(file, 16L * size + data, 2048);
                // A CD-i disc label: record type 1, then "CD-I " (RomIdentifier.isCDiDisc).
                if (descriptor != null && descriptor[0] == 1 && System.Text.Encoding.ASCII.GetString(descriptor, 1, 5) == "CD-I ") return GameSystem.cdi;
                if (descriptor == null || descriptor[0] != 1 || System.Text.Encoding.ASCII.GetString(descriptor, 1, 5) != "CD001") continue;
                var system = System.Text.Encoding.ASCII.GetString(descriptor, 8, 32);
                if (system.Contains("PSP GAME")) return GameSystem.psp;
                if (system.Contains("PS3VOLUME") || FindRootFile(file, descriptor, size, data, "PS3_DISC.SFB") != null) return GameSystem.ps3;
                // Amiga CD32 and CDTV discs name their system (RomIdentifier.isAmigaCD).
                if (system.ToUpperInvariant() is var upper && (upper.Contains("CDTV") || upper.Contains("AMIGA"))) return GameSystem.cd32;
                if (!system.Contains("PLAYSTATION")) return null;
                var config = FindRootFile(file, descriptor, size, data, "SYSTEM.CNF");
                if (config == null) return GameSystem.ps2;
                var lines = System.Text.Encoding.ASCII.GetString(config).Split('\n').Select(line => line.TrimStart());
                if (lines.Any(line => line.StartsWith("BOOT2", StringComparison.OrdinalIgnoreCase))) return GameSystem.ps2;
                if (lines.Any(line => line.StartsWith("BOOT", StringComparison.OrdinalIgnoreCase))) return GameSystem.ps1;
                return GameSystem.ps2;
            }
            return null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// A file in the root directory of an ISO 9660 image, read whole (small files only).
    private static byte[]? FindRootFile(FileStream file, byte[] descriptor, int sectorSize, int dataOffset, string name)
    {
        var root = BitConverter.ToUInt32(descriptor, 156 + 2);
        var length = Math.Min(BitConverter.ToUInt32(descriptor, 156 + 10), 64u * 2048);
        var directory = ReadExtent(file, root, (int)length, sectorSize, dataOffset);
        if (directory == null) return null;
        var position = 0;
        while (position < directory.Length)
        {
            int recordLength = directory[position];
            if (recordLength == 0)
            {
                position = (position / 2048 + 1) * 2048; // records don't cross sectors; the rest of this one is padding
                continue;
            }
            if (position + 33 > directory.Length) break;
            int nameLength = directory[position + 32];
            if (position + 33 + nameLength > directory.Length) break;
            var entry = System.Text.Encoding.ASCII.GetString(directory, position + 33, nameLength).Split(';')[0];
            if (entry.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                var extent = BitConverter.ToUInt32(directory, position + 2);
                var size = BitConverter.ToUInt32(directory, position + 10);
                return size > 16384 ? null : ReadExtent(file, extent, (int)size, sectorSize, dataOffset);
            }
            position += recordLength;
        }
        return null;
    }

    private static byte[]? ReadExtent(FileStream file, uint sector, int length, int sectorSize, int dataOffset)
    {
        var result = new byte[length];
        for (var done = 0; done < length; done += 2048)
        {
            var chunk = Read(file, (long)(sector + done / 2048) * sectorSize + dataOffset, Math.Min(2048, length - done));
            if (chunk == null) return null;
            chunk.CopyTo(result, done);
        }
        return result;
    }

    /// RVZ and WIA keep the disc type as a big-endian word at 0x48: 1 is GameCube, 2 is Wii.
    private static GameSystem? SniffWia(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var word = Read(file, 0x48, 4);
            if (word == null || word[0] != 0 || word[1] != 0 || word[2] != 0) return null;
            return word[3] == 1 ? GameSystem.gamecube : word[3] == 2 ? GameSystem.wii : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// Reads `count` bytes at `offset` of a file by path; fewer (or none) when the file is shorter.
    private static byte[] Read(string path, long offset, int count)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Read(file, offset, count) ?? Array.Empty<byte>();
    }

    private static byte[]? Read(FileStream file, long offset, int count)
    {
        if (offset + count > file.Length) return null;
        file.Position = offset;
        var buffer = new byte[count];
        var done = 0;
        while (done < count)
        {
            var read = file.Read(buffer, done, count - done);
            if (read <= 0) return null;
            done += read;
        }
        return buffer;
    }

    // MARK: The later batches' shared files (RomIdentifier.swift computer, secondComputer, romVerdict)

    /// Reads `count` bytes at `offset`, or none when the file is shorter or can't be read.
    private static byte[] Head(string path, long offset, int count)
    {
        try { return Read(path, offset, count); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return Array.Empty<byte>(); }
    }

    /// The bytes at `offset` as ASCII text, or "" when the file is shorter.
    private static string Text(string path, long offset, int count) => Head(path, offset, count) is { Length: > 0 } bytes && bytes.Length == count
        ? System.Text.Encoding.ASCII.GetString(bytes) : "";

    private static long SizeOf(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// The home computers' shared file types (and .rom and .img, which consoles share too), told apart by their headers.
    /// Guesses, which the iPhone marks for the player to check, are only made for files the player chose.
    private static GameSystem? SniffSharedFile(string path, string ext, bool strict)
    {
        switch (ext)
        {
            case "rom": return SniffRom(path, strict);
            case "img":
                // Raw disc and disk images; small .img files are boot ROMs and the like.
                if (SizeOf(path) < 160 * 1024) return null;
                var disc = SniffDisc(path);
                if (disc is GameSystem.ps1 or GameSystem.ps2 or GameSystem.cd32 or GameSystem.cdi) return disc;
                if (IsMacDiskImage(path)) return GameSystem.mac;
                // A floppy or hard disk image: a PC boot sector (55 AA at its end) and no CD file system.
                return IsPcDiskImage(path) ? GameSystem.dos : null;
            case "d88" or "88d":
                // The D88 header's media byte: 00 is a 2D disk (the X1's), 10 2DD and 20 2HD (the PC-98's).
                return Head(path, 0x1B, 1) is [0] ? GameSystem.x1 : GameSystem.pc98;
            case "sna":
                return Text(path, 0, 8) == "MV - SNA" ? GameSystem.amstradCPC : GameSystem.zxSpectrum;
            case "tap":
                if (Text(path, 0, 12) == "C64-TAPE-RAW") return GameSystem.c64;
                if (Text(path, 0, 12) == "C16-TAPE-RAW") return GameSystem.plus4;
                // A Spectrum tape opens with a 19-byte header block: 13 00, then the header flag 00.
                if (Head(path, 0, 3) is [0x13, 0x00, 0x00]) return GameSystem.zxSpectrum;
                return strict ? null : GameSystem.c64;
            case "cas":
                // Atari 8-bit tapes open with "FUJI"; the rest are MSX tapes.
                return Text(path, 0, 4) == "FUJI" ? GameSystem.atari8bit : GameSystem.msx;
            case "nib":
                // A C64 nibbler image says so; the rest are Apple II nibble images.
                return Text(path, 0, 13) == "MNIB-1541-RAW" ? GameSystem.c64 : GameSystem.appleII;
            case "fdi":
                // Disk2FDI's Amiga images say so; the rest are the PC-98's FDI.
                return Text(path, 0, 20) == "Formatted Disk Image" ? GameSystem.amiga : GameSystem.pc98;
            case "crt":
                if (Text(path, 0, 14) == "C128 CARTRIDGE") return GameSystem.c128;
                if (Text(path, 0, 15) == "VIC20 CARTRIDGE") return GameSystem.vic20;
                if (Text(path, 0, 15) == "PLUS4 CARTRIDGE" || Text(path, 0, 13) == "C16 CARTRIDGE") return GameSystem.plus4;
                return GameSystem.c64;
            case "prg":
                // The load address in the first two bytes: $1C01 the C128's BASIC, $1201 an expanded VIC-20's, $0401 the
                // PET's, $1001 an unexpanded VIC-20's or the Plus/4's (a guess). The C64's $0801 and the rest stay the C64's.
                return Head(path, 0, 2) switch
                {
                    [0x01, 0x1C] => GameSystem.c128,
                    [0x01, 0x12] => GameSystem.vic20,
                    [0x01, 0x04] => GameSystem.pet,
                    [0x01, 0x10] => strict ? null : GameSystem.vic20,
                    _ => (GameSystem?)GameSystem.c64,
                };
            case "dsk":
                // Amstrad's disk format, used by the CPC and the Spectrum +3: the CPC's sectors are numbered from C1 (data)
                // or 41 (system), the +3's from 01.
                if (Text(path, 0, 8) == "MV - CPC" || Text(path, 0, 16) == "EXTENDED CPC DSK")
                {
                    if (Head(path, 0x100 + 0x18 + 2, 1) is [var sector]) return (sector & 0xC0) != 0 ? GameSystem.amstradCPC : GameSystem.zxSpectrum;
                    return strict ? null : GameSystem.amstradCPC;
                }
                // A 140 KB DOS 3.3 or ProDOS order floppy is the Apple II's.
                if (SizeOf(path) == 143_360) return GameSystem.appleII;
                if (IsMacDiskImage(path)) return GameSystem.mac;
                return GameSystem.msx;
            default:
                return null;
        }
    }

    /// .rom is used by several consoles; the file's own header tells most of them apart (RomIdentifier.romVerdict).
    private static GameSystem? SniffRom(string path, bool strict)
    {
        // An MSX cartridge opens with "AB" at its start (or at 16 KB, for those that start at page 2).
        if (Text(path, 0, 2) == "AB" || Text(path, 0x4000, 2) == "AB") return GameSystem.msx;
        var size = SizeOf(path);
        // Jaguar cartridges carry the boot ROM's memory-width word, 04 04 04 04, at 0x400 (0x2400 with a copier header).
        if (Head(path, 0x400, 4) is [4, 4, 4, 4] || Head(path, 0x2400, 4) is [4, 4, 4, 4]) return GameSystem.jaguar;
        var head = Head(path, 0, 2);
        // ColecoVision cartridges open with AA 55 (or 55 AA for the test cartridge), and are at most 32 KB.
        if (head is [0xAA, 0x55] or [0x55, 0xAA] && size <= 32 * 1024) return GameSystem.colecoVision;
        // Intellicart .rom images open with A8.
        if (head is [0xA8, _] && size <= 256 * 1024) return GameSystem.intellivision;
        if (SegaCartridge(path) is GameSystem sega) return sega;
        // Anything else this large is a Jaguar dump without the usual header; smaller ones are most often MSX cartridges.
        if (strict) return null;
        return size >= 1 << 20 ? GameSystem.jaguar : GameSystem.msx;
    }

    /// The Master System's and Game Gear's "TMR SEGA" header, at 0x7FF0 (or 0x3FF0, 0x1FF0 in smaller cartridges). The
    /// high half of its last byte is the region: 5, 6 and 7 are Game Gear regions.
    private static GameSystem? SegaCartridge(string path)
    {
        foreach (var offset in new long[] { 0x7FF0, 0x3FF0, 0x1FF0 })
        {
            var header = Head(path, offset, 16);
            if (header.Length < 16 || System.Text.Encoding.ASCII.GetString(header, 0, 8) != "TMR SEGA") continue;
            return (header[15] >> 4) is >= 5 and <= 7 ? GameSystem.gameGear : GameSystem.masterSystem;
        }
        return null;
    }

    /// "SEGA" in the Mega Drive header's system name field at 0x100 (" SEGA" on a few).
    /// The cartridge consoles whose games are often plain .bin files, and that a folder's name can pick.
    private static readonly GameSystem[] BinCartridgeSystems =
    {
        GameSystem.genesis, GameSystem.atari2600, GameSystem.atari5200, GameSystem.atari7800, GameSystem.colecoVision,
        GameSystem.masterSystem, GameSystem.sg1000, GameSystem.intellivision,
    };

    /// The console the .bin's folder is named after: the GameSystem's own name (Kestrel Lab's Games folders) or its
    /// display name ("Atari 7800"), ignoring case, spaces and dashes.
    private static GameSystem? BinFolderSystem(string path)
    {
        static string Plain(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path) ?? "");
        if (folder.Length == 0) return null;
        var name = Plain(folder);
        foreach (var system in BinCartridgeSystems)
            if (name == Plain(system.ToString()) || name == Plain(system.Name())) return system;
        return null;
    }

    private static bool HasMegaDriveHeader(string path) => Text(path, 0x100, 4) == "SEGA" || Text(path, 0x101, 4) == "SEGA";

    /// Headerless Atari 7800 and 2600 dumps (RomIdentifier.atariCartridge). The 7800's carts end at $FFFF with the BIOS's
    /// signature check byte at $FFF9, whose low nibble is 3 or 7, and are 16 to 144 KB. 2600 carts are 2 to 32 KB with
    /// the reset vector at the end pointing into $F000-$FFFF. Sizes both use go to the 7800 only with its check byte.
    private static GameSystem? AtariCartridge(string path, long size)
    {
        if (size < 2048 || size % 1024 != 0) return null;
        var tail = Head(path, size - 8, 8);
        if (tail.Length < 8) return null;
        var kb = size / 1024;
        var check7800 = (tail[1] & 0x0F) is 3 or 7;
        var resetHigh = tail[5];
        if (kb is 48 or 64 or 128 or 144 && check7800) return GameSystem.atari7800;
        if (kb is 2 or 4 or 8 or 12 or 16 or 32 && resetHigh >= 0xF0)
            return kb is 16 or 32 && check7800 ? GameSystem.atari7800 : GameSystem.atari2600;
        if (kb is 16 or 32 && check7800) return GameSystem.atari7800;
        return null;
    }

    /// A Macintosh floppy or hard disk image: an HFS ("BD"), MFS (D2 D7) or HFS+ ("H+") volume at 1 KB, or at 1 KB past a
    /// DiskCopy 4.2 header (84 bytes).
    private static bool IsMacDiskImage(string path)
    {
        foreach (var offset in new long[] { 1024, 1024 + 84 })
            if (Head(path, offset, 2) is [0x42, 0x44] or [0xD2, 0xD7] or [0x48, 0x2B]) return true;
        return false;
    }

    /// A PC floppy or hard disk image: the boot sector ends with 55 AA, and there's no CD file system at sector 16.
    private static bool IsPcDiskImage(string path)
    {
        if (Head(path, 510, 2) is not [0x55, 0xAA]) return false;
        return Text(path, 0x8001, 5) != "CD001" && Text(path, 16 * 2352 + 16 + 1, 5) != "CD001" && Text(path, 16 * 2352 + 24 + 1, 5) != "CD001";
    }

    /// The six SuperGrafx games, by the CRC-32 Beetle SuperGrafx knows them by (mednafen's pce_fast/pce.cpp, sgx_table).
    private static readonly HashSet<uint> SuperGrafxCrcs = new() { 0xBEBFE042, 0x4C2126B0, 0x8C4588E2, 0x1F041166, 0xB486A8ED, 0x3B13AF61 };

    /// A SuperGrafx card: 256 KB to 1 MB (with or without a 512-byte copier header) and one of the six checksums.
    private static bool IsSuperGrafxCard(string path)
    {
        try
        {
            var size = SizeOf(path);
            if (size < 256 << 10 || size > (1 << 20) + 512) return false;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (SuperGrafxCrcs.Contains(Crc32.Of(file))) return true;
            if (size % 8192 != 512) return false;
            file.Position = 512;
            return SuperGrafxCrcs.Contains(Crc32.Of(file));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// A Quake folder's packs (pak0.pak, pak1.pak...) are one game, opened by the first: the others aren't taken. A pack
    /// named otherwise (a mod's) stands for itself.
    private static bool IsFirstPak(string path)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if (!stem.StartsWith("pak", StringComparison.Ordinal) || !int.TryParse(stem[3..], out var number)) return true;
        var folder = System.IO.Path.GetDirectoryName(path) ?? "";
        for (var lower = 0; lower < number; lower++)
            if (File.Exists(System.IO.Path.Combine(folder, $"pak{lower}.pak"))) return false;
        return true;
    }

    /// Quake's packs open with "PACK"; Quake II's hold pics/, players/ or env/ (Quake2.isQuake2Pak). Other games' .pak
    /// files aren't taken.
    private static GameSystem? SniffPak(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = Read(file, 0, 12);
            if (header == null || System.Text.Encoding.ASCII.GetString(header, 0, 4) != "PACK") return null;
            var offset = BitConverter.ToUInt32(header, 4);
            var length = BitConverter.ToInt32(header, 8);
            if (length <= 0) return GameSystem.quake;
            var directory = Read(file, offset, Math.Min(length, 64 * 512));
            if (directory == null) return GameSystem.quake;
            for (var index = 0; index + 64 <= directory.Length; index += 64)
            {
                var end = Array.IndexOf(directory, (byte)0, index, 56);
                var name = System.Text.Encoding.ASCII.GetString(directory, index, (end < 0 ? index + 56 : end) - index).ToLowerInvariant();
                if (name.StartsWith("pics/", StringComparison.Ordinal) || name.StartsWith("players/", StringComparison.Ordinal)
                    || name.StartsWith("env/", StringComparison.Ordinal)) return GameSystem.quake2;
            }
            return GameSystem.quake;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// File types only console and computer games use: a ZIP holding any of these is not a DOS game (DOSGames.consoleOnly).
    private static readonly HashSet<string> NotDos = new(StringComparer.OrdinalIgnoreCase)
    {
        "nes", "sfc", "smc", "gb", "gbc", "gba", "nds", "n64", "z64", "v64", "md", "gen", "smd", "sms", "gg", "sg", "pce",
        "a26", "lnx", "ngp", "ngc", "ws", "wsc", "vb", "j64", "jag", "3ds", "cia", "nsp", "xci", "nsz", "xcz", "wbfs", "rvz", "gcz", "cso",
        "pbp", "adf", "adz", "dms", "d64", "t64", "crt", "mx1", "mx2", "neo",
        "st", "msa", "stx", "atr", "xex", "tzx", "cdt", "woz", "d88", "hdm", "d98",
        "unif", "sgb", "ids", "tgc", "a78", "a52", "ngpc", "vboy", "zso",
    };

    /// A ZIP is a DOS game when it holds a program (.exe, .com or .bat) and nothing only a console runs, and isn't a game
    /// one of the engines runs (DOSGames.isGame; the engine games are unpacked and played there instead).
    private static bool IsDosZip(string path)
    {
        try
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(path);
            var program = false;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries.Take(20000))
            {
                var parts = entry.FullName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                foreach (var folder in entry.FullName.EndsWith('/') ? parts : parts[..^1]) folders.Add(folder);
                if (entry.FullName.EndsWith('/')) continue;
                var name = parts[^1];
                var ext = System.IO.Path.GetExtension(name).TrimStart('.');
                if (NotDos.Contains(ext)) return false;
                if (ext.Equals("exe", StringComparison.OrdinalIgnoreCase) || ext.Equals("com", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals("bat", StringComparison.OrdinalIgnoreCase)) program = true;
                names.Add(name);
            }
            return program && !IsEngineArchive(names, folders);
        }
        catch (Exception) { return false; }
    }

    /// Whether a ZIP's file names are an engine game's (EngineGames.system(forArchiveNames:) and extrasSystem): RPG Maker,
    /// Cave Story, Doom 3, Quake II, Quake, Wolfenstein 3D, Doom's game WADs and ScummVM's games.
    private static bool IsEngineArchive(HashSet<string> names, HashSet<string> folders)
    {
        if (names.Contains("rpg_rt.ldb")) return true;
        if (names.Contains("doukutsu.exe") && folders.Contains("data")) return true;
        if (names.Contains("pak000.pk4") || folders.Contains("baseq2") || names.Contains("pak0.pak")) return true;
        string[] wolf = { "wl6", "wl1", "sod", "sdm", "n3d" };
        string[] wads = { "doom.wad", "doom1.wad", "doom2.wad", "doomu.wad", "plutonia.wad", "tnt.wad", "heretic.wad", "heretic1.wad", "hexen.wad",
            "freedoom1.wad", "freedoom2.wad", "freedm.wad", "chex.wad" };
        string[] scumm = { "000.lfl", "00.lfl", "resource.map", "logdir", "sky.dsk", "swordres.rif", "queen.1", "queen.1c", "gamepc", "simon.gme",
            "dw.scn", "dw2.scn", "intro.stk", "packet.001", "disk1.vga", "touche.dat" };
        foreach (var name in names)
        {
            var lower = name.ToLowerInvariant();
            var ext = System.IO.Path.GetExtension(lower).TrimStart('.');
            if (lower.StartsWith("vswap.", StringComparison.Ordinal) && wolf.Contains(ext)) return true;
            if (wads.Contains(lower) || scumm.Contains(lower) || ext is "scummvm" or "he0" or "la0" or "clu") return true;
            if (ext == "000" && names.Contains(System.IO.Path.ChangeExtension(lower, ".001"))) return true;
        }
        return false;
    }

    // MARK: The later batches' discs

    /// The track types of a cue sheet, in order ("MODE1/2352", "AUDIO", ...).
    private static List<string> CueTrackTypes(string cue)
    {
        if (SizeOf(cue) >= 1 << 20) return new List<string>();
        return File.ReadLines(cue, System.Text.Encoding.Latin1).Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(words => words.Length >= 3 && words[0].Equals("TRACK", StringComparison.OrdinalIgnoreCase))
            .Select(words => words[2].ToUpperInvariant()).ToList();
    }

    /// A PC-FX disc's first data sector opens with "PC-FX:Hu_CD-ROM" (mednafen's pcfx.cpp looks for the same mark). The
    /// first Mode 1 track's offset in its file is its INDEX 01 time, in sectors of the track's own size (isPCFXCue).
    private static bool IsPcfxCue(string cue)
    {
        if (SizeOf(cue) >= 1 << 20) return false;
        string? file = null;
        int? sectorBytes = null;
        foreach (var raw in File.ReadLines(cue, System.Text.Encoding.Latin1))
        {
            var line = raw.Trim();
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            var keyword = words[0].ToUpperInvariant();
            if (keyword == "FILE")
            {
                // FILE "name with spaces.bin" BINARY
                var quote = line.IndexOf('"');
                var close = quote >= 0 ? line.IndexOf('"', quote + 1) : -1;
                file = close > quote ? line[(quote + 1)..close] : words.Length >= 2 ? words[1] : null;
                sectorBytes = null;
            }
            else if (keyword == "TRACK" && words.Length >= 3)
            {
                var type = words[2].ToUpperInvariant();
                sectorBytes = type.StartsWith("MODE1", StringComparison.Ordinal) ? type.EndsWith("2048", StringComparison.Ordinal) ? 2048 : 2352 : null;
            }
            else if (keyword == "INDEX" && words.Length >= 3 && words[1] == "01" && sectorBytes is int bytes && file != null)
            {
                var parts = words[2].Split(':');
                if (parts.Length != 3 || file.Contains('/') || file.Contains('\\')
                    || !int.TryParse(parts[0], out var minutes) || !int.TryParse(parts[1], out var seconds) || !int.TryParse(parts[2], out var frames)) return false;
                var sector = (minutes * 60 + seconds) * 75 + frames;
                var track = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(cue) ?? "", file);
                return Text(track, (long)sector * bytes + (bytes == 2352 ? 16 : 0), 15) == "PC-FX:Hu_CD-ROM";
            }
        }
        return false;
    }

    /// A Neo Geo CD keeps IPL.TXT in the root directory of the ISO 9660 data track that opens the disc (as rcheevos finds
    /// it). `sectorBytes` is 2048 for a cooked track and 2352 for a raw one (hasNeoGeoBootFile).
    private static bool HasNeoGeoBootFile(string track, int sectorBytes)
    {
        try
        {
            using var file = File.OpenRead(track);
            var data = sectorBytes == 2352 ? 16 : 0;
            var descriptor = Read(file, 16L * sectorBytes + data, 2048);
            if (descriptor == null || descriptor[0] != 1 || System.Text.Encoding.ASCII.GetString(descriptor, 1, 5) != "CD001") return false;
            return FindRootFile(file, descriptor, sectorBytes, data, "IPL.TXT") != null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// A CloneCD sheet: taken only for the Saturn, the PC Engine CD and the PC-FX, whose cores open them. Its image is the
    /// .img beside it, in raw 2352-byte sectors.
    private static GameSystem? SniffCloneCd(string ccd)
    {
        try
        {
            if (SizeOf(ccd) >= 1 << 20) return null;
            var image = System.IO.Path.ChangeExtension(ccd, ".img");
            if (!File.Exists(image)) return null;
            if (Text(image, 0, 16) == "SEGA SEGASATURN " || Text(image, 16, 16) == "SEGA SEGASATURN ") return GameSystem.saturn;
            var text = File.ReadAllText(ccd, System.Text.Encoding.Latin1);
            // The first Mode 1 track's INDEX 1 is a sector number in the image (isPCFXCloneCD).
            var inDataTrack = false;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim().ToUpperInvariant();
                if (line.StartsWith('[')) { inDataTrack = false; continue; }
                if (line == "MODE=1") { inDataTrack = true; continue; }
                if (inDataTrack && line.StartsWith("INDEX 1=", StringComparison.Ordinal) && long.TryParse(line[8..].Trim(), out var sector))
                {
                    if (Text(image, sector * 2352 + 16, 15) == "PC-FX:Hu_CD-ROM") return GameSystem.pcfx;
                    break;
                }
            }
            // A first track of audio: a PC Engine CD.
            return System.Text.RegularExpressions.Regex.IsMatch(text, @"(?i)\[TRACK 1\]\s*MODE=0") ? GameSystem.pcEngine : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// A .md file is a Mega Drive image unless it reads as text (a Markdown document beside a game).
    /// A console's BIOS dump kept as .bin (PlayStation SCPH files, PS2 BIOS): not a game. Told by its size (512 KiB or
    /// 4 MiB) with no Mega Drive header, and either a BIOS-like name or Sony's copyright near the start.
    public static bool IsSystemFile(string path)
    {
        try
        {
            if (!path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) return false;
            var size = new FileInfo(path).Length;
            if (size is not (512 * 1024 or 4 * 1024 * 1024)) return false;
            var head = Read(path, 0, 0x10000);
            if (head.Length > 0x104 && head[0x100] == 'S' && head[0x101] == 'E' && head[0x102] == 'G' && head[0x103] == 'A') return false;
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"scph|bios|ps1_rom|psxonpsp|sega_10|mpr-1793", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
            return System.Text.Encoding.ASCII.GetString(head).Contains("Sony Computer Entertainment", StringComparison.Ordinal);
        }
        catch (Exception) { return false; }
    }

    private static bool IsMegaDriveImage(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var prefix = new byte[512];
            var read = file.Read(prefix, 0, prefix.Length);
            if (read == 0) return false;
            if (read >= 0x104 && prefix[0x100] == 'S' && prefix[0x101] == 'E' && prefix[0x102] == 'G' && prefix[0x103] == 'A') return true;
            if (read >= 2 && ((prefix[0] == 0xff && prefix[1] == 0xfe) || (prefix[0] == 0xfe && prefix[1] == 0xff))) return false;
            return prefix.Take(read).Any(b => b == 0x7f || (b < 0x20 && b != 0x09 && b != 0x0a && b != 0x0d));
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }
}
