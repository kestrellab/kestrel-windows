using System.Text.Json;
using Kestrel.Models;

namespace Kestrel.Controller;

/// A button on a modern controller that can be given a different job (iOS PadSource, Texel/Mapping/MappingStore.swift).
/// The d-pad and sticks keep their meaning; Start keeps its job too (tap is Start, hold opens the pause menu).
public enum PadSource { south, east, west, north, l1, r1, l2, r2, l3, r3, options }

/// What each controller button and keyboard key does, per console. Controller profiles are the iOS app's; keyboard
/// keys are Windows only. Only what the player changed is stored, in controls.json in the data folder.
public static class ControlMappings
{
    public static readonly PadSource[] Sources = Enum.GetValues<PadSource>();

    public static string Title(this PadSource source) => source switch
    {
        PadSource.south => "A · bottom",
        PadSource.east => "B · right",
        PadSource.west => "X · left",
        PadSource.north => "Y · top",
        PadSource.l1 => "L1 · left bumper",
        PadSource.r1 => "R1 · right bumper",
        PadSource.l2 => "L2 · left trigger",
        PadSource.r2 => "R2 · right trigger",
        PadSource.l3 => "L3 · left stick press",
        PadSource.r3 => "R3 · right stick press",
        _ => "Back · View · Select",
    };

    /// The bit ControllerManager reports the button on: positional, so the bottom face button is the retro B.
    public static int RawBit(this PadSource source) => source switch
    {
        PadSource.south => ControllerManager.RetroB,
        PadSource.east => ControllerManager.RetroA,
        PadSource.west => ControllerManager.RetroY,
        PadSource.north => ControllerManager.RetroX,
        PadSource.l1 => ControllerManager.RetroL,
        PadSource.r1 => ControllerManager.RetroR,
        PadSource.l2 => ControllerManager.RetroL2,
        PadSource.r2 => ControllerManager.RetroR2,
        PadSource.l3 => ControllerManager.RetroL3,
        PadSource.r3 => ControllerManager.RetroR3,
        _ => ControllerManager.RetroSelect,
    };

    /// Systems whose core takes the full twin-stick pad (iOS GameSystem.hasExtendedPad).
    public static bool HasExtendedPad(this GameSystem system) => system is GameSystem.dreamcast or GameSystem.ps1 or GameSystem.n64
        or GameSystem.ps2 or GameSystem.psp or GameSystem.gamecube or GameSystem.wii or GameSystem.wiiu or GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2
        or GameSystem.n3ds or GameSystem.xbox360 or GameSystem.ps3;

    /// What the button does with no profile (iOS PadSource.standardTarget): by position; consoles without a second
    /// pair of triggers fold L2 and R2 into L and R. Null: nothing.
    public static int? StandardTarget(this PadSource source, GameSystem system)
    {
        if (system == GameSystem.n64)
        {
            switch (source)
            {
                case PadSource.l1: return ControllerManager.RetroSelect; // Mupen's independent C-button layout puts L here.
                case PadSource.r1: return ControllerManager.RetroR2;
                case PadSource.options: return ControllerManager.RetroStart;
            }
        }
        var extended = system.HasExtendedPad();
        return source switch
        {
            PadSource.l2 => extended ? ControllerManager.RetroL2 : ControllerManager.RetroL,
            PadSource.r2 => extended ? ControllerManager.RetroR2 : ControllerManager.RetroR,
            PadSource.l3 => extended ? ControllerManager.RetroL3 : null,
            PadSource.r3 => extended ? ControllerManager.RetroR3 : null,
            _ => source.RawBit(),
        };
    }

    /// The console's own buttons, with the names printed on the hardware (iOS GameSystem.padButtons).
    public static (int id, string name)[] PadButtons(this GameSystem system)
    {
        const int a = ControllerManager.RetroA, b = ControllerManager.RetroB, x = ControllerManager.RetroX, y = ControllerManager.RetroY,
            l = ControllerManager.RetroL, r = ControllerManager.RetroR, l2 = ControllerManager.RetroL2, r2 = ControllerManager.RetroR2,
            l3 = ControllerManager.RetroL3, r3 = ControllerManager.RetroR3, select = ControllerManager.RetroSelect, start = ControllerManager.RetroStart;
        return system switch
        {
            GameSystem.nes or GameSystem.gb or GameSystem.gbc => new[] { (a, "A"), (b, "B"), (select, "Select"), (start, "Start") },
            GameSystem.gba => new[] { (a, "A"), (b, "B"), (l, "L"), (r, "R"), (select, "Select"), (start, "Start") },
            GameSystem.snes or GameSystem.nds => new[] { (a, "A"), (b, "B"), (x, "X"), (y, "Y"), (l, "L"), (r, "R"), (select, "Select"), (start, "Start") },
            GameSystem.n3ds => new[] { (a, "A"), (b, "B"), (x, "X"), (y, "Y"), (l, "L"), (r, "R"), (l2, "ZL"), (r2, "ZR"), (select, "Select"), (start, "Start") },
            GameSystem.genesis or GameSystem.segaCD => new[] { (y, "A"), (b, "B"), (a, "C"), (l, "X"), (x, "Y"), (r, "Z"), (select, "Mode"), (start, "Start") },
            GameSystem.n64 => new[] { (b, "A"), (y, "B"), (l2, "Z"), (select, "L"), (r2, "R"), (start, "Start"), (x, "C up"), (a, "C down"), (l, "C left"), (r, "C right") },
            GameSystem.dreamcast => new[] { (b, "A"), (a, "B"), (y, "X"), (x, "Y"), (l2, "L"), (r2, "R"), (start, "Start") },
            GameSystem.ps1 or GameSystem.ps2 or GameSystem.ps3 => new[] { (b, "Cross"), (a, "Circle"), (y, "Square"), (x, "Triangle"), (l, "L1"), (r, "R1"), (l2, "L2"), (r2, "R2"), (l3, "L3"), (r3, "R3"), (select, "Select"), (start, "Start") },
            GameSystem.psp or GameSystem.vita => new[] { (b, "Cross"), (a, "Circle"), (y, "Square"), (x, "Triangle"), (l, "L"), (r, "R"), (select, "Select"), (start, "Start") },
            GameSystem.gamecube => new[] { (a, "A"), (b, "B"), (x, "X"), (y, "Y"), (l2, "L"), (r2, "R"), (r, "Z"), (start, "Start") },
            GameSystem.wii => new[] { (a, "A"), (b, "B"), (x, "C"), (y, "Z"), (l, "Minus"), (r, "Plus"), (start, "1"), (select, "2"), (r2, "Shake Remote"), (l2, "Shake Nunchuk"), (l3, "Hold for Nunchuk swing") },
            GameSystem.wiiu or GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 => new[] { (a, "A"), (b, "B"), (x, "X"), (y, "Y"), (l, "L"), (r, "R"), (l2, "ZL"), (r2, "ZR"), (l3, "Left stick button"), (r3, "Right stick button"), (select, "Minus"), (start, "Plus") },
            GameSystem.masterSystem or GameSystem.gameGear or GameSystem.sg1000 => new[] { (b, "1"), (a, "2"), (start, "Start · Pause") },
            GameSystem.pcEngine => new[] { (a, "I"), (b, "II"), (select, "Select"), (start, "Run") },
            GameSystem.xbox360 => new[] { (a, "A"), (b, "B"), (x, "X"), (y, "Y"), (l, "LB"), (r, "RB"), (l2, "LT"), (r2, "RT"), (l3, "Left stick button"), (r3, "Right stick button"), (select, "Back"), (start, "Start") },
            GameSystem.saturn => new[] { (b, "A"), (a, "B"), (r, "C"), (y, "X"), (x, "Y"), (l, "Z"), (l2, "L"), (r2, "R"), (start, "Start") },
            _ => Array.Empty<(int, string)>(),
        };
    }

    public static (int id, string name)[] Directions { get; } =
    {
        (ControllerManager.RetroUp, "Up"), (ControllerManager.RetroDown, "Down"), (ControllerManager.RetroLeft, "Left"), (ControllerManager.RetroRight, "Right"),
    };

    public static string ButtonName(this GameSystem system, int? id) =>
        id is int value ? system.PadButtons().Concat(Directions).FirstOrDefault(button => button.id == value).name ?? "Nothing" : "Nothing";

    /// Keys that keep their own job everywhere: Escape opens the pause card.
    public static bool IsReservedKey(Key key) => key is Key.Escape or Key.LWin or Key.RWin;

    /// The keyboard with no changes: arrows, Z/X/A/S as the bottom/right/left/top face buttons, Q/W shoulders,
    /// E/R triggers, C/V stick presses, Return Start, right Shift Select. Only the console's own buttons are listed.
    public static Dictionary<Key, int> StandardKeys(GameSystem system)
    {
        var all = new (Key key, int id)[]
        {
            (Key.Up, ControllerManager.RetroUp), (Key.Down, ControllerManager.RetroDown), (Key.Left, ControllerManager.RetroLeft), (Key.Right, ControllerManager.RetroRight),
            (Key.Z, ControllerManager.RetroB), (Key.X, ControllerManager.RetroA), (Key.A, ControllerManager.RetroY), (Key.S, ControllerManager.RetroX),
            (Key.Q, ControllerManager.RetroL), (Key.W, ControllerManager.RetroR), (Key.E, ControllerManager.RetroL2), (Key.R, ControllerManager.RetroR2),
            (Key.C, ControllerManager.RetroL3), (Key.V, ControllerManager.RetroR3),
            (Key.Enter, ControllerManager.RetroStart), (Key.RightShift, ControllerManager.RetroSelect),
        };
        var ids = system.PadButtons().Select(button => button.id).Concat(Directions.Select(d => d.id)).ToHashSet();
        // A console with no button list (not mapped yet) gets every key.
        return all.Where(pair => ids.Count == 4 || ids.Contains(pair.id)).ToDictionary(pair => pair.key, pair => pair.id);
    }

    public static string KeyName(Key key) => key switch
    {
        Key.Enter => "Return",
        Key.Space => "Space",
        Key.Back => "Backspace",
        Key.LeftShift => "Left Shift",
        Key.RightShift => "Right Shift",
        Key.LeftCtrl => "Left Ctrl",
        Key.RightCtrl => "Right Ctrl",
        Key.LeftAlt => "Left Alt",
        Key.RightAlt => "Right Alt",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemQuestion => "/",
        Key.OemSemicolon => ";",
        Key.OemQuotes => "'",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.OemPipe => "\\",
        Key.OemTilde => "`",
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (int)(key - Key.NumPad0),
        _ => key.ToString(),
    };
}

/// The player's changes, by console raw value. Pad: source name to retro id (-1 for nothing). Keys: the whole key
/// table once changed (key name to retro id).
public sealed class ControlProfiles
{
    public sealed class Profile
    {
        public Dictionary<string, int> Pad { get; set; } = new();
        public Dictionary<string, int>? Keys { get; set; }
    }

    public Dictionary<string, Profile> Systems { get; set; } = new();

    private static string FilePath => Path.Combine(AppPaths.Root, "controls.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static ControlProfiles Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<ControlProfiles>(File.ReadAllText(FilePath), Options) ?? new();
        }
        catch (Exception error) { Log.Write("controls: " + error.Message); }
        return new();
    }

    public void Save()
    {
        // Drop consoles back on their standard layout, so the file only holds changes.
        foreach (var (name, profile) in Systems.ToList())
            if (profile.Pad.Count == 0 && profile.Keys == null) Systems.Remove(name);
        try { AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(this, Options)); }
        catch (Exception error) { Log.Write("controls: " + error.Message); }
    }

    private Profile For(GameSystem system)
    {
        if (!Systems.TryGetValue(system.RawValue(), out var profile)) Systems[system.RawValue()] = profile = new Profile();
        return profile;
    }

    public bool IsChanged(GameSystem system) => Systems.TryGetValue(system.RawValue(), out var p) && (p.Pad.Count > 0 || p.Keys != null);

    // MARK: Controller

    public int? Target(GameSystem system, PadSource source)
    {
        if (Systems.TryGetValue(system.RawValue(), out var profile) && profile.Pad.TryGetValue(source.ToString(), out var id))
            return id < 0 ? null : id;
        return source.StandardTarget(system);
    }

    public void SetTarget(GameSystem system, PadSource source, int? target)
    {
        var profile = For(system);
        if (target == source.StandardTarget(system)) profile.Pad.Remove(source.ToString());
        else profile.Pad[source.ToString()] = target ?? -1;
    }

    /// For the game: source bit to the bits it presses, for every remappable button.
    public int[] PadTable(GameSystem system)
    {
        var table = new int[16];
        foreach (var source in ControlMappings.Sources)
            if (Target(system, source) is int id) table[source.RawBit()] |= 1 << id;
        return table;
    }

    // MARK: Keyboard

    public Dictionary<Key, int> Keys(GameSystem system)
    {
        if (Systems.TryGetValue(system.RawValue(), out var profile) && profile.Keys != null)
        {
            var keys = new Dictionary<Key, int>();
            foreach (var (name, id) in profile.Keys)
                if (Enum.TryParse<Key>(name, out var key)) keys[key] = id;
            return keys;
        }
        return ControlMappings.StandardKeys(system);
    }

    /// Gives `button` the key `key` (null clears it). A key does one job, so it leaves any other button it had.
    public void SetKey(GameSystem system, int button, Key? key)
    {
        var keys = Keys(system);
        foreach (var old in keys.Where(pair => pair.Value == button || (key != null && pair.Key == key)).Select(pair => pair.Key).ToList())
            keys.Remove(old);
        if (key is Key chosen) keys[chosen] = button;
        var standard = ControlMappings.StandardKeys(system);
        var profile = For(system);
        profile.Keys = keys.Count == standard.Count && keys.All(pair => standard.TryGetValue(pair.Key, out var id) && id == pair.Value)
            ? null
            : keys.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value);
    }

    public void Reset(GameSystem system) => Systems.Remove(system.RawValue());
}
