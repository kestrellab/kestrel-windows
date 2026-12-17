using Kestrel.Models;

namespace Kestrel.Emulation;

/// Which core runs a console that has more than one (iOS CoreChoice.swift and AlternateCores.swift): Settings holds a
/// default for each such console (AppSettings.CoreDefaults), and each game can choose its own (GamePreferences.Core). A
/// game with no choice of its own follows the console's default, so a game added later starts on that default too; with
/// neither, it starts on the console's automatic pick, the core it always had (CoreCatalog).
///
/// A choice a game file can't run on falls back to the automatic pick: a file type the core doesn't open, or a BIOS it
/// needs and System files lacks (Beetle PSX's scph5500/5501/5502.bin, Beetle Lynx's lynxboot.img, JollyCV's
/// colecovision.rom, Beetle Saturn's and PCSX2's BIOS).
///
/// Cores are named as CoreCatalog names them: the DLL's file name without ".dll" ("fceumm_libretro"). Only cores whose
/// DLL is in this copy's cores folder are offered.
public static class CoreChoice
{
    /// The consoles with a choice, in the order Settings lists them.
    public static readonly GameSystem[] Consoles =
    {
        GameSystem.nes, GameSystem.snes, GameSystem.gb, GameSystem.gbc, GameSystem.gba, GameSystem.nds, GameSystem.ps1,
        GameSystem.pcEngine, GameSystem.lynx, GameSystem.colecoVision, GameSystem.saturn, GameSystem.ps2,
    };

    /// The alternative cores (cores/build-core-alternates.sh). Each game keeps the files they write to the save directory
    /// under the game's name (DeSmuME's .dsv saves, Beetle PSX's second memory card, the Famicom Disk System's disk
    /// writes...) in a save folder of its own, as on iPhone (alternatesSaveFolder). Battery saves the core hands over in
    /// memory stay the app's own, as for every core.
    public static readonly HashSet<string> AlternateCores = new()
    {
        "fceumm_libretro", "nestopia_libretro", "bsnes_libretro", "gpsp_libretro", "gambatte_libretro", "swanstation_libretro",
        "mednafen_psx_hw_libretro", "desmume_libretro", "geargrafx_libretro", "mednafen_lynx_libretro", PokeDaisy.Core,
    };

    /// Cores offered only for the games made for them (Options(game)), never as a console's default nor online: PokeDaisy,
    /// for Pokémon games.
    private static readonly HashSet<string> GameOnlyCores = new() { PokeDaisy.Core };

    /// Consoles with more than one core in this copy, in Settings' order.
    public static IReadOnlyList<GameSystem> Systems => Consoles.Where(Supports).ToList();

    public static bool Supports(GameSystem system) => Options(system).Count > 1;

    /// The cores this copy has for a console, the automatic pick's usual core first. Name and Summary are for the player.
    /// Cores made for some games only (GameOnlyCores) are left out: Options(game) has them.
    public static IReadOnlyList<(string Core, string Name, string Summary)> Options(GameSystem system) =>
        AllOptions(system).Where(option => Present(option.Core) && !GameOnlyCores.Contains(option.Core)).ToList();

    /// The cores a game can choose from: the console's, and those made for this game (PokeDaisy for a Pokémon game).
    public static IReadOnlyList<(string Core, string Name, string Summary)> Options(Game game) =>
        AllOptions(game.System).Where(option => Present(option.Core) && (!GameOnlyCores.Contains(option.Core) || MadeFor(option.Core, game))).ToList();

    /// Whether a game has more than one core to choose from.
    public static bool Supports(Game game) => Options(game).Count > 1;

    private static bool MadeFor(string core, Game game) => core == PokeDaisy.Core ? PokeDaisy.IsCompanionGame(game) : true;

    private static (string Core, string Name, string Summary)[] AllOptions(GameSystem system) => system switch
    {
        GameSystem.nes => new[]
        {
            ("mesen_libretro", "Mesen", "The most accurate."),
            ("fceumm_libretro", "FCEUmm", "Light and fast, with the most unusual and unlicensed cartridge boards."),
            ("nestopia_libretro", "Nestopia UE", "Accurate and light."),
        },
        GameSystem.snes => new[]
        {
            ("mesens_libretro", "Mesen-S", "Accurate, with every add-on chip."),
            ("bsnes_libretro", "bsnes", "Near's accurate engine, with HD Mode 7 for sharper 3D-style maps. Heavier."),
        },
        GameSystem.gb or GameSystem.gbc => new[]
        {
            ("mgba_libretro", "mGBA", "Fast and accurate."),
            ("sameboy_libretro", "SameBoy", "The most accurate Game Boy engine, with Super Game Boy borders and colours. A little heavier."),
            ("gambatte_libretro", "Gambatte", "Accurate and very light."),
            (PokeDaisy.Core, "PokeDaisy", "mGBA with PokeDaisy's companion beside the game: party, Pokédex, map, bag and battle hints, and a widescreen overworld. Click the companion with the mouse. For Pokémon games only, and not for online play: rooms use mGBA. " + PokeDaisy.Attribution + "."),
        },
        GameSystem.gba => new[]
        {
            ("mgba_libretro", "mGBA", "Accurate."),
            ("gpsp_libretro", "gpSP", "Lighter, with its recompiler on a PC; less accurate. Uses its own BIOS unless yours is in System files."),
            (PokeDaisy.Core, "PokeDaisy", "mGBA with PokeDaisy's companion beside the game: party, Pokédex, map, bag and battle hints, and a widescreen overworld. Click the companion with the mouse. For Pokémon games only, and not for online play: rooms use mGBA. " + PokeDaisy.Attribution + "."),
        },
        GameSystem.nds => new[]
        {
            ("melonds_libretro", "melonDS", "Accurate and the faster of the two."),
            ("desmume_libretro", "DeSmuME", "The other DS engine, for games melonDS gets wrong. Runs with its recompiler on a PC."),
        },
        GameSystem.ps1 => new[]
        {
            ("pcsx_rearmed_libretro", "PCSX ReARMed", "Fast, with its recompiler on a PC."),
            ("swanstation_libretro", "SwanStation", "Accurate, with its recompiler and drawn with the GPU on a PC; runs without a BIOS (built-in OpenBIOS) if yours isn't in System files."),
            ("mednafen_psx_hw_libretro", "Beetle PSX HW", "Mednafen's accurate engine, drawn with the GPU, with its Lightrec recompiler on a PC. Needs scph5500/5501/5502.bin in System files. The heaviest."),
        },
        GameSystem.pcEngine => new[]
        {
            ("mednafen_pce_fast_libretro", "Beetle PCE Fast", "Mednafen tuned for speed; HuCards and CDs."),
            ("mednafen_supergrafx_libretro", "Beetle SuperGrafx", "Mednafen with the SuperGrafx chips as well; HuCards and CDs."),
            ("geargrafx_libretro", "Geargrafx", "Accurate, for HuCards and CDs (.cue and .chd). CDs need syscard1–3.pce."),
        },
        GameSystem.lynx => new[]
        {
            ("handy_libretro", "Handy", "Runs without a boot ROM."),
            ("mednafen_lynx_libretro", "Beetle Lynx", "Mednafen's version of Handy. Needs your lynxboot.img in System files."),
        },
        GameSystem.colecoVision => new[]
        {
            ("gearcoleco_libretro", "Gearcoleco", "Accurate, with the Super Game Module."),
            ("jollycv_libretro", "JollyCV", "Accurate and light, with the Super Game Module."),
        },
        GameSystem.saturn => new[]
        {
            ("mednafen_saturn_libretro", "Beetle Saturn", "The most accurate, with its SH-2 and DSP recompilers on a PC. Needs your Saturn BIOS in System files; doesn't open .iso images."),
            ("yabause_libretro", "Yabause", "Lighter, and runs without a BIOS (built-in stand-in). Fewer games run correctly."),
        },
        GameSystem.ps2 => new[]
        {
            ("pcsx2_libretro", "PCSX2", "The most compatible and fastest, with its recompilers. Needs your PS2 BIOS in System files."),
            ("play_libretro", "Play!", "Runs without a BIOS. Slower than PCSX2, and fewer games are playable."),
        },
        _ => Array.Empty<(string, string, string)>(),
    };

    /// The automatic pick, for consoles where it depends on the BIOS or the file; null where the first core is the default.
    public static string? AutomaticSummary(GameSystem system) => system switch
    {
        GameSystem.saturn => "Beetle Saturn when your Saturn BIOS is in System files, otherwise Yabause. .iso images always use Yabause.",
        GameSystem.ps2 => "PCSX2 when your PS2 BIOS is in System files, otherwise Play!.",
        _ => null,
    };

    /// What switching cores does to a game's saves.
    public static string SwitchNote(GameSystem system) => system switch
    {
        GameSystem.nds => "Save states from the other core won't load. DeSmuME keeps a game's saves in a file of its own, so in-game saves made on one core don't show on the other; switching back finds them again.",
        GameSystem.saturn => "Save states from the other core won't load. Each core keeps the Saturn's save memory in its own file, so in-game saves made on one core don't show on the other; switching back finds them again.",
        GameSystem.ps2 => "Save states from the other core won't load. Each core keeps its own memory cards, so in-game saves made on one core may not show on the other; switching back finds them again.",
        _ => "Save states from the other core won't load. Battery saves (the game's own saves) carry over.",
    };

    /// A core's name for the player, for this console.
    public static string Name(string core, GameSystem system) =>
        AllOptions(system).FirstOrDefault(option => option.Core == core).Name ?? core;

    // MARK: Defaults

    /// Settings' default for the console; null is Automatic (or the first core where there is no automatic pick).
    public static string? SystemDefault(GameSystem system)
    {
        if (AppSettings.Shared is not { } settings || !settings.CoreDefaults.TryGetValue(system.ToString(), out var core)) return null;
        return IsOption(system, core) ? core : null;
    }

    /// Sets Settings' default for the console and saves the settings; null (or a core this copy doesn't have) goes back
    /// to Automatic.
    public static void SetSystemDefault(GameSystem system, string? core)
    {
        var settings = AppSettings.Shared ?? AppSettings.Load();
        if (core != null && IsOption(system, core)) settings.CoreDefaults[system.ToString()] = core;
        else settings.CoreDefaults.Remove(system.ToString());
        settings.Save();
    }

    /// The title of Settings' default, for "Use default (...)".
    public static string DefaultTitle(GameSystem system)
    {
        if (SystemDefault(system) is string core) return Name(core, system);
        if (AutomaticSummary(system) != null) return "Automatic";
        return Options(system).FirstOrDefault().Name ?? "";
    }

    // MARK: The core a game starts on

    /// The core this game asked for: its own choice (GamePreferences.Core), then Settings' default. Null is Automatic.
    public static string? Requested(Game game, GamePreferences? preferences = null)
    {
        if (!Supports(game.System)) return null;
        var own = (preferences ?? GamePreferences.For(game.Id)).Core;
        if (own != null && (IsOption(game.System, own) || GameOnlyCores.Contains(own) && Present(own) && MadeFor(own, game))) return own;
        return SystemDefault(game.System);
    }

    /// Online play: the core a friend's game is played on, while this PC joins it with a different default. It's for
    /// that game and that session only, and only when this PC has the core and it runs the game; the player's own choice
    /// is kept, so a faster default stays the default everywhere else.
    public static (Guid Game, string Core)? ForOnline { get; set; }

    /// Hosting: options the core starts with for that online game only, to play as its shared build (NetplayBuilds.SharedMode).
    public static (Guid Game, IReadOnlyDictionary<string, string> Options)? OptionsForOnline { get; set; }

    /// Joining: the host plays a core's shared build that runs from a copy of its own (NetplayBuilds.SharedDll), for
    /// this game and session only.
    public static Guid? SharedForOnline { get; set; }

    /// The core the game will run on, by name (the DLL without ".dll"; CoreCatalog.CorePath(game) is its path): its own
    /// choice, else the console's default, else the automatic pick. A choice the file can't run on gives the automatic
    /// pick. Null when this build has no core for the console.
    public static string? For(Game game, GamePreferences? preferences = null)
    {
        var file = new Lazy<string>(() => PlayedFile(game));
        if (ForOnline is { } online && online.Game == game.Id && CanRun(online.Core, file.Value)) return online.Core;
        var automatic = Automatic(game, file);
        if (!Supports(game.System)) return automatic;
        return Requested(game, preferences) is string chosen && CanRun(chosen, file.Value) && MadeFor(chosen, game) ? chosen : automatic;
    }

    /// False for a core that can't open this game's file or is missing a BIOS it can't do without.
    public static bool CanRun(string core, Game game) => CanRun(core, PlayedFile(game)) && MadeFor(core, game);

    /// The automatic pick: CoreCatalog's core for the console, the engine a free game or Quake II needs. The Saturn's
    /// follows the iPhone's: Beetle Saturn with the player's BIOS, otherwise (and for .iso images, which it doesn't open)
    /// Yabause, which needs none.
    private static string? Automatic(Game game, Lazy<string> file)
    {
        if (game.System == GameSystem.saturn && Present("yabause_libretro")
            && (SystemFile.SaturnBios.Installed.Count == 0 || Extension(file.Value) == "iso"))
            return "yabause_libretro";
        return CoreCatalog.AutomaticCoreName(game);
    }

    private static bool CanRun(string core, string file)
    {
        if (!Present(core)) return false;
        var ext = Extension(file);
        if (Extensions(core) is { } extensions)
        {
            if (!extensions.Contains(ext)) return false;
            // A playlist is checked by the discs it lists.
            if (ext == "m3u" && PlaylistEntries(file).Any(entry => !extensions.Contains(entry))) return false;
        }
        return core switch
        {
            // Beetle PSX has no BIOS of its own.
            "mednafen_psx_hw_libretro" => InSystem(BeetlePsxBios),
            // Beetle Lynx needs the Lynx boot ROM; Handy runs without it.
            "mednafen_lynx_libretro" => InSystem("lynxboot.img"),
            // JollyCV's ColecoVision needs the console's BIOS (cores/patches/jollycv-0001 reads colecovision.rom). Only
            // asked for the ColecoVision: JollyCV is the CreatiVision's and My Vision's only core, so there is no choice.
            "jollycv_libretro" => InSystem("colecovision.rom", "coleco.rom"),
            "mednafen_saturn_libretro" => SystemFile.SaturnBios.Installed.Count > 0 && ext != "iso",
            "pcsx2_libretro" => SystemFile.Ps2Bios.Installed.Count > 0,
            _ => true,
        };
    }

    /// The PS1 BIOS names Beetle PSX opens (scph5500.bin for Japanese games, scph5501.bin American, scph5502.bin European).
    public static readonly string[] BeetlePsxBios = { "scph5500.bin", "scph5501.bin", "scph5502.bin" };

    /// The extensions a core opens, where it opens fewer than the console's automatic pick; null where it opens them all.
    private static HashSet<string>? Extensions(string core) => core switch
    {
        "swanstation_libretro" => new() { "exe", "psexe", "cue", "bin", "img", "iso", "chd", "pbp", "ecm", "mds", "m3u" },
        "mednafen_psx_hw_libretro" => new() { "exe", "cue", "toc", "ccd", "m3u", "pbp", "chd", "bin", "img", "iso" },
        "bsnes_libretro" => new() { "sfc", "smc", "bs" },
        "desmume_libretro" => new() { "nds", "ids", "bin" },
        "geargrafx_libretro" => new() { "pce", "sgx", "cue", "chd" },
        "mednafen_lynx_libretro" => new() { "lnx", "lyx", "o" },
        // JollyCV as the ColecoVision's second core: not .ddp tapes (ADAM).
        "jollycv_libretro" => new() { "col", "cv", "rom", "bin" },
        _ => null,
    };

    /// The file that plays: a zipped game is judged by the file inside.
    private static string PlayedFile(Game game) =>
        Archives.IsArchive(game.Path) && game.System != GameSystem.dos && Archives.GameInside(game.Path) is { } inside
            ? Path.Combine(Path.GetDirectoryName(game.Path) ?? "", Path.GetFileName(inside.entry))
            : game.Path;

    private static string Extension(string file) => Path.GetExtension(file).TrimStart('.').ToLowerInvariant();

    /// The extensions of the files an .m3u playlist lists, lowercased.
    private static IEnumerable<string> PlaylistEntries(string playlist)
    {
        try
        {
            return File.ReadAllLines(playlist)
                .Select(line => line.Trim().TrimStart('﻿'))
                .Where(line => line.Length > 0 && !line.StartsWith('#'))
                .Select(Extension)
                .ToList();
        }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private static bool InSystem(params string[] names) => names.Any(name => File.Exists(Path.Combine(AppPaths.SystemFiles, name)));

    private static bool IsOption(GameSystem system, string core) => Options(system).Any(option => option.Core == core);

    /// Only a plain core name (letters, digits, '_' and '-') is looked for, so no name can point outside the cores folder.
    private static bool Present(string core) =>
        core.Length is > 0 and <= 64 && core.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
        && File.Exists(Path.Combine(AppPaths.Cores, core + ".dll"));
}
