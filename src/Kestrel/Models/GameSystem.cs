using System.Text.Json.Serialization;

namespace Kestrel.Models;

/// The consoles of the iOS app's first block (Texel/Models/GameSystem.swift), in the same order, which is release order
/// and tab order. The JSON names are the Swift raw values, so the sync catalog and library files match the iPhone's.
/// Later iOS batches (home computers, engines, fantasy consoles) come with their cores (PLAN.md).
[JsonConverter(typeof(JsonStringEnumConverter<GameSystem>))]
public enum GameSystem
{
    atari2600, nes, sg1000, masterSystem, snes, pcEngine, genesis, segaCD, gb, lynx, jaguar, gameGear, virtualBoy, gbc, ngp,
    wonderSwan, n64, saturn, ps1, gba, ps2, gamecube, nds, psp, wii, xbox360, ps3, n3ds, vita, wiiu, dreamcast, nintendoSwitch, nintendoSwitch2,
    arcade, neoGeo, neoGeoCD,
}

public static class GameSystems
{
    /// Every system in tab order.
    public static readonly GameSystem[] TabOrder = Enum.GetValues<GameSystem>();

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
        GameSystem.ps3 => "PlayStation 3",
        GameSystem.n3ds => "Nintendo 3DS",
        GameSystem.vita => "PlayStation Vita",
        GameSystem.wiiu => "Wii U",
        GameSystem.nintendoSwitch => "Nintendo Switch",
        GameSystem.nintendoSwitch2 => "Nintendo Switch 2",
        GameSystem.arcade => "Arcade",
        GameSystem.neoGeo => "Neo Geo",
        GameSystem.neoGeoCD => "Neo Geo CD",
        _ => system.ToString(),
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
        GameSystem.ps3 => "PS3",
        GameSystem.n3ds => "3DS",
        GameSystem.vita => "VITA",
        GameSystem.wiiu => "WII U",
        GameSystem.nintendoSwitch => "SWITCH",
        GameSystem.nintendoSwitch2 => "SWITCH 2",
        GameSystem.arcade => "ARCADE",
        GameSystem.neoGeo => "NEO GEO",
        GameSystem.neoGeoCD => "NGCD",
        _ => system.ToString().ToUpperInvariant(),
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
        _ => 0.71,
    };

    public static bool SupportsSaveStates(this GameSystem system) =>
        system != GameSystem.wiiu && system != GameSystem.vita && system != GameSystem.nintendoSwitch && system != GameSystem.nintendoSwitch2
        && system != GameSystem.xbox360 && system != GameSystem.ps3;

    // MARK: Colours

    /// The consoles the hue arc was first laid out for, in their order (GameSystem.firstConsoles).
    private static readonly GameSystem[] FirstConsoles =
    {
        GameSystem.nes, GameSystem.snes, GameSystem.genesis, GameSystem.gb, GameSystem.gbc, GameSystem.n64, GameSystem.ps1,
        GameSystem.gba, GameSystem.ps2, GameSystem.gamecube, GameSystem.nds, GameSystem.psp, GameSystem.wii, GameSystem.n3ds,
        GameSystem.vita, GameSystem.wiiu, GameSystem.dreamcast, GameSystem.nintendoSwitch,
    };

    /// Each console's place on the arc, computed exactly as GameSystem.hueIndex does for this block.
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
        foreach (var system in TabOrder)
        {
            if (system is GameSystem.jaguar or GameSystem.nintendoSwitch2) continue;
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
        return result;
    }

    /// Two-stop gradient on the brand's own arc of the hue wheel (teal through blue and violet to rose).
    public static (Color top, Color bottom) Colors(this GameSystem system)
    {
        var hue = 0.47 + 0.48 * HueIndex.GetValueOrDefault(system) / (FirstConsoles.Length - 1);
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
