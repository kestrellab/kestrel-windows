using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kestrel.Models;

/// One game's own settings (iOS GamePreferences), kept by library id in game-preferences.json in the data folder, so
/// another game on the same core keeps its defaults. Only what a PC can do: no touch, TV or MetalFX rows; motion comes
/// from a controller's gyro or a DSU server instead of the phone.
public sealed class GamePreferences : IJsonOnDeserializing, IJsonOnDeserialized
{
    /// automatic: the shape Settings chooses for every game (Texel's all-games picture fit).
    public enum AspectMode { original, standard, wide, fill, automatic }

    [JsonConverter(typeof(JsonStringEnumConverter<AspectMode>))]
    public AspectMode Aspect { get; set; } = AspectMode.automatic;
    /// Settings' shape for every game that follows it (set by the app at start).
    public static Func<AspectMode> DefaultAspect = () => AspectMode.original;
    /// The shape this game uses: its own, or Settings'.
    [JsonIgnore]
    public AspectMode EffectiveAspect => Aspect == AspectMode.automatic ? DefaultAspect() : Aspect;
    /// 1 once Aspect knows "automatic". Saved before it, "original" was only the default, so it follows Settings now.
    public int? AspectVersion { get; set; } = 1;
    void IJsonOnDeserializing.OnDeserializing() => AspectVersion = null;
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (AspectVersion == null && Aspect == AspectMode.original) Aspect = AspectMode.automatic;
        AspectVersion = 1;
    }
    /// The art that leads this game's page (the iPhone's Cover style): "automatic", "wide", "box" or "tall"; null follows
    /// Settings › Display › Game page artwork.
    public string? CoverStyle { get; set; }
    /// This game's screen effect; null follows Settings' default for its kind of console.
    public ScreenEffect? Effect { get; set; }
    /// This game's language; null follows Settings.
    public GameLanguage? Language { get; set; }

    public ScreenEffect EffectFor(GameSystem system, AppSettings settings) =>
        !ScreenEffects.Supports(system) ? ScreenEffect.none : Effect is { } own ? (own.Suits(system) ? own : ScreenEffect.none) : ScreenEffects.Default(system, settings);
    public bool SmoothPixels { get; set; }
    /// Where the player moved the picture (a fraction of the space it is shown in) and how far they zoomed it from its
    /// usual size: the iPhone's PicturePlacement.
    public double PictureX { get; set; }
    public double PictureY { get; set; }
    public double PictureZoom { get; set; } = 1;
    /// The picture at a whole number of the console's own lines (consoles drawn by the processor only): even pixels, with a border.
    public bool WholePixels { get; set; }
    /// A value from Resolutions(system); empty is Kestrel Lab's default for the console.
    public string Resolution { get; set; } = "";
    /// GameCube and Wii: Dolphin's widescreen hack. PS2 on PCSX2: the core's own widescreen patch for the game, where
    /// its list has one (read when the game starts).
    public bool Widescreen { get; set; }
    /// PS2 on PCSX2: the core's own patches that take the interlacing out of a game's picture, where its list has one
    /// (the iPhone's "Sharper picture"). On by default, as the core has it; read when the game starts.
    public bool NoInterlacing { get; set; } = true;
    /// DS and 3DS: the touch screen first (on top, on the left, or the large one).
    public bool DsSwapScreens { get; set; }
    /// DS and 3DS: this game's screen layout (DualScreens); null follows Settings › Display.
    public string? ScreenLayout { get; set; }
    /// This game's performance profile ("quality", "balanced", "performance") and sound delay in ms; null follows
    /// Settings › Playing (the iPhone's per-game performanceProfile and soundLatency).
    public string? PerformanceProfile { get; set; }
    public int? SoundLatencyMs { get; set; }
    /// The profile this game plays with: its own, else Settings'.
    public string ProfileFor() => PerformanceProfile ?? AppSettings.Shared?.PerformanceProfile ?? "balanced";
    /// HD texture packs load when the game has one (TexturePacks); this turns them off without removing the pack.
    public bool HdTextures { get; set; } = true;

    /// Wii: where Wii Remote motion comes from (WiiMotion). Off costs nothing.
    public enum MotionSource { off, gyro, dsu }

    [JsonConverter(typeof(JsonStringEnumConverter<MotionSource>))]
    public MotionSource Motion { get; set; } = MotionSource.off;
    /// Wii: pointing the controller moves the Wii pointer (the mouse still wins while it moves).
    public bool AimWithMotion { get; set; } = true;
    public double MotionSensitivity { get; set; } = 1;
    /// Wii: the player (1 to 4) whose Wii Remote gets the motion and aiming, and whose controller or phone gives it.
    public int MotionPlayer { get; set; } = 1;
    public static readonly double[] Sensitivities = { 0.5, 0.75, 1, 1.25, 1.5, 2 };
    /// Wii: pointing up moves the pointer down.
    public bool MotionInvert { get; set; }
    /// The core this game runs on, on consoles with more than one (Emulation.CoreChoice: the DLL's name without ".dll");
    /// null follows Settings' default for the console.
    public string? Core { get; set; }
    /// Wii: the controller this game is played with (Emulation.WiiControls); null is the iPhone's suggestion for the
    /// game, from its disc ID.
    public Emulation.WiiController? WiiController { get; set; }
    /// Wii: the Remote has a MotionPlus; null follows Settings (AppSettings.WiiMotionPlus).
    public bool? WiiMotionPlus { get; set; }
    /// Wii: the right stick swings the Remote; null follows Settings (AppSettings.WiiStickSwing).
    public bool? WiiStickSwing { get; set; }
    /// How fast fast-forward runs for this game (2 to 8 times); null follows Settings (AppSettings.FastForwardSpeed).
    public int? FastForwardSpeed { get; set; }
    public int FastForwardSpeedFor() => Emulation.EmulatorSession.ClampSpeed(FastForwardSpeed ?? AppSettings.Shared?.FastForwardSpeed ?? 4);

    /// The Wii controller this game starts with, and whether it has a MotionPlus and swings with the stick.
    public Emulation.WiiController WiiControllerFor(Game game) => WiiController ?? Emulation.WiiControls.Suggested(game.MediaId);
    public bool MotionPlusFor() => WiiMotionPlus ?? AppSettings.Shared?.WiiMotionPlus ?? false;
    public bool StickSwingFor() => WiiStickSwing ?? AppSettings.Shared?.WiiStickSwing ?? false;
    /// Core options the player changed for this game in Game settings › Core options (key -> value).
    public Dictionary<string, string> OwnCoreOptions { get; set; } = new();

    public static string MotionTitle(MotionSource source) => source switch
    {
        MotionSource.gyro => "Controller gyro",
        MotionSource.dsu => "DSU",
        _ => "Off",
    };

    public static string AspectTitle(AspectMode mode) => mode switch
    {
        AspectMode.standard => "4:3",
        AspectMode.wide => "16:9",
        AspectMode.fill => "Fill screen",
        AspectMode.automatic => $"Default ({AspectTitle(DefaultAspect())})",
        _ => "Original",
    };

    public double? AspectRatio => EffectiveAspect switch
    {
        AspectMode.standard => 4.0 / 3,
        AspectMode.wide => 16.0 / 9,
        _ => null,
    };

    /// The core option for internal resolution and its choices. iPhone's list, then what a PC GPU adds.
    public static (string key, string[] values, string standard)? Resolutions(GameSystem system) => system switch
    {
        GameSystem.dreamcast => ("reicast_internal_resolution", new[] { "640x480", "1280x960", "1920x1440", "2560x1920", "2880x2160" }, "1280x960"),
        GameSystem.gamecube or GameSystem.wii => ("dolphin_efb_scale", new[] { "1", "2", "3", "4", "5", "6" }, "2"),
        GameSystem.n3ds => ("citra_resolution_factor", new[] { "1", "2", "3", "4", "5" }, "2"),
        GameSystem.n64 => ("mupen64plus-43screensize", new[] { "320x240", "640x480", "960x720", "1280x960", "1600x1200", "1920x1440" }, "640x480"),
        GameSystem.ps2 when Emulation.CoreCatalog.CoreName(GameSystem.ps2) == "pcsx2_libretro" => ("pcsx2_upscale_multiplier", new[] { "1x (Native)", "2x", "4x", "8x" }, "2x"),
        GameSystem.psp => ("ppsspp_internal_resolution", new[] { "480x272", "960x544", "1440x816", "1920x1088", "2400x1360" }, "960x544"),
        _ => null,
    };

    /// The resolution row for a game, only when it plays on the console's usual core (whose option it is): a PS2 game
    /// moved to Play! or an N64 game to ParaLLEl has no such row.
    public static (string key, string[] values, string standard)? Resolutions(Game game, GamePreferences? preferences) =>
        Resolutions(game.System) is { } resolution && Emulation.CoreChoice.For(game, preferences) is var core
            && (core == null || core == Emulation.CoreCatalog.CoreName(game.System)) ? resolution : null;

    /// A PS2 game playing on PCSX2 (not moved to Play!), whose own patch list gives widescreen and no interlacing.
    public static bool OnPcsx2(Game game, GamePreferences? preferences) =>
        game.System == GameSystem.ps2 && (Emulation.CoreChoice.For(game, preferences) ?? Emulation.CoreCatalog.CoreName(GameSystem.ps2)) == "pcsx2_libretro";

    /// Settings › Playing › Performance profile (the iPhone's performanceProfile) for a game without a resolution of its
    /// own: Performance is the console's native resolution, Quality one step above Kestrel Lab's usual; Balanced (null)
    /// sets nothing.
    public static string? ProfileResolution((string key, string[] values, string standard) resolution, string? profile)
    {
        var at = Array.IndexOf(resolution.values, resolution.standard);
        return profile switch
        {
            "performance" => resolution.values[0],
            "quality" when at >= 0 && at + 1 < resolution.values.Length => resolution.values[at + 1],
            _ => null,
        };
    }

    /// How a resolution reads in the menu: "2x" for scale factors, the size for the rest.
    public static string ResolutionTitle(GameSystem system, string value) =>
        System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d+x( |$)") ? value.Replace("x", "×") : value.Contains('x') ? value.Replace("x", " × ") : value + "×";

    public bool HasOwnSettings(GameSystem system) => Resolutions(system) != null || system is GameSystem.gamecube or GameSystem.wii or GameSystem.nds or GameSystem.n3ds;

    /// The core options this game starts with, over Kestrel Lab's defaults.
    /// Core options that Game settings' own rows set (resolution, widescreen, HD textures, screen order): the core
    /// options list leaves them to those rows.
    public static HashSet<string> ManagedKeys(GameSystem system)
    {
        var keys = new HashSet<string> { "dolphin_widescreen_hack",
            Emulation.WiiControls.SwingOption, "dolphin_wiimote_continuous_scanning", "pcsx2_widescreen_hint", "pcsx2_nointerlacing_hint",
            Emulation.Ps2Cards.Option };
        keys.UnionWith(DualScreens.Keys);
        if (GameLanguages.For(system) is { } language) keys.Add(language.Key);
        if (Resolutions(system) is { } resolution) keys.Add(resolution.key);
        if (TexturePacks.Option(system) is string texture) keys.Add(texture);
        return keys;
    }

    /// Run-ahead frames for this game (0 off, 1, 2); null follows Settings › Playing › Run-ahead.
    public int? RunAhead { get; set; }

    public Dictionary<string, string> CoreOptions(Game game)
    {
        var system = game.System;
        var options = new Dictionary<string, string>();
        if (Resolutions(system) is { } resolution && resolution.values.Contains(Resolution)) options[resolution.key] = Resolution;
        else if (Resolutions(system) is { } profiled && ProfileResolution(profiled, ProfileFor()) is string picked)
            options[profiled.key] = picked;
        if (system is GameSystem.gamecube or GameSystem.wii && Widescreen) options["dolphin_widescreen_hack"] = "enabled";
        if (OnPcsx2(game, this))
        {
            options["pcsx2_widescreen_hint"] = Widescreen ? "enabled (16:9)" : "disabled";
            options["pcsx2_nointerlacing_hint"] = NoInterlacing ? "enabled" : "disabled";
            // Each game its own memory card, as on the iPhone (Ps2Cards).
            options[Emulation.Ps2Cards.Option] = "disabled";
        }
        if (system == GameSystem.wii)
        {
            options[Emulation.WiiControls.SwingOption] = Emulation.WiiControls.SwingValue(StickSwingFor());
            // A real Wii Remote is looked for all the time, so one switched on mid-game connects.
            if (WiiControllerFor(game) == Emulation.WiiController.real) options["dolphin_wiimote_continuous_scanning"] = "enabled";
        }
        // HD texture packs: the emulators look for them only when asked, and asking costs a folder scan at start.
        if (HdTextures && TexturePacks.Option(system) is string option && TexturePacks.HasPack(game)) options[option] = TexturePacks.OptionOn(system);
        // The screen layout and order for whichever DS core plays (melonDS, or DeSmuME where the player chose it), and the 3DS.
        if (DualScreens.Supports(system)) DualScreens.AddOptions(options, system, DualScreens.For(this, system), DsSwapScreens);
        if (GameLanguages.For(system) is { } console
            && GameLanguages.Resolve(Language, system, AppSettings.Shared?.GameLanguage) is { } spoken && console.ValueFor(spoken) is string word)
            options[console.Key] = word;
        // The layout keys are the Screen layout row's now; one chosen earlier in Core options would hide it.
        foreach (var (key, value) in OwnCoreOptions)
            if (!DualScreens.Supports(system) || !DualScreens.Keys.Contains(key)) options[key] = value;
        return options;
    }

    // MARK: Storage

    private static string FilePath => Path.Combine(AppPaths.Root, "game-preferences.json");
    private static Dictionary<Guid, GamePreferences>? _all;

    private static Dictionary<Guid, GamePreferences> All()
    {
        if (_all != null) return _all;
        try
        {
            if (File.Exists(FilePath)) _all = JsonSerializer.Deserialize<Dictionary<Guid, GamePreferences>>(File.ReadAllText(FilePath));
        }
        catch (Exception error) { Log.Write("game preferences: " + error.Message); }
        return _all ??= new();
    }

    public static GamePreferences For(Guid game)
    {
        lock (FilePathLock) return All().TryGetValue(game, out var found) ? found : new GamePreferences();
    }

    private static readonly object FilePathLock = new();

    public void Save(Guid game)
    {
        lock (FilePathLock)
        {
            All()[game] = this;
            try { AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(All(), new JsonSerializerOptions { WriteIndented = true })); }
            catch (IOException error) { Log.Write("game preferences: " + error.Message); }
        }
    }

    // MARK: Controls (the iPhone's profile and rumbleOff)
    /// The controller profile this game uses (ControlProfiles.Named id); null follows the console's.
    public string? ControlProfile { get; set; }
    /// True: no rumble in this game, even with Settings' controller rumble on.
    public bool? RumbleOff { get; set; }
}
