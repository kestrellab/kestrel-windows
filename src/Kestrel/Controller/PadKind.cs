namespace Kestrel.Controller;

/// What kind of controller a pad is, so its buttons are read by what's printed on them. SDL reports buttons by
/// position (SDL_GAMECONTROLLER_USE_BUTTON_LABELS=0), the way Xbox and PlayStation pads are laid out; Nintendo pads put
/// A on the right, a GameCube pad has its big A in the middle, and a Wii Remote is held upright or sideways.
public enum PadKind { generic, xbox, playStation, nintendo, gameCube, n64, wiiRemote, wiiRemoteNunchuk }

public static class PadKinds
{
    // SDL_GameControllerType values (SDL 2.30).
    private const int TypeXbox360 = 1, TypeXboxOne = 2, TypePS3 = 3, TypePS4 = 4, TypeSwitchPro = 5, TypePS5 = 7,
        TypeJoyConLeft = 11, TypeJoyConRight = 12, TypeJoyConPair = 13;

    /// GameCube-shaped pads SDL knows (SDL_hidapi_switch.c IsGameCubeFormFactor), Nintendo's GameCube adapter, and
    /// the Switch 2's GameCube controller.
    private static readonly HashSet<(ushort vendor, ushort product)> GameCubeShaped = new()
    {
        (0x0E6F, 0x0185), // PDP Wired Fight Pad Pro for Nintendo Switch
        (0x20D6, 0xA711), // PowerA Core (Plus) Wired Controller, GameCube style
        (0x057E, 0x0337), // Nintendo GameCube controller adapter
        (0x057E, 0x2073), // Nintendo Switch 2 GameCube controller
    };

    public static PadKind Detect(string name, int type, ushort vendor, ushort product)
    {
        var lower = name.ToLowerInvariant();
        if (lower.Contains("wii remote with nunchuk")) return PadKind.wiiRemoteNunchuk;
        // A Wii Remote with a Classic Controller, and a Wii U Pro controller, are laid out like any Nintendo pad.
        if (lower.Contains("wii remote") && !lower.Contains("classic")) return PadKind.wiiRemote;
        if (GameCubeShaped.Contains((vendor, product)) || lower.Contains("gamecube")) return PadKind.gameCube;
        if (lower.Contains("n64")) return PadKind.n64;
        return type switch
        {
            TypeXbox360 or TypeXboxOne => PadKind.xbox,
            TypePS3 or TypePS4 or TypePS5 => PadKind.playStation,
            TypeSwitchPro or TypeJoyConLeft or TypeJoyConRight or TypeJoyConPair => PadKind.nintendo,
            _ when vendor == 0x057E || lower.Contains("nintendo") || lower.Contains("switch") || lower.Contains("wii") => PadKind.nintendo,
            _ when vendor == 0x054C => PadKind.playStation,
            _ when vendor == 0x045E || lower.Contains("xbox") => PadKind.xbox,
            _ => PadKind.generic,
        };
    }

    public static string Title(this PadKind kind) => kind switch
    {
        PadKind.xbox => "Xbox controller",
        PadKind.playStation => "PlayStation controller",
        PadKind.nintendo => "Nintendo controller",
        PadKind.gameCube => "GameCube controller",
        PadKind.n64 => "N64 controller",
        PadKind.wiiRemote => "Wii Remote",
        PadKind.wiiRemoteNunchuk => "Wii Remote and Nunchuk",
        _ => "Controller",
    };

    /// Whether the pad's A is its confirm button in menus (Nintendo's convention), rather than the bottom button.
    public static bool ConfirmsWithA(this PadKind kind) => kind is PadKind.nintendo or PadKind.gameCube or PadKind.n64
        or PadKind.wiiRemote or PadKind.wiiRemoteNunchuk;

    /// What's printed on the button that does a source's job on this kind of pad. Sources are slots: after
    /// ControllerManager reads a pad by its labels, the button labelled A on any Nintendo pad is in the east slot,
    /// as on a Switch Pro controller, so the standard layouts work the same for every pad.
    public static string Label(this PadSource source, PadKind kind) => kind switch
    {
        PadKind.xbox => source switch
        {
            PadSource.south => "A", PadSource.east => "B", PadSource.west => "X", PadSource.north => "Y",
            PadSource.l1 => "LB", PadSource.r1 => "RB", PadSource.l2 => "LT", PadSource.r2 => "RT",
            PadSource.l3 => "Left stick press", PadSource.r3 => "Right stick press", _ => "View",
        },
        PadKind.playStation => source switch
        {
            PadSource.south => "Cross", PadSource.east => "Circle", PadSource.west => "Square", PadSource.north => "Triangle",
            PadSource.l1 => "L1", PadSource.r1 => "R1", PadSource.l2 => "L2", PadSource.r2 => "R2",
            PadSource.l3 => "L3", PadSource.r3 => "R3", _ => "Create · Share · Select",
        },
        PadKind.gameCube => source switch
        {
            PadSource.east => "A · big button", PadSource.south => "B", PadSource.north => "X", PadSource.west => "Y",
            PadSource.l1 => "ZL (if it has one)", PadSource.r1 => "Z", PadSource.l2 => "L", PadSource.r2 => "R",
            PadSource.l3 => "Stick press (if it has one)", PadSource.r3 => "C-stick press (if it has one)", _ => "Minus · Select (if it has one)",
        },
        // Upright on the Wii; held sideways (d-pad on the left) everywhere else.
        PadKind.wiiRemote => source switch
        {
            PadSource.east => "A (Wii) · 2 (sideways)", PadSource.south => "B (Wii) · 1 (sideways)",
            PadSource.north => "A (sideways)", PadSource.west => "B (sideways)",
            PadSource.l1 => "Minus (Wii)", PadSource.r1 => "Plus (Wii)", PadSource.options => "2 (Wii) · Minus (sideways)",
            _ => "Not on a Wii Remote",
        },
        PadKind.wiiRemoteNunchuk => source switch
        {
            PadSource.east => "A", PadSource.south => "B · trigger", PadSource.north => "C", PadSource.west => "Z",
            PadSource.l1 => "Minus (Wii) · 1", PadSource.r1 => "Plus (Wii) · 2", PadSource.options => "2 (Wii) · Minus",
            _ => "Not on a Wii Remote",
        },
        PadKind.nintendo or PadKind.n64 => source switch
        {
            PadSource.east => "A", PadSource.south => "B", PadSource.north => "X", PadSource.west => "Y",
            PadSource.l1 => "L", PadSource.r1 => "R", PadSource.l2 => "ZL", PadSource.r2 => "ZR",
            PadSource.l3 => "Left stick press", PadSource.r3 => "Right stick press", _ => "Minus",
        },
        _ => source.Title(),
    };
}
