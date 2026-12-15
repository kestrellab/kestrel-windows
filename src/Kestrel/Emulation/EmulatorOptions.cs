using System.Text;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// The settings of the whole emulators (Ryujinx, Xenia, RPCS3, Lichii, Cemu, Vita3K) that a game can choose in its pause card's Game
/// settings: only for that emulator's games, kept per game with the game's other choices (GamePreferences'
/// OwnCoreOptions, under keys that start with the emulator's name, so nothing a libretro core reads).
///
/// Where Kestrel Lab already has a setting for the same thing, Kestrel Lab's wins and the emulator's is left out:
/// - language: Kestrel Lab's Game language (Settings, or this game's own), told to each emulator in its own words;
/// - volume: Kestrel Lab's game volume;
/// - controllers: Kestrel Lab's controller settings and seats (Switch);
/// - internet and updates: always off (no guest internet, no updater, no Nintendo or Sony servers).
/// Defaults are the emulator's own, except where another suits a PC better (Switch games docked, Xbox Live Arcade
/// games as the full game).
public static class EmulatorOptions
{
    public sealed record Option(string Key, string Title, string Category, string Info, (string Value, string Label)[] Values, string Default,
        bool Live = false);

    private static (string, string)[] OnOff => new[] { ("on", "On"), ("off", "Off") };
    private static (string, string)[] TrueFalse => new[] { ("true", "On"), ("false", "Off") };

    public static IReadOnlyList<Option> For(GameSystem system) => system switch
    {
        GameSystem.nintendoSwitch => Ryujinx,
        GameSystem.xbox360 => Xenia,
        GameSystem.ps3 => Rpcs3,
        GameSystem.nintendoSwitch2 => Lichii,
        GameSystem.wiiu => Cemu,
        GameSystem.vita => Vita3K,
        _ => Array.Empty<Option>(),
    };

    public static bool Supports(GameSystem system) => For(system).Count > 0;

    /// This game's value for an option: its own choice, else the default.
    public static string Value(GamePreferences prefs, Option option) =>
        prefs.OwnCoreOptions.TryGetValue(option.Key, out var value) && option.Values.Any(v => v.Value == value) ? value : option.Default;

    public static string Label(GamePreferences prefs, Option option)
    {
        var value = Value(prefs, option);
        return option.Values.FirstOrDefault(v => v.Value == value).Label ?? value;
    }

    /// How many options this game changed from their defaults.
    public static int Changed(GamePreferences prefs, GameSystem system) =>
        For(system).Count(o => prefs.OwnCoreOptions.TryGetValue(o.Key, out var v) && v != o.Default);

    // MARK: Ryujinx (Switch)

    private static readonly Option[] Ryujinx =
    {
        new("ryujinx_docked", "Console mode", "Display", "Docked is a Switch on a TV (higher resolution in most games); handheld is the Switch in your hands. Changes at once.",
            new[] { ("docked", "Docked"), ("handheld", "Handheld") }, "docked", Live: true),
        new("ryujinx_resolution", "Resolution", "Display", "How sharp the picture is: a multiple of the Switch's own (720p handheld, 1080p docked). Higher needs a faster graphics card.",
            new[] { ("1", "Native"), ("2", "2×"), ("3", "3×"), ("4", "4×") }, "1"),
        new("ryujinx_aspect", "Aspect ratio", "Display", "The picture's shape. Games are made for 16:9; others stretch or need a widescreen mod.",
            new[] { ("Fixed16x9", "16:9"), ("Fixed4x3", "4:3"), ("Fixed16x10", "16:10"), ("Fixed21x9", "21:9"), ("Fixed32x9", "32:9"), ("Stretched", "Stretch to the window") }, "Fixed16x9"),
        new("ryujinx_vsync", "VSync", "Display", "On keeps the game at its own speed. Off runs as fast as your PC can (some games then run too fast).",
            new[] { ("Switch", "On"), ("Unbounded", "Off") }, "Switch"),
        new("ryujinx_anisotropy", "Texture filtering", "Graphics", "Sharper textures seen at an angle. Auto uses what the game asks for.",
            new[] { ("-1", "Auto"), ("2", "2×"), ("4", "4×"), ("8", "8×"), ("16", "16×") }, "-1"),
        new("ryujinx_textureRecompression", "Texture recompression", "Graphics", "Saves graphics memory on cards with 4 GB or less, at some cost in quality.",
            OnOff, "off"),
        new("ryujinx_shaderCache", "Shader cache", "Graphics", "Keeps compiled shaders between plays, so stutter happens only the first time.",
            OnOff, "on"),
        new("ryujinx_macroHle", "Macro HLE", "Graphics", "Runs common GPU macros natively: faster. Turn off only if a game draws wrongly.",
            OnOff, "on"),
        new("ryujinx_threading", "Graphics threading", "Graphics", "Draws on a thread of its own. Auto is best for almost every PC.",
            new[] { ("Auto", "Auto"), ("On", "On"), ("Off", "Off") }, "Auto"),
        new("ryujinx_pptc", "CPU cache (PPTC)", "System", "Keeps the game's translated code between plays, so it starts faster after the first time.",
            OnOff, "on"),
        new("ryujinx_memory", "Memory", "System", "The Switch has 4 GB. More helps only with mods that need it.",
            new[] { ("MemoryConfiguration4GiB", "4 GB"), ("MemoryConfiguration6GiB", "6 GB"), ("MemoryConfiguration8GiB", "8 GB") }, "MemoryConfiguration4GiB"),
        new("ryujinx_memoryManager", "Memory mode", "System", "Fastest maps the game's memory straight onto your PC's. Choose a safer one if a game crashes.",
            new[] { ("HostMappedUnsafe", "Fastest"), ("HostMapped", "Host mapped"), ("SoftwarePageTable", "Software (slowest)") }, "HostMappedUnsafe"),
        new("ryujinx_region", "Region", "System", "The console's region. A few games show region-specific content.",
            new[] { ("USA", "Americas"), ("Europe", "Europe"), ("Japan", "Japan"), ("Australia", "Australia"), ("Korea", "Korea"), ("China", "China"), ("Taiwan", "Taiwan") }, "USA"),
        new("ryujinx_ignoreMissingServices", "Ignore missing services", "System", "Lets some games start that ask for a system service Ryujinx doesn't have yet. They may still not work.",
            OnOff, "off"),
        new("ryujinx_controller", "Switch controller", "Controls", "The controller the game is told is connected. Automatic is a Pro Controller, or Handheld for games that refuse one. Pro Controller is what most games expect; Handheld is the Switch held in your hands, like a Switch Lite (it keeps the console in handheld mode); Joy-Con pair is two Joy-Con used as one controller.",
            new[] { ("auto", "Automatic"), ("pro", "Pro Controller"), ("handheld", "Handheld"), ("pair", "Joy-Con pair") }, "auto"),
    };

    /// The name Switch games call the player (Settings > Online, Switch): up to 10 characters, at most 32 bytes of UTF-8,
    /// one line; empty means "Player". As on the iPhone.
    public const int SwitchPlayerNameLimit = 10;

    public static string CleanSwitchPlayerName(string? text)
    {
        var line = new string((text ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        var info = new System.Globalization.StringInfo(line);
        if (info.LengthInTextElements > SwitchPlayerNameLimit) line = info.SubstringByTextElements(0, SwitchPlayerNameLimit);
        while (Encoding.UTF8.GetByteCount(line) > 32) line = line[..^1];
        return line.Trim();
    }

    public static string SwitchPlayerName() => CleanSwitchPlayerName(OnlinePlay.Current.SwitchPlayerName) is { Length: > 0 } name ? name : "Player";

    /// What the Ryujinx bridge's Start reads: each option without its prefix, and the language.
    public static Dictionary<string, string> RyujinxStart(Game game)
    {
        var prefs = GamePreferences.For(game.Id);
        var options = Ryujinx.ToDictionary(o => o.Key["ryujinx_".Length..], o => Value(prefs, o));
        options["language"] = LanguageValue(game, prefs) ?? "AmericanEnglish";
        options["playerName"] = SwitchPlayerName();
        // Local wireless over internet (OnlinePlay): the LDN server and passphrase, empty when it's off.
        foreach (var (key, value) in OnlinePlay.SwitchStart(game.Id)) options[key] = value;
        return options;
    }

    // MARK: Xenia (Xbox 360)

    private static readonly Option[] Xenia =
    {
        new("xenia_gpu", "Graphics", "Display", "Direct3D 12 is the most tested on Windows; Vulkan suits some games and cards better. Auto picks Direct3D 12.",
            new[] { ("any", "Auto"), ("d3d12", "Direct3D 12"), ("vulkan", "Vulkan") }, "any"),
        new("xenia_resolution", "Resolution", "Display", "A multiple of the Xbox 360's 720p. Higher needs a faster graphics card; some games show seams above 1×.",
            new[] { ("1", "Native (720p)"), ("2", "2×"), ("3", "3×") }, "1"),
        new("xenia_vsync", "VSync", "Display", "On avoids tearing and keeps games at their speed.", TrueFalse, "true"),
        new("xenia_framerate", "Frame rate limit", "Display", "The most frames a second. Unlimited can make games run too fast.",
            new[] { ("60", "60"), ("30", "30"), ("120", "120"), ("0", "Unlimited") }, "60"),
        new("xenia_letterbox", "Keep aspect ratio", "Display", "Bars around the picture keep its shape; off stretches it to the window.", TrueFalse, "true"),
        new("xenia_aa", "Anti-aliasing", "Graphics", "Smooths jagged edges after the picture is drawn (FXAA).",
            new[] { ("", "Off"), ("fxaa", "FXAA"), ("fxaa_extreme", "FXAA extreme") }, ""),
        new("xenia_scaling", "Scaling and sharpening", "Graphics", "How the picture is fitted to the window: AMD FidelityFX CAS sharpens, FSR upscales.",
            new[] { ("", "Auto"), ("bilinear", "Bilinear"), ("cas", "FidelityFX CAS"), ("fsr", "FidelityFX FSR") }, ""),
        new("xenia_readback", "Render readback", "Graphics", "Fast suits most games. Full is the most accurate (and slowest); off fixes a few games' graphics.",
            new[] { ("fast", "Fast"), ("full", "Full"), ("none", "Off") }, "fast"),
        new("xenia_license", "License", "System", "Xbox Live Arcade games: Full game unlocks the whole game; Trial plays the demo.",
            new[] { ("1", "Full game"), ("0", "Trial") }, "1"),
        new("xenia_mountCache", "Cache partition", "System", "Some games need the console's cache partition to save or load.", TrueFalse, "true"),
    };

    /// Xenia's command-line settings for this game (it reads --name=value for any setting).
    public static IEnumerable<string> XeniaArguments(Game game)
    {
        var prefs = GamePreferences.For(game.Id);
        string V(string key) => Value(prefs, Xenia.First(o => o.Key == key));
        yield return $"--gpu={V("xenia_gpu")}";
        yield return $"--draw_resolution_scale_x={V("xenia_resolution")}";
        yield return $"--draw_resolution_scale_y={V("xenia_resolution")}";
        yield return $"--vsync={V("xenia_vsync")}";
        yield return $"--framerate_limit={V("xenia_framerate")}";
        yield return $"--present_letterbox={V("xenia_letterbox")}";
        // Empty is Xenia's own default: left out rather than passed empty.
        if (V("xenia_aa") is { Length: > 0 } aa) yield return $"--postprocess_antialiasing={aa}";
        if (V("xenia_scaling") is { Length: > 0 } scaling) yield return $"--postprocess_scaling_and_sharpening={scaling}";
        yield return $"--readback_resolve={V("xenia_readback")}";
        yield return $"--license_mask={V("xenia_license")}";
        yield return $"--mount_cache={V("xenia_mountCache")}";
    }

    // MARK: RPCS3 (PS3)

    private static readonly Option[] Rpcs3 =
    {
        new("rpcs3_renderer", "Graphics", "Display", "Vulkan is the fastest and most compatible; OpenGL is for cards without Vulkan.",
            new[] { ("Vulkan", "Vulkan"), ("OpenGL", "OpenGL") }, "Vulkan"),
        new("rpcs3_resolution", "Output resolution", "Display", "What the game is told the TV is. 720p is what most games are made for.",
            new[] { ("1280x720", "720p"), ("1920x1080", "1080p"), ("720x480", "480p") }, "1280x720"),
        new("rpcs3_scale", "Resolution scale", "Display", "Draws the game sharper than the PS3 did. Higher needs a faster graphics card.",
            new[] { ("100", "Native"), ("150", "150%"), ("200", "200%"), ("300", "300%") }, "100"),
        new("rpcs3_aspect", "Aspect ratio", "Display", "The TV shape the game is told about.", new[] { ("16:9", "16:9"), ("4:3", "4:3") }, "16:9"),
        new("rpcs3_stretch", "Stretch to the window", "Display", "Fills the window instead of keeping the picture's shape.", TrueFalse, "false"),
        new("rpcs3_frameLimit", "Frame limit", "Display", "Auto keeps games at their speed. Off can make them run too fast.",
            new[] { ("Auto", "Auto"), ("Off", "Off"), ("30", "30"), ("50", "50"), ("60", "60"), ("120", "120"), ("PS3 Native", "PS3 native"), ("Display", "Display rate") }, "Auto"),
        new("rpcs3_vsync", "VSync", "Display", "Avoids tearing. Adaptive allows tearing only when a frame is late.",
            new[] { ("Disabled", "Off"), ("Adaptive", "Adaptive"), ("Full", "On") }, "Disabled"),
        new("rpcs3_upscaling", "Upscaling", "Graphics", "How the picture is fitted to the window. FSR sharpens it.",
            new[] { ("Bilinear", "Bilinear"), ("Nearest", "Nearest"), ("FidelityFX Super Resolution", "FidelityFX FSR") }, "Bilinear"),
        new("rpcs3_anisotropy", "Texture filtering", "Graphics", "Sharper textures seen at an angle. Auto uses what the game asks for.",
            new[] { ("0", "Auto"), ("2", "2×"), ("4", "4×"), ("8", "8×"), ("16", "16×") }, "0"),
        new("rpcs3_shaders", "Shader mode", "Graphics", "How shaders are built: the default avoids stutter by drawing with an interpreter until each is ready.",
            new[] { ("Async Recompiler with Shader Interpreter", "Async with interpreter"), ("Async Recompiler (multi-threaded)", "Async"), ("Legacy Recompiler (single-threaded)", "Legacy"), ("Shader Interpreter only", "Interpreter only") }, "Async Recompiler with Shader Interpreter"),
        new("rpcs3_writeColorBuffers", "Write color buffers", "Graphics", "Fixes missing or flickering graphics in some games, at a cost in speed.", TrueFalse, "false"),
        new("rpcs3_strict", "Strict rendering", "Graphics", "The most accurate drawing. Slower; only for games that draw wrongly.", TrueFalse, "false"),
        new("rpcs3_zcull", "Relaxed ZCULL sync", "Graphics", "Faster in some games that wait on the GPU; may cause flicker.", TrueFalse, "false"),
        new("rpcs3_spuBlock", "SPU block size", "Processor", "Safe works everywhere. Mega and Giga are faster in some games and break others.",
            new[] { ("Safe", "Safe"), ("Mega", "Mega"), ("Giga", "Giga") }, "Safe"),
        new("rpcs3_spuThreads", "SPU threads", "Processor", "How many PC threads run the PS3's SPUs at once. Auto suits most.",
            new[] { ("0", "Auto"), ("1", "1"), ("2", "2"), ("3", "3"), ("4", "4"), ("5", "5"), ("6", "6") }, "0"),
        new("rpcs3_accurateRsx", "Accurate RSX reservations", "Processor", "Fixes a few games that hang or crash. Slower.", TrueFalse, "false"),
    };

    /// RPCS3's settings for this game, as a config file it applies over its own (--config).
    public static string Rpcs3Config(Game game)
    {
        var prefs = GamePreferences.For(game.Id);
        string V(string key) => Value(prefs, Rpcs3.First(o => o.Key == key));
        static string Q(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";
        var text = new StringBuilder();
        text.AppendLine("Core:");
        text.AppendLine($"  SPU Block Size: {Q(V("rpcs3_spuBlock"))}");
        text.AppendLine($"  Preferred SPU Threads: {V("rpcs3_spuThreads")}");
        text.AppendLine($"  Accurate RSX reservation access: {V("rpcs3_accurateRsx")}");
        text.AppendLine("Video:");
        text.AppendLine($"  Renderer: {Q(V("rpcs3_renderer"))}");
        text.AppendLine($"  Resolution: {Q(V("rpcs3_resolution"))}");
        text.AppendLine($"  Aspect ratio: {Q(V("rpcs3_aspect"))}");
        text.AppendLine($"  Frame limit: {Q(V("rpcs3_frameLimit"))}");
        text.AppendLine($"  VSync Mode: {Q(V("rpcs3_vsync"))}");
        text.AppendLine($"  Shader Mode: {Q(V("rpcs3_shaders"))}");
        text.AppendLine($"  Write Color Buffers: {V("rpcs3_writeColorBuffers")}");
        text.AppendLine($"  Stretch To Display Area: {V("rpcs3_stretch")}");
        text.AppendLine($"  Strict Rendering Mode: {V("rpcs3_strict")}");
        text.AppendLine($"  Relaxed ZCULL Sync: {V("rpcs3_zcull")}");
        text.AppendLine($"  Resolution Scale: {V("rpcs3_scale")}");
        text.AppendLine($"  Anisotropic Filter Override: {V("rpcs3_anisotropy")}");
        text.AppendLine($"  Output Scaling Mode: {Q(V("rpcs3_upscaling"))}");
        if (LanguageValue(game, prefs) is string language)
        {
            text.AppendLine("System:");
            text.AppendLine($"  Language: {Q(language)}");
        }
        return text.ToString();
    }

    // MARK: Lichii (Switch 2)

    private static readonly Option[] Lichii =
    {
        new("lichii_docked", "Console mode", "Display", "Docked is the console on a TV (higher resolution in most games); handheld is in your hands.",
            new[] { ("1", "Docked"), ("0", "Handheld") }, "1"),
        new("lichii_resolution", "Resolution", "Display", "A multiple of the console's own resolution. Higher needs a faster graphics card.",
            new[] { ("3", "Native"), ("5", "1.5×"), ("6", "2×"), ("7", "3×"), ("8", "4×") }, "3"),
        new("lichii_aspect", "Aspect ratio", "Display", "The picture's shape. Games are made for 16:9.",
            new[] { ("0", "16:9"), ("1", "4:3"), ("2", "21:9"), ("3", "16:10"), ("4", "Stretch to the window") }, "0"),
        new("lichii_vsync", "VSync", "Display", "On (FIFO) keeps the game at its speed without tearing. Mailbox lowers delay; off allows tearing.",
            new[] { ("2", "On"), ("1", "Mailbox"), ("0", "Off") }, "2"),
        new("lichii_backend", "Graphics", "Graphics", "Vulkan is the fastest; OpenGL is for cards where Vulkan misbehaves.",
            new[] { ("1", "Vulkan"), ("0", "OpenGL") }, "1"),
        new("lichii_accuracy", "GPU accuracy", "Graphics", "High is the most accurate; Low is faster and fine for many games.",
            new[] { ("1", "High"), ("0", "Low") }, "1"),
        new("lichii_filter", "Scaling filter", "Graphics", "How the picture is fitted to the window. FSR sharpens it.",
            new[] { ("5", "ScaleForce"), ("1", "Bilinear"), ("0", "Nearest"), ("6", "FidelityFX FSR"), ("7", "Area") }, "5"),
        new("lichii_aa", "Anti-aliasing", "Graphics", "Smooths jagged edges.", new[] { ("1", "FXAA"), ("2", "SMAA"), ("0", "Off") }, "1"),
        new("lichii_anisotropy", "Texture filtering", "Graphics", "Sharper textures seen at an angle.",
            new[] { ("0", "Auto"), ("1", "Game's choice"), ("2", "2×"), ("3", "4×"), ("4", "8×"), ("5", "16×") }, "0"),
        new("lichii_asyncShaders", "Asynchronous shaders", "Graphics", "Builds shaders in the background: less stutter, sometimes a frame of missing graphics.",
            TrueFalse, "true"),
        new("lichii_diskShaders", "Shader cache", "Graphics", "Keeps compiled shaders between plays.", TrueFalse, "true"),
    };

    /// Lichii's settings for this game: an ini in its own format (key\default=false, then the value), given with -c.
    public static string LichiiConfig(Game game)
    {
        var prefs = GamePreferences.For(game.Id);
        string V(string key) => Value(prefs, Lichii.First(o => o.Key == key));
        var text = new StringBuilder();
        void Set(string key, string value)
        {
            text.Append(key).Append("\\default=false\n");
            text.Append(key).Append('=').Append(value).Append('\n');
        }
        text.Append("[Renderer]\n");
        Set("backend", V("lichii_backend"));
        Set("resolution_setup", V("lichii_resolution"));
        Set("aspect_ratio", V("lichii_aspect"));
        Set("use_vsync", V("lichii_vsync"));
        Set("gpu_accuracy", V("lichii_accuracy"));
        Set("scaling_filter", V("lichii_filter"));
        Set("anti_aliasing", V("lichii_aa"));
        Set("max_anisotropy", V("lichii_anisotropy"));
        Set("use_asynchronous_shaders", V("lichii_asyncShaders"));
        Set("use_disk_shader_cache", V("lichii_diskShaders"));
        text.Append("[System]\n");
        Set("use_docked_mode", V("lichii_docked"));
        if (LanguageValue(game, prefs) is string language) Set("language_index", language);
        return text.ToString();
    }

    // MARK: Cemu (Wii U)

    private static readonly Option[] Cemu =
    {
        new("cemu_gamepad", "Screens", "Display", "Both screens: the TV picture, and the Wii U GamePad's own screen in a second window beside it. TV only or GamePad only shows just that one.",
            new[] { ("true", "Both screens"), ("false", "TV only"), ("pad", "GamePad only") }, "true"),
        new("cemu_swap", "Swap screens", "Display", "Swaps the TV and GamePad pictures: the GamePad's in the main window, the TV's in the GamePad window (with TV only, the GamePad's alone).",
            TrueFalse, "false"),
        new("cemu_api", "Graphics", "Graphics", "Vulkan is the fastest on most cards; OpenGL is for cards where Vulkan misbehaves.",
            new[] { ("1", "Vulkan"), ("0", "OpenGL") }, "1"),
        new("cemu_vsync", "VSync", "Display", "On keeps the game at its speed without tearing.", new[] { ("1", "On"), ("0", "Off") }, "1"),
        new("cemu_scaling", "Fit to the window", "Display", "Keep the picture's shape, or stretch it to fill the window.",
            new[] { ("0", "Keep aspect ratio"), ("1", "Stretch") }, "0"),
        new("cemu_upscale", "Scaling filter", "Graphics", "How the picture is enlarged to the window.",
            new[] { ("1", "Bicubic"), ("0", "Bilinear"), ("2", "Hermite"), ("3", "Nearest") }, "1"),
        new("cemu_async", "Asynchronous shaders", "Graphics", "Vulkan: builds shaders in the background, so less stutter the first time something is drawn.",
            TrueFalse, "true"),
    };

    /// Writes this game's choices into Cemu's settings.xml before it starts (Cemu keeps the rest of the file as it was).
    public static void ApplyCemu(Game game, string settingsFile)
    {
        var prefs = GamePreferences.For(game.Id);
        string V(string key) => Value(prefs, Cemu.First(o => o.Key == key));
        System.Xml.Linq.XDocument document;
        try { document = System.Xml.Linq.XDocument.Load(settingsFile); }
        catch (Exception) { document = new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement("content")); }
        var root = document.Root ?? new System.Xml.Linq.XElement("content");
        if (document.Root == null) document.Add(root);
        System.Xml.Linq.XElement Element(System.Xml.Linq.XElement parent, string name)
        {
            var found = parent.Element(name);
            if (found == null) parent.Add(found = new System.Xml.Linq.XElement(name));
            return found;
        }
        var screens = CemuScreens(game);
        // The GamePad window: with both screens, and when swapped (it then shows the TV).
        Element(root, "open_pad").Value = screens == "swap" || (screens == null && V("cemu_gamepad") == "true") ? "true" : "false";
        if (LanguageValue(game, prefs) is string language) Element(root, "console_language").Value = language;
        var graphic = Element(root, "Graphic");
        Element(graphic, "api").Value = V("cemu_api");
        Element(graphic, "VSync").Value = V("cemu_vsync");
        Element(graphic, "FullscreenScaling").Value = V("cemu_scaling");
        Element(graphic, "UpscaleFilter").Value = V("cemu_upscale");
        Element(graphic, "AsyncCompile").Value = V("cemu_async");
        document.Save(settingsFile);
    }

    /// What Cemu's main window shows instead of the TV (cemu-0004-kestrel-screens.patch, KESTREL_CEMU_SCREENS): "pad" for the
    /// GamePad alone, "swap" for the GamePad with the TV in the GamePad window; null for the TV as usual.
    public static string? CemuScreens(Game game)
    {
        var prefs = GamePreferences.For(game.Id);
        string V(string key) => Value(prefs, Cemu.First(o => o.Key == key));
        var swap = V("cemu_swap") == "true";
        return V("cemu_gamepad") switch
        {
            "pad" => "pad",
            "true" => swap ? "swap" : null,
            _ => swap ? "pad" : null,
        };
    }

    // MARK: Vita3K (PS Vita)

    private static readonly Option[] Vita3K =
    {
        new("vita3k_touch", "Vita touch input", "Controls", "What the mouse touches: the front screen, the rear pad, or both (left button the front, right button the rear). A controller's touchpad is always the rear pad.",
            new[] { ("front", "Front screen"), ("rear", "Rear pad"), ("both", "Front and rear") }, "front"),
    };

    /// Vita3K's settings for this game: the touch input (vita3k-0005-kestrel-touch-mode.patch, KESTREL_VITA_TOUCH) and the
    /// system language, written into its config.yml before it starts (it runs with -w, so it keeps the file as it is).
    public static void ApplyVita3K(Game game, string dataFolder, IDictionary<string, string?> environment)
    {
        var prefs = GamePreferences.For(game.Id);
        environment["KESTREL_VITA_TOUCH"] = Value(prefs, Vita3K[0]);
        if (LanguageValue(game, prefs) is not string language) return;
        var config = Path.Combine(dataFolder, "config.yml");
        // Without the file Vita3K starts with its own defaults and writes one; the language applies from the next start.
        if (!File.Exists(config)) return;
        var lines = File.ReadAllLines(config).ToList();
        var at = lines.FindIndex(l => l.StartsWith("sys-lang:", StringComparison.Ordinal));
        if (at >= 0) lines[at] = "sys-lang: " + language;
        else
        {
            var end = lines.FindLastIndex(l => l.TrimEnd() == "...");
            lines.Insert(end >= 0 ? end : lines.Count, "sys-lang: " + language);
        }
        File.WriteAllLines(config, lines);
    }

    // MARK: Language

    /// The language Kestrel Lab's Game language gives this game, in the emulator's own words (GameLanguages).
    private static string? LanguageValue(Game game, GamePreferences prefs) =>
        GameLanguages.For(game.System) is { } console && GameLanguages.Resolve(prefs.Language, game.System, AppSettings.Shared?.GameLanguage) is { } spoken
            ? console.ValueFor(spoken) : null;
}
