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
        or GameSystem.n3ds or GameSystem.xbox360 or GameSystem.xbox or GameSystem.ps3;

    /// Consoles without sticks whose cores still need L2, R2, L3 and R3 apart from L and R (iOS keepsTriggersApart: the
    /// 2600's switches, the WonderSwan's Y pad, the Virtual Boy's right-hand d-pad, keypads). On a PC also every console
    /// whose own buttons include them (the Odyssey²'s number keys, NAOMI's test and service buttons, CHIP-8's keypad),
    /// so each of its buttons is on the pad without remapping.
    public static bool KeepsTriggersApart(this GameSystem system) => system.HasExtendedPad()
        || system is GameSystem.atari2600 or GameSystem.wonderSwan or GameSystem.virtualBoy or GameSystem.jaguar or GameSystem.intellivision
            or GameSystem.colecoVision or GameSystem.atari5200 or GameSystem.pcfx
        || system.PadButtons().Any(button => button.id is ControllerManager.RetroL2 or ControllerManager.RetroR2 or ControllerManager.RetroL3 or ControllerManager.RetroR3);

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
        var extended = system.KeepsTriggersApart();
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
            // Gearsystem: button 1 is libretro B, 2 is A; Start is the console's Pause button and Select its Reset.
            GameSystem.sg1000 => new[] { (b, "1"), (a, "2"), (start, "Pause") },
            GameSystem.masterSystem => new[] { (b, "1"), (a, "2"), (start, "Pause"), (select, "Reset") },
            GameSystem.gameGear => new[] { (b, "1"), (a, "2"), (start, "Start") },
            GameSystem.pcEngine => new[] { (a, "I"), (b, "II"), (select, "Select"), (start, "Run") },
            // Stella: the joystick's button, the console's switches (difficulty A and B for each player, colour and B&W).
            GameSystem.atari2600 => new[] { (b, "Fire"), (select, "Select"), (start, "Reset"), (l, "Left difficulty A"), (l2, "Left difficulty B"),
                (r, "Right difficulty A"), (r2, "Right difficulty B"), (l3, "Color"), (r3, "Black and white") },
            // Beetle VB: the right-hand d-pad on L2 (up), R3 (right), L3 (down) and R2 (left).
            GameSystem.virtualBoy => new[] { (a, "A"), (b, "B"), (l, "L"), (r, "R"), (select, "Select"), (start, "Start"),
                (l2, "Right pad up"), (r3, "Right pad right"), (l3, "Right pad down"), (r2, "Right pad left") },
            GameSystem.lynx => new[] { (a, "A"), (b, "B"), (l, "Option 1"), (r, "Option 2"), (start, "Pause") },
            // Virtual Jaguar: A, B and C on A, B and Y; Select is Pause and Start Option; X to R3 are keypad 0 to 6.
            GameSystem.jaguar => new[] { (a, "A"), (b, "B"), (y, "C"), (select, "Pause"), (start, "Option"), (x, "Keypad 0"), (l, "Keypad 1"),
                (r, "Keypad 2"), (l2, "Keypad 3"), (r2, "Keypad 4"), (l3, "Keypad 5"), (r3, "Keypad 6") },
            GameSystem.ngp => new[] { (b, "A"), (a, "B"), (start, "Option") },
            // Beetle WonderSwan: the d-pad is the X pad, the Y pad on L, R2, R and L2; Select turns the picture.
            GameSystem.wonderSwan => new[] { (a, "A"), (b, "B"), (start, "Start"), (r2, "Y1 (up)"), (r, "Y2 (right)"), (l2, "Y3 (down)"), (l, "Y4 (left)"),
                (select, "Rotate") },
            // MAME (input_retro.cpp): buttons 1 to 6 on B, A, Y, X, L, R; Select drops a coin.
            GameSystem.arcade => new[] { (b, "Button 1"), (a, "Button 2"), (y, "Button 3"), (x, "Button 4"), (l, "Button 5"), (r, "Button 6"),
                (select, "Coin"), (start, "Start") },
            // Geolith: A to D on B, A, Y, X; Select drops a coin on the MVS; L and R press C+D and A+B together.
            GameSystem.neoGeo or GameSystem.neoGeoCD => new[] { (b, "A"), (a, "B"), (y, "C"), (x, "D"), (select, "Select / Coin"), (start, "Start"),
                (l, "C+D"), (r, "A+B") },
            // FreeIntv: three action buttons; the keypad's Clear, Enter, 0 and 5 on L2, R2, L3, R3; X repeats the last key.
            GameSystem.intellivision => new[] { (a, "Left action"), (b, "Right action"), (y, "Top action"), (x, "Last keypad key"), (l2, "Keypad Clear"),
                (r2, "Keypad Enter"), (l3, "Keypad 0"), (r3, "Keypad 5"), (start, "Pause"), (select, "Swap controllers") },
            // Gearcoleco: B the left button, A the right; keypad 1 to 8 on Y to R3, * on Start and # on Select.
            GameSystem.colecoVision => new[] { (b, "Left button"), (a, "Right button"), (y, "Keypad 1"), (x, "Keypad 2"), (l, "Keypad 3"), (r, "Keypad 4"),
                (l2, "Keypad 5"), (r2, "Keypad 6"), (l3, "Keypad 7"), (r3, "Keypad 8"), (start, "Keypad *"), (select, "Keypad #") },
            // a5200: the fire buttons on A and B, * and # on Y and X, 0, 1, 5, 3 and 7 on R, R2, R3, L2 and L3.
            GameSystem.atari5200 => new[] { (a, "Fire 1"), (b, "Fire 2"), (y, "Keypad *"), (x, "Keypad #"), (r, "Keypad 0"), (r2, "Keypad 1"),
                (r3, "Keypad 5"), (l2, "Keypad 3"), (l3, "Keypad 7"), (select, "Pause"), (start, "Start") },
            // ProSystem: button 1 is B, 2 is A; the console's switches on X, Select, Start, L and R.
            GameSystem.atari7800 => new[] { (b, "1"), (a, "2"), (x, "Reset"), (select, "Select"), (start, "Pause"), (l, "Left difficulty"),
                (r, "Right difficulty") },
            // Beetle PC-FX: I to VI on A, B, X, Y, L, R; the two mode switches on L2 and R2.
            GameSystem.pcfx => new[] { (a, "I"), (b, "II"), (x, "III"), (y, "IV"), (l, "V"), (r, "VI"), (l2, "Mode 1"), (r2, "Mode 2"),
                (select, "Select"), (start, "Run") },
            // PokeMini: C on R, the shake sensor on L, the power button on Select.
            GameSystem.pokemonMini => new[] { (a, "A"), (b, "B"), (r, "C"), (l, "Shake"), (select, "Power") },
            // The original Xbox's White and Black buttons sit where xemu puts them, on the shoulders.
            GameSystem.xbox => new[] { (a, "A"), (b, "B"), (x, "X"), (y, "Y"), (l, "White"), (r, "Black"), (l2, "L trigger"), (r2, "R trigger"), (l3, "Left stick button"), (r3, "Right stick button"), (select, "Back"), (start, "Start") },
            GameSystem.xbox360 => new[] { (a, "A"), (b, "B"), (x, "X"), (y, "Y"), (l, "LB"), (r, "RB"), (l2, "LT"), (r2, "RT"), (l3, "Left stick button"), (r3, "Right stick button"), (select, "Back"), (start, "Start") },
            GameSystem.saturn => new[] { (b, "A"), (a, "B"), (r, "C"), (y, "X"), (x, "Y"), (l, "Z"), (l2, "L"), (r2, "R"), (start, "Start") },
            // The third and fourth batches and the fantasy consoles (iOS thirdBatchPadButtons).
            _ => MoreSystems.PadButtons(system),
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

/// The player's changes. Controller buttons live in named profiles, several per console (iOS MappingProfile and
/// MappingStore): the console uses the one in InUse (none: the standard layout) and a game can use its own instead
/// (GamePreferences.ControlProfile). Keyboard keys stay one table per console (Systems). Only what the player changed
/// is stored, in controls.json in the data folder.
public sealed class ControlProfiles
{
    /// One console's keyboard table. Pad is the single controller layout of earlier versions, moved into a named
    /// profile when the file is read.
    public sealed class Profile
    {
        public Dictionary<string, int> Pad { get; set; } = new();
        public Dictionary<string, int>? Keys { get; set; }
    }

    /// A named set of controller button jobs for one console. Pad: source name to retro id (-1 for nothing); a button
    /// not listed keeps its standard job.
    public sealed class Named
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "";
        public string System { get; set; } = "";
        public Dictionary<string, int> Pad { get; set; } = new();
    }

    public Dictionary<string, Profile> Systems { get; set; } = new();
    public List<Named> Profiles { get; set; } = new();
    /// Console raw value to the id of the profile it uses.
    public Dictionary<string, string> InUse { get; set; } = new();

    private static string FilePath => Path.Combine(AppPaths.Root, "controls.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static ControlProfiles Load()
    {
        try
        {
            var loaded = AtomicFile.ReadJson<ControlProfiles>(FilePath, Options, "controls") ?? new();
            if (loaded.MoveOldLayouts()) loaded.Save();
            return loaded;
        }
        catch (Exception error) { Log.Write("controls: " + error.Message); }
        return new();
    }

    /// A console's layout from before profiles becomes its profile "My <console> layout", which it keeps using.
    private bool MoveOldLayouts()
    {
        var moved = false;
        foreach (var (raw, old) in Systems)
        {
            if (old.Pad.Count == 0) continue;
            var name = GameSystems.FromRawValue(raw) is GameSystem system ? $"My {system.Name()} layout" : "My layout";
            var profile = new Named { Name = name, System = raw, Pad = old.Pad };
            Profiles.Add(profile);
            if (Find(InUse.GetValueOrDefault(raw)) == null) InUse[raw] = profile.Id;
            old.Pad = new();
            moved = true;
        }
        return moved;
    }

    public void Save()
    {
        // Drop consoles back on their standard keys, so the file only holds changes.
        foreach (var (name, profile) in Systems.ToList())
            if (profile.Pad.Count == 0 && profile.Keys == null) Systems.Remove(name);
        foreach (var (raw, id) in InUse.ToList())
            if (Find(id) == null) InUse.Remove(raw);
        try { AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(this, Options)); }
        catch (Exception error) { Log.Write("controls: " + error.Message); }
    }

    private Profile For(GameSystem system)
    {
        if (!Systems.TryGetValue(system.RawValue(), out var profile)) Systems[system.RawValue()] = profile = new Profile();
        return profile;
    }

    // MARK: Profiles

    /// The console's profiles, by name.
    public List<Named> ProfilesFor(GameSystem system) => Profiles.Where(p => p.System == system.RawValue())
        .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public Named? Find(string? id) => id == null ? null : Profiles.FirstOrDefault(p => p.Id == id);

    /// The profile the console uses; null is the standard layout.
    public Named? ConsoleProfile(GameSystem system) => Find(InUse.GetValueOrDefault(system.RawValue()));

    /// The profile chosen for this game alone, if any.
    public Named? GameChoice(GameSystem system, Guid? game) =>
        game is Guid id && Find(GamePreferences.For(id).ControlProfile) is { } chosen && chosen.System == system.RawValue() ? chosen : null;

    /// The profile in force when the game starts: its own if it has one, otherwise the console's.
    public Named? Active(GameSystem system, Guid? game = null) => GameChoice(system, game) ?? ConsoleProfile(system);

    /// "Standard" or the profile's name.
    public string ActiveName(GameSystem system, Guid? game = null) => Active(system, game)?.Name ?? "Standard";

    public void Use(GameSystem system, Named? profile)
    {
        if (profile == null) InUse.Remove(system.RawValue()); else InUse[system.RawValue()] = profile.Id;
    }

    /// This game's own profile (null: it follows the console). Saves `preferences` (the game's, if not given).
    public static void ChooseForGame(Guid game, Named? profile, GamePreferences? preferences = null)
    {
        preferences ??= GamePreferences.For(game);
        preferences.ControlProfile = profile?.Id;
        preferences.Save(game);
    }

    /// A new profile, starting from `copying`. The console's first profile becomes the one it uses.
    public Named Add(GameSystem system, Named? copying = null)
    {
        var count = ProfilesFor(system).Count;
        var profile = new Named
        {
            Name = count == 0 ? $"My {system.Name()} layout" : $"Layout {count + 1}", System = system.RawValue(),
            Pad = copying != null ? new Dictionary<string, int>(copying.Pad) : new(),
        };
        Profiles.Add(profile);
        if (ConsoleProfile(system) == null && count == 0) Use(system, profile);
        return profile;
    }

    /// Deletes the profile: the console goes back to the standard layout, and a game that used it to its console's.
    public void Delete(Named profile)
    {
        Profiles.Remove(profile);
        foreach (var (raw, id) in InUse.ToList())
            if (id == profile.Id) InUse.Remove(raw);
    }

    public static bool IsStandard(Named profile) => profile.Pad.Count == 0;

    /// The profile a change goes into: the one in use, otherwise a new one that the console (or the game) then uses.
    private Named Editable(GameSystem system, Guid? game)
    {
        if (Active(system, game) is { } active) return active;
        var made = Add(system);
        if (ConsoleProfile(system)?.Id != made.Id)
        {
            if (game is Guid id) ChooseForGame(id, made); else Use(system, made);
        }
        return made;
    }

    public bool IsChanged(GameSystem system, Guid? game = null) =>
        Active(system, game) is { Pad.Count: > 0 } || (Systems.TryGetValue(system.RawValue(), out var p) && p.Keys != null);

    // MARK: Controller

    public int? Target(GameSystem system, PadSource source, Guid? game = null)
    {
        if (Active(system, game) is { } profile && profile.Pad.TryGetValue(source.ToString(), out var id))
            return id < 0 ? null : id;
        return source.StandardTarget(system);
    }

    public void SetTarget(GameSystem system, PadSource source, int? target, Guid? game = null)
    {
        if (target == Target(system, source, game)) return;
        var profile = Editable(system, game);
        if (target == source.StandardTarget(system)) profile.Pad.Remove(source.ToString());
        else profile.Pad[source.ToString()] = target ?? -1;
    }

    /// Makes `source` press `target` (press to assign). A button that pressed `target` before takes over `source`'s old
    /// job, so a swap never leaves a console button without a controller button (iOS MappingProfile.capture).
    public void Capture(GameSystem system, PadSource source, int target, Guid? game = null)
    {
        var previous = Target(system, source, game);
        if (previous == target) return;
        foreach (var other in ControlMappings.Sources)
            if (other != source && Target(system, other, game) == target) SetTarget(system, other, previous, game);
        SetTarget(system, source, target, game);
    }

    /// The controller buttons that press `target`.
    public List<PadSource> SourcesFor(GameSystem system, int target, Guid? game = null) =>
        ControlMappings.Sources.Where(source => Target(system, source, game) == target).ToList();

    /// For the game: source bit to the bits it presses, for every remappable button.
    public int[] PadTable(GameSystem system, Guid? game = null)
    {
        var table = new int[16];
        foreach (var source in ControlMappings.Sources)
            if (Target(system, source, game) is int id) table[source.RawBit()] |= 1 << id;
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

    /// Back to standard: the profile in use loses its changes (it stays, with its name) and the keys go back.
    public void Reset(GameSystem system, Guid? game = null)
    {
        Active(system, game)?.Pad.Clear();
        Systems.Remove(system.RawValue());
    }
}
