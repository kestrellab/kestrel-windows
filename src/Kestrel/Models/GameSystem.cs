using System.Text.Json.Serialization;

namespace Kestrel.Models;

/// Every system of the iOS app (Texel/Models/GameSystem.swift), declared in the iPhone's order with the PC-only systems
/// beside their neighbours. The JSON names are the Swift raw values, so the sync catalog and library files match the
/// iPhone's. Systems are only ever added at the end (the enum is serialised by name, but the order is kept anyway); tab
/// order is `GameSystems.TabOrder`. Everything the later batches need is in MoreSystems.cs.
[JsonConverter(typeof(JsonStringEnumConverter<GameSystem>))]
public enum GameSystem
{
    atari2600, nes, sg1000, masterSystem, snes, pcEngine, genesis, segaCD, gb, lynx, jaguar, gameGear, virtualBoy, gbc, ngp,
    wonderSwan, n64, saturn, ps1, gba, ps2, gamecube, nds, psp, wii, xbox360, ps3, n3ds, vita, wiiu, dreamcast, nintendoSwitch, nintendoSwitch2,
    arcade, neoGeo, neoGeoCD,
    // The second batch of consoles.
    intellivision, colecoVision, atari5200, atari7800, pcfx, pokemonMini,
    // Home computers, then the second set of them.
    msx, c64, amiga, dos,
    pet, appleII, atari8bit, vic20, zx81, zxSpectrum, x1, pc98, amstradCPC, plus4, mac, c128, atariST,
    // The third batch, the fantasy consoles, the fourth batch and the fantasy consoles added with it (ThirdBatch.swift).
    channelF, odyssey2, gameAndWatch, vectrex, superCassetteVision, superGrafx, supervision, megaDuck, cd32, naomi, atomiswave,
    pico8, tic80, wasm4, lowResNX, arduboy, uzebox, vircon32, lutro, chip8,
    cdi, creatiVision, myVision, vmu, hyperScan, playdia,
    microW8, gameTank, uxn,
    // Game engines.
    scummvm, doom, quake, wolf3d, caveStory, rpgMaker,
    // The extras batch (ExtrasBatch.swift): computers, consoles, then engines.
    fmTowns, bbcMicro, commanderX16, pcXT, p2000t, bk, enterprise,
    cassetteVision, ti83, dice,
    doom3, quake2, freeGames, gameMusic,
    // PC only: the original Xbox (xemu), placed beside the Xbox 360 in the tabs.
    xbox,
    // Old iPhone and iPod touch games (iPhone OS 2 to 4) through touchHLE, on every app; placed after the PS Vita.
    iphoneOS,
}

public static class GameSystems
{
    /// Every system in tab order, as the iPhone's GameSystem.tabOrder: the later batches each moved to its place by
    /// release (MoreSystems.BuildTabOrder).
    public static readonly GameSystem[] TabOrder = MoreSystems.BuildTabOrder();

    public static string RawValue(this GameSystem system) => system.ToString();

    public static GameSystem? FromRawValue(string raw) => Enum.TryParse<GameSystem>(raw, false, out var system) ? system : null;

    public static string Name(this GameSystem system) => system switch
    {
        GameSystem.dreamcast => "Dreamcast",
        GameSystem.nes => "NES",
        GameSystem.sg1000 => "SG-1000",
        GameSystem.masterSystem => "Master System",
        GameSystem.gameGear => "Game Gear",
        GameSystem.atari2600 => "Atari 2600",
        GameSystem.lynx => "Lynx",
        GameSystem.jaguar => "Jaguar",
        GameSystem.virtualBoy => "Virtual Boy",
        GameSystem.ngp => "Neo Geo Pocket",
        GameSystem.wonderSwan => "WonderSwan",
        GameSystem.snes => "Super NES",
        GameSystem.pcEngine => "PC Engine",
        GameSystem.genesis => "Genesis",
        GameSystem.segaCD => "Sega CD",
        GameSystem.gb => "Game Boy",
        GameSystem.gbc => "Game Boy Color",
        GameSystem.n64 => "Nintendo 64",
        GameSystem.saturn => "Sega Saturn",
        GameSystem.ps1 => "PlayStation",
        GameSystem.gba => "Game Boy Advance",
        GameSystem.ps2 => "PlayStation 2",
        GameSystem.gamecube => "GameCube",
        GameSystem.nds => "Nintendo DS",
        GameSystem.psp => "PSP",
        GameSystem.wii => "Wii",
        GameSystem.xbox360 => "Xbox 360",
        GameSystem.xbox => "Xbox",
        GameSystem.iphoneOS => "iPhone OS",
        GameSystem.ps3 => "PlayStation 3",
        GameSystem.n3ds => "Nintendo 3DS",
        GameSystem.vita => "PlayStation Vita",
        GameSystem.wiiu => "Wii U",
        GameSystem.nintendoSwitch => "Nintendo Switch",
        GameSystem.nintendoSwitch2 => "Nintendo Switch 2",
        GameSystem.arcade => "Arcade",
        GameSystem.neoGeo => "Neo Geo",
        GameSystem.neoGeoCD => "Neo Geo CD",
        _ => MoreSystems.Name(system) ?? system.ToString(),
    };

    /// Short tag for chips, tiles and the overlay.
    public static string Tag(this GameSystem system) => system switch
    {
        GameSystem.dreamcast => "DC",
        GameSystem.nes => "NES",
        GameSystem.sg1000 => "SG",
        GameSystem.masterSystem => "SMS",
        GameSystem.gameGear => "GG",
        GameSystem.atari2600 => "2600",
        GameSystem.lynx => "LYNX",
        GameSystem.jaguar => "JAG",
        GameSystem.virtualBoy => "VB",
        GameSystem.ngp => "NGP",
        GameSystem.wonderSwan => "WS",
        GameSystem.snes => "SNES",
        GameSystem.pcEngine => "PCE",
        GameSystem.genesis => "GEN",
        GameSystem.segaCD => "SCD",
        GameSystem.gb => "GB",
        GameSystem.gbc => "GBC",
        GameSystem.n64 => "N64",
        GameSystem.saturn => "SAT",
        GameSystem.ps1 => "PS1",
        GameSystem.gba => "GBA",
        GameSystem.ps2 => "PS2",
        GameSystem.gamecube => "GC",
        GameSystem.nds => "DS",
        GameSystem.psp => "PSP",
        GameSystem.wii => "WII",
        GameSystem.xbox360 => "X360",
        GameSystem.xbox => "XBOX",
        GameSystem.iphoneOS => "IOS",
        GameSystem.ps3 => "PS3",
        GameSystem.n3ds => "3DS",
        GameSystem.vita => "VITA",
        GameSystem.wiiu => "WII U",
        GameSystem.nintendoSwitch => "SWITCH",
        GameSystem.nintendoSwitch2 => "SWITCH 2",
        GameSystem.arcade => "ARCADE",
        GameSystem.neoGeo => "NEO GEO",
        GameSystem.neoGeoCD => "NGCD",
        _ => MoreSystems.Tag(system) ?? system.ToString().ToUpperInvariant(),
    };

    /// Width over height of this system's retail box.
    public static double BoxAspect(this GameSystem system) => system switch
    {
        GameSystem.snes or GameSystem.n64 => 1.4,
        GameSystem.gb or GameSystem.gbc or GameSystem.gba or GameSystem.ps1 or GameSystem.dreamcast or GameSystem.segaCD or GameSystem.pcEngine => 1.0,
        GameSystem.nds or GameSystem.n3ds => 1.1,
        GameSystem.lynx or GameSystem.ngp or GameSystem.wonderSwan => 0.78,
        GameSystem.psp => 0.58,
        // Switch covers come from SteamGridDB at 600×900, so the tile takes that shape and the cover fills it.
        GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 => 600.0 / 900.0,
        GameSystem.neoGeoCD => 1.0,
        GameSystem.ps3 => 0.79,
        _ => MoreSystems.BoxAspect(system) ?? 0.71,
    };

    /// GameSystem.supportsSaveStates, with the PC-only systems whose emulators run outside Kestrel Lab. The later
    /// batches' engines that keep no states are listed in MoreSystems.WithoutStates.
    public static bool SupportsSaveStates(this GameSystem system) =>
        system != GameSystem.wiiu && system != GameSystem.vita && system != GameSystem.nintendoSwitch && system != GameSystem.nintendoSwitch2
        && system != GameSystem.xbox360 && system != GameSystem.xbox && system != GameSystem.ps3 && system != GameSystem.iphoneOS && !MoreSystems.WithoutStates.Contains(system);

    /// Home computers: a keyboard, disks to change, and for some a mouse (GameSystem.isComputer).
    public static bool IsComputer(this GameSystem system) => MoreSystems.FirstComputers.Contains(system) || MoreSystems.SecondComputers.Contains(system);

    /// Game engines: the game is its own data files, played on a re-creation of its engine (GameSystem.isEngine).
    public static bool IsEngine(this GameSystem system) => MoreSystems.FirstEngines.Contains(system) || MoreSystems.ExtrasEngines.Contains(system);

    /// Machines made for new games (GameSystem.isFantasy).
    public static bool IsFantasy(this GameSystem system) => MoreSystems.FantasyConsoles.Contains(system);

    /// Computers whose games are played with a mouse as often as a joystick (GameSystem.usesMouse).
    public static bool UsesMouse(this GameSystem system) => system is GameSystem.amiga or GameSystem.dos or GameSystem.atariST or GameSystem.mac
        or GameSystem.pc98 or GameSystem.fmTowns;

    /// Systems with a keyboard: the computers, and ScummVM, whose games ask for names and take keys of their own
    /// (GameSystem.hasKeyboard).
    public static bool HasKeyboard(this GameSystem system) => system.IsComputer() || system == GameSystem.scummvm;

    /// How many players' pads the core reads (GameSystem.controllerPortCount). The PC-only systems take four.
    public static int ControllerPortCount(this GameSystem system) => system switch
    {
        GameSystem.wiiu => 5, // One Wii U GamePad and up to four Pro Controllers.
        GameSystem.dreamcast or GameSystem.gamecube or GameSystem.wii or GameSystem.n64 => 4,
        GameSystem.xbox360 or GameSystem.xbox or GameSystem.ps3 or GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 => 4,
        GameSystem.atari2600 or GameSystem.nes or GameSystem.sg1000 or GameSystem.masterSystem or GameSystem.snes or GameSystem.pcEngine or GameSystem.genesis
            or GameSystem.segaCD or GameSystem.jaguar or GameSystem.saturn or GameSystem.ps1 or GameSystem.ps2 or GameSystem.arcade or GameSystem.neoGeo
            or GameSystem.neoGeoCD => 2,
        GameSystem.intellivision or GameSystem.colecoVision or GameSystem.atari5200 or GameSystem.atari7800 or GameSystem.pcfx => 2,
        // Two joystick ports; DOS games read one pad through DOSBox Pure's mapper.
        GameSystem.msx or GameSystem.c64 or GameSystem.amiga => 2,
        GameSystem.atari8bit or GameSystem.zxSpectrum or GameSystem.x1 or GameSystem.amstradCPC or GameSystem.plus4 or GameSystem.c128 or GameSystem.atariST => 2,
        GameSystem.channelF or GameSystem.odyssey2 or GameSystem.vectrex or GameSystem.superCassetteVision or GameSystem.superGrafx or GameSystem.cd32
            or GameSystem.naomi or GameSystem.atomiswave or GameSystem.uzebox or GameSystem.pico8 or GameSystem.lutro => 2,
        GameSystem.tic80 or GameSystem.wasm4 or GameSystem.vircon32 => 4,
        GameSystem.cdi or GameSystem.creatiVision or GameSystem.hyperScan or GameSystem.microW8 or GameSystem.gameTank => 2,
        GameSystem.cassetteVision or GameSystem.dice or GameSystem.commanderX16 or GameSystem.enterprise or GameSystem.bbcMicro or GameSystem.fmTowns => 2,
        GameSystem.freeGames => 4,
        _ => 1,
    };

    /// The systems whose cores keep states small enough for continuous capture (the iPhone's GameSystem.supportsRewind):
    /// the cartridge consoles and 8-bit computers with states of a few to a few hundred kilobytes.
    public static bool RewindsCheaply(this GameSystem system) => system is
        GameSystem.nes or GameSystem.snes or GameSystem.genesis or GameSystem.gb or GameSystem.gbc or GameSystem.gba or GameSystem.ps1 or GameSystem.nds
        or GameSystem.sg1000 or GameSystem.masterSystem or GameSystem.gameGear or GameSystem.pcEngine
        or GameSystem.atari2600 or GameSystem.lynx or GameSystem.ngp or GameSystem.wonderSwan or GameSystem.virtualBoy or GameSystem.neoGeo
        or GameSystem.atari7800 or GameSystem.atari5200 or GameSystem.colecoVision or GameSystem.intellivision or GameSystem.pokemonMini
        or GameSystem.msx or GameSystem.c64
        or GameSystem.pet or GameSystem.vic20 or GameSystem.zx81 or GameSystem.zxSpectrum or GameSystem.amstradCPC or GameSystem.atari8bit or GameSystem.plus4
        or GameSystem.c128
        or GameSystem.channelF or GameSystem.odyssey2 or GameSystem.vectrex or GameSystem.supervision or GameSystem.megaDuck or GameSystem.superGrafx
        or GameSystem.chip8
        or GameSystem.creatiVision or GameSystem.myVision or GameSystem.gameTank;

    // MARK: Colours

    /// The consoles the hue arc was first laid out for, in their order (GameSystem.firstConsoles).
    private static readonly GameSystem[] FirstConsoles =
    {
        GameSystem.nes, GameSystem.snes, GameSystem.genesis, GameSystem.gb, GameSystem.gbc, GameSystem.n64, GameSystem.ps1,
        GameSystem.gba, GameSystem.ps2, GameSystem.gamecube, GameSystem.nds, GameSystem.psp, GameSystem.wii, GameSystem.n3ds,
        GameSystem.vita, GameSystem.wiiu, GameSystem.dreamcast, GameSystem.nintendoSwitch,
    };

    /// Each console's place on the arc, computed exactly as GameSystem.hueIndex does: a walk over the systems in
    /// declaration order (allCases) for the first block, then the later consoles placed by hand between their neighbours
    /// (MoreSystems.PlaceHues).
    private static readonly Dictionary<GameSystem, double> HueIndex = BuildHueIndex();

    private static Dictionary<GameSystem, double> BuildHueIndex()
    {
        var result = new Dictionary<GameSystem, double>();
        var waiting = new List<GameSystem>();
        var previous = -1.0;
        void Spread(double next)
        {
            for (var i = 0; i < waiting.Count; i++)
                result[waiting[i]] = previous + (next - previous) * (i + 1) / (waiting.Count + 1);
            waiting.Clear();
        }
        foreach (var system in Enum.GetValues<GameSystem>())
        {
            // Placed by hand below, so adding them moved no other console's colour. The computers, fantasy consoles and
            // engines have hues of their own, off the consoles' arc.
            if (system is GameSystem.jaguar or GameSystem.nintendoSwitch2 or GameSystem.xbox or GameSystem.iphoneOS || MoreSystems.HasOwnHue(system)) continue;
            var index = Array.IndexOf(FirstConsoles, system);
            if (index < 0) { waiting.Add(system); continue; }
            Spread(index);
            result[system] = index;
            previous = index;
        }
        for (var i = 0; i < waiting.Count; i++) result[waiting[i]] = previous + 0.5 * (i + 1);
        result[GameSystem.jaguar] = (result[GameSystem.lynx] + result[GameSystem.gameGear]) / 2;
        // Switch 2 sits just past the Switch, so the consoles after it keep their colours.
        result[GameSystem.nintendoSwitch2] = result[GameSystem.nintendoSwitch] + 0.25;
        // The original Xbox sits just before the Xbox 360.
        result[GameSystem.xbox] = result[GameSystem.xbox360] - 0.25;
        // iPhone OS just past the PS Vita.
        result[GameSystem.iphoneOS] = result[GameSystem.vita] + 0.25;
        // The second, third, fourth and extras batches, each between the consoles around it in the tabs.
        MoreSystems.PlaceHues(result);
        return result;
    }

    /// Two-stop gradient on the brand's own arc of the hue wheel (teal through blue and violet to rose). The engines are
    /// one muted family of their own; the computers and fantasy consoles have their own hues off the arc.
    public static (Color top, Color bottom) Colors(this GameSystem system)
    {
        if (MoreSystems.EngineHue(system) is double engine)
            return (Hsb(engine, 0.30, 0.92), Hsb(Math.Min(engine + 0.05, 1), 0.50, 0.42));
        var hue = MoreSystems.FamilyHue(system) ?? 0.47 + 0.48 * HueIndex.GetValueOrDefault(system) / (FirstConsoles.Length - 1);
        return (Hsb(hue, 0.62, 1.0), Hsb(Math.Min(hue + 0.07, 1), 0.86, 0.50));
    }

    public static IBrush Gradient(this GameSystem system)
    {
        var (top, bottom) = system.Colors();
        return Design.KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative), (top, 0), (bottom, 1));
    }

    /// SwiftUI's Color(hue:saturation:brightness:).
    public static Color Hsb(double hue, double saturation, double brightness)
    {
        hue = (hue % 1 + 1) % 1 * 6;
        var i = (int)Math.Floor(hue);
        var f = hue - i;
        double p = brightness * (1 - saturation), q = brightness * (1 - saturation * f), t = brightness * (1 - saturation * (1 - f));
        var (r, g, b) = (i % 6) switch
        {
            0 => (brightness, t, p),
            1 => (q, brightness, p),
            2 => (p, brightness, t),
            3 => (p, q, brightness),
            4 => (t, p, brightness),
            _ => (brightness, p, q),
        };
        return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }
}

/// The shape of artwork wanted in a place (iOS ArtKind).
public enum ArtKind { wide, portrait, box, hero }

public static class ArtKinds
{
    public static double AspectRatio(this ArtKind kind, GameSystem? system = null) => kind switch
    {
        ArtKind.wide => 920.0 / 430.0,
        ArtKind.portrait => 600.0 / 900.0,
        ArtKind.hero => 1920.0 / 620.0,
        _ => system?.BoxAspect() ?? 1,
    };
}
