using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// A libretro core DLL, driven through its retro_* functions: the C# counterpart of the iOS LibretroCore/LibretroHost.
/// One core runs at a time (the callbacks are static, as libretro's are global), always on the session's thread.
public sealed unsafe class LibretroCore : IDisposable
{
    // MARK: libretro.h

    private const uint EnvExperimental = 0x10000;
    private const uint EnvSetRotation = 1, EnvGetCanDupe = 3, EnvSetMessage = 6, EnvShutdown = 7, EnvSetPerformanceLevel = 8, EnvGetSystemDirectory = 9,
        EnvSetPixelFormat = 10, EnvSetInputDescriptors = 11, EnvGetVariable = 15, EnvSetVariables = 16, EnvGetVariableUpdate = 17,
        EnvSetSupportNoGame = 18, EnvGetLogInterface = 27, EnvGetSaveDirectory = 31, EnvSetSystemAvInfo = 32,
        EnvSetSubsystemInfo = 34, EnvSetControllerInfo = 35, EnvSetMemoryMaps = 36, EnvSetGeometry = 37, EnvGetLanguage = 39,
        EnvSetSerializationQuirks = 44, EnvGetAudioVideoEnable = 47, EnvGetFastForwarding = 49, EnvGetInputBitmasks = 51,
        EnvGetCoreOptionsVersion = 52, EnvSetCoreOptionsDisplay = 55, EnvGetMessageInterfaceVersion = 59, EnvSetContentInfoOverride = 65,
        EnvGetGameInfoExt = 66, EnvSetCoreOptions = 53, EnvSetCoreOptionsIntl = 54, EnvSetCoreOptionsV2 = 67, EnvSetCoreOptionsV2Intl = 68;

    public const uint DeviceJoypad = 1, DeviceAnalog = 5, DeviceLightgun = 4;
    private const uint DeviceMouse = 2, DeviceKeyboard = 3, EnvSetKeyboardCallback = 12;
    public const uint JoypadMask = 256;
    public const uint MemorySaveRam = 0;

    private const uint EnvSetHwRender = 14, EnvGetPreferredHwRender = 56;
    private const uint EnvGetHwRenderInterface = 41, EnvSetHwRenderContextNegotiationInterface = 43,
        EnvGetHwRenderContextNegotiationInterfaceSupport = 73;
    private const uint EnvGetRumbleInterface = 23, EnvGetSensorInterface = 25;
    /// Rumble requests from the core: port, strong motor, strength (0-65535).
    public static Action<int, bool, ushort>? Rumble;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte SetRumbleState(uint port, int effect, ushort strength)
    {
        Rumble?.Invoke((int)port, effect == 0, strength);
        return 1;
    }

    private const uint EnvSetDiskControl = 13, EnvGetDiskControlVersion = 57, EnvSetDiskControlExt = 58;

    // MARK: Disc changing (retro_disk_control_callback, and the _ext one with the same first seven entries)

    [StructLayout(LayoutKind.Sequential)]
    private struct DiskControl
    {
        public delegate* unmanaged[Cdecl]<byte, byte> SetEjectState;
        public delegate* unmanaged[Cdecl]<byte> GetEjectState;
        public delegate* unmanaged[Cdecl]<uint> GetImageIndex;
        public delegate* unmanaged[Cdecl]<uint, byte> SetImageIndex;
        public delegate* unmanaged[Cdecl]<uint> GetNumImages;
    }

    private DiskControl _disk;
    public bool HasDiskControl => _disk.GetNumImages != null;
    /// How many discs the game has (an .m3u lists them), on the core's thread.
    public int DiscCount => HasDiskControl ? (int)_disk.GetNumImages() : 0;
    public int DiscIndex => HasDiskControl ? (int)_disk.GetImageIndex() : 0;

    /// Opens the tray, puts in disc `index` (from 0) and closes it, as a player would. On the core's thread.
    public bool InsertDisc(int index)
    {
        if (!HasDiskControl || index < 0 || index >= DiscCount) return false;
        if (_disk.SetEjectState(1) == 0) return false;
        var ok = _disk.SetImageIndex((uint)index) != 0;
        _disk.SetEjectState(0);
        return ok;
    }

    /// Fast-forward on: cores that can skip work while it is on (iOS reports the same).
    public volatile bool FastForwarding;
    private const uint HwContextOpenGl = 1, HwContextOpenGlCore = 3, HwContextVulkan = 6;
    /// What a hardware-rendering core passes to video_refresh for "the frame is in the framebuffer".
    private static readonly void* HwFrameBufferValid = (void*)-1;

    /// OpenGL for cores that draw with the GPU; null for software cores.
    private GlContext? _gl;
    /// Vulkan for cores that draw with it, when the game chose Vulkan (WantsVulkan); null otherwise.
    private VulkanHost? _vk;
    /// The core's retro_hw_render_context_negotiation_interface_vulkan, and whether its context_reset has run.
    private IntPtr _vkNegotiation;
    private bool _vkContextReset;
    private delegate* unmanaged<void> _contextReset, _contextDestroy;

    private const int PixelFormat0Rgb1555 = 0, PixelFormatXrgb8888 = 1, PixelFormatRgb565 = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemInfo
    {
        public IntPtr LibraryName, LibraryVersion, ValidExtensions;
        public byte NeedFullpath, BlockExtract;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GameGeometry
    {
        public uint BaseWidth, BaseHeight, MaxWidth, MaxHeight;
        public float AspectRatio;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemTiming
    {
        public double Fps, SampleRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemAvInfo
    {
        public GameGeometry Geometry;
        public SystemTiming Timing;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GameInfo
    {
        public IntPtr Path, Data;
        public nuint Size;
        public IntPtr Meta;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Variable
    {
        public IntPtr Key, Value;
    }

    // MARK: Exports

    private IntPtr _library;
    private delegate* unmanaged<void> _init, _deinit, _run, _reset, _unloadGame;
    private delegate* unmanaged<uint> _apiVersion;
    private delegate* unmanaged<SystemInfo*, void> _getSystemInfo;
    private delegate* unmanaged<SystemAvInfo*, void> _getAvInfo;
    private delegate* unmanaged<IntPtr, void> _setEnvironment, _setVideoRefresh, _setAudioSample, _setAudioSampleBatch, _setInputPoll, _setInputState;
    private delegate* unmanaged<uint, uint, void> _setControllerPortDevice;
    private delegate* unmanaged<GameInfo*, byte> _loadGame;
    private delegate* unmanaged<nuint> _serializeSize;
    private delegate* unmanaged<void*, nuint, byte> _serialize, _unserialize;
    private delegate* unmanaged<void> _cheatReset;
    private delegate* unmanaged<uint, byte, byte*, void> _cheatSet;

    /// Replaces the core's cheats with these codes (retro_cheat_reset, then retro_cheat_set each). On the core's thread.
    public void SetCheats(IReadOnlyList<string> codes)
    {
        if (_cheatReset == null || _cheatSet == null) return;
        _cheatReset();
        for (var i = 0; i < codes.Count; i++)
        {
            var text = Marshal.StringToCoTaskMemUTF8(codes[i]);
            try { _cheatSet((uint)i, 1, (byte*)text); }
            finally { Marshal.FreeCoTaskMem(text); }
        }
    }
    // Kestrel Lab's (Texel's) core patches: direct cheat writes and the game's identity.
    private delegate* unmanaged<uint*, nuint, byte> _dolphinCheats, _pspCheats;
    private delegate* unmanaged<uint*, uint, void> _dreamcastCheats;
    private delegate* unmanaged<byte*, ushort*, byte> _dolphinDiscId;
    private delegate* unmanaged<ulong> _n3dsTitleId;

    /// Installs the enabled cheats the way this console's core takes them (iOS installCheats). On the core's thread.
    public void InstallCheats(GameSystem system, IEnumerable<GameCheat> cheats)
    {
        var enabled = cheats.Where(cheat => cheat.Enabled).ToList();
        uint[] Words(Func<string, uint[]?> parse) => enabled.Select(cheat => parse(cheat.Code)).OfType<uint[]>().SelectMany(w => w).ToArray();
        switch (system)
        {
            case GameSystem.gamecube or GameSystem.wii:
                if (_dolphinCheats == null) return;
                var dolphin = Words(ConsoleCheats.DolphinWords);
                fixed (uint* words = dolphin) _dolphinCheats(words, (nuint)(dolphin.Length / 2));
                return;
            case GameSystem.psp:
                if (_pspCheats == null) return;
                var psp = Words(ConsoleCheats.PspWords);
                fixed (uint* words = psp) _pspCheats(words, (nuint)(psp.Length / 2));
                return;
            case GameSystem.dreamcast:
                if (_dreamcastCheats == null) return;
                var triples = enabled.Select(cheat => ConsoleCheats.DreamcastWrite(cheat.Code)).OfType<(uint offset, uint width, uint value)>()
                    .Take(256).SelectMany(w => new[] { w.offset, w.width, w.value }).ToArray();
                fixed (uint* words = triples) _dreamcastCheats(words, (uint)(triples.Length / 3));
                return;
            default:
                SetCheats(GameCheats.CoreCodes(system, enabled));
                return;
        }
    }

    public GameCheats.Identity CheatIdentity()
    {
        if (_dolphinDiscId != null)
        {
            var id = stackalloc byte[8];
            ushort revision = 0;
            if (_dolphinDiscId(id, &revision) != 0)
            {
                var text = System.Text.Encoding.ASCII.GetString(id, 6);
                if (text.All(char.IsAsciiLetterOrDigit)) return new GameCheats.Identity(text, revision);
            }
        }
        if (_n3dsTitleId != null) return new GameCheats.Identity(TitleId: _n3dsTitleId());
        return new GameCheats.Identity();
    }

    private delegate* unmanaged<uint, void*> _getMemoryData;
    private delegate* unmanaged<uint, nuint> _getMemorySize;

    /// The core's own retro_get_memory_data and retro_get_memory_size, which RetroAchievements reads the game's memory
    /// through when the core gives no memory map (passed to kestrel_ra.dll as they are).
    internal IntPtr MemoryDataFunction => (IntPtr)_getMemoryData;
    internal IntPtr MemorySizeFunction => (IntPtr)_getMemorySize;

    /// A copy of the console's main memory (RETRO_MEMORY_SYSTEM_RAM), or null when the core gives none. On the core's thread.
    public byte[]? SystemRam()
    {
        if (_getMemoryData == null || _getMemorySize == null) return null;
        var data = _getMemoryData(2);
        var size = (long)_getMemorySize(2);
        return data == null || size <= 0 || size > int.MaxValue ? null : new ReadOnlySpan<byte>(data, (int)size).ToArray();
    }

    /// The SHA-1 of piece `piece` of `pieces` of the console's main memory: bytes size*piece/pieces up to
    /// size*(piece+1)/pieces (an empty piece when the core gives no memory). On the core's thread; nothing is copied.
    public byte[] SystemRamPieceHash(int piece, int pieces)
    {
        var data = _getMemoryData == null || _getMemorySize == null ? null : (byte*)_getMemoryData(2);
        var size = data == null ? 0 : (long)_getMemorySize(2);
        if (data == null || size <= 0) return System.Security.Cryptography.SHA1.HashData(ReadOnlySpan<byte>.Empty);
        long from = size * piece / pieces, to = size * (piece + 1) / pieces;
        return System.Security.Cryptography.SHA1.HashData(new ReadOnlySpan<byte>(data + from, (int)(to - from)));
    }

    // MARK: State

    private static LibretroCore? _current;
    private string _name = "";

    /// Whether this core (by name, the DLL without ".dll") is loaded for a game now (N3dsContent waits for it to close).
    public static bool IsRunning(string core) => _current is { } current && current._library != IntPtr.Zero
        && string.Equals(current._name, core, StringComparison.OrdinalIgnoreCase);

    /// Diagnostics for the self-test: every step and environment call, written as it happens.
    public static Action<string>? Trace;
    private readonly List<IntPtr> _allocations = new();
    private readonly Dictionary<string, IntPtr> _variables = new();
    private IntPtr _systemDirectory, _saveDirectory, _gamePath;
    private IntPtr _gameData;
    private bool _initialized, _loaded;
    private int _pixelFormat = PixelFormat0Rgb1555;

    public string Name { get; private set; } = "";
    public string Version { get; private set; } = "";
    public bool NeedsFullPath { get; private set; }
    public SystemAvInfo AvInfo { get; private set; }

    /// The newest picture, as 0xAARRGGBB pixels (Bgra8888 in memory), and its size. Guarded by FrameLock.
    public readonly object FrameLock = new();
    public uint[] Frame { get; private set; } = Array.Empty<uint>();
    public int FrameWidth { get; private set; }
    public int FrameHeight { get; private set; }
    public long FrameSerial { get; private set; }
    public float AspectRatio { get; private set; } = 4f / 3f;

    /// Sound the core made since the last TakeAudio, interleaved stereo at AvInfo.Timing.SampleRate.
    private short[] _audio = new short[16384];
    private int _audioCount;

    /// Which buttons each player holds (bit per retro joypad id), and analog sticks (port, stick, axis).
    public Func<int, int> Buttons = _ => 0;
    public Func<int, int, int, short> Axis = (_, _, _) => 0;
    /// A button's depth for cores that read buttons as analog (RETRO_DEVICE_INDEX_ANALOG_BUTTON): Dolphin's GameCube
    /// triggers, L2 and R2. 0 to 32767.
    public Func<int, int, short> AnalogButton = (_, _) => 0;

    public static LibretroCore Load(string dllPath, string systemDirectory, string saveDirectory)
    {
        var core = new LibretroCore();
        core._library = NativeLibrary.Load(dllPath);
        core._name = Path.GetFileNameWithoutExtension(dllPath);
        core.Bind();
        core._systemDirectory = core.Utf8(systemDirectory);
        core._saveDirectory = core.Utf8(saveDirectory);
        return core;
    }

    private void Bind()
    {
        IntPtr Export(string name) => NativeLibrary.GetExport(_library, name);
        _init = (delegate* unmanaged<void>)Export("retro_init");
        _deinit = (delegate* unmanaged<void>)Export("retro_deinit");
        _run = (delegate* unmanaged<void>)Export("retro_run");
        _reset = (delegate* unmanaged<void>)Export("retro_reset");
        _unloadGame = (delegate* unmanaged<void>)Export("retro_unload_game");
        _apiVersion = (delegate* unmanaged<uint>)Export("retro_api_version");
        _getSystemInfo = (delegate* unmanaged<SystemInfo*, void>)Export("retro_get_system_info");
        _getAvInfo = (delegate* unmanaged<SystemAvInfo*, void>)Export("retro_get_system_av_info");
        _setEnvironment = (delegate* unmanaged<IntPtr, void>)Export("retro_set_environment");
        _setVideoRefresh = (delegate* unmanaged<IntPtr, void>)Export("retro_set_video_refresh");
        _setAudioSample = (delegate* unmanaged<IntPtr, void>)Export("retro_set_audio_sample");
        _setAudioSampleBatch = (delegate* unmanaged<IntPtr, void>)Export("retro_set_audio_sample_batch");
        _setInputPoll = (delegate* unmanaged<IntPtr, void>)Export("retro_set_input_poll");
        _setInputState = (delegate* unmanaged<IntPtr, void>)Export("retro_set_input_state");
        _setControllerPortDevice = (delegate* unmanaged<uint, uint, void>)Export("retro_set_controller_port_device");
        _loadGame = (delegate* unmanaged<GameInfo*, byte>)Export("retro_load_game");
        _serializeSize = (delegate* unmanaged<nuint>)Export("retro_serialize_size");
        _serialize = (delegate* unmanaged<void*, nuint, byte>)Export("retro_serialize");
        _cheatReset = (delegate* unmanaged<void>)Export("retro_cheat_reset");
        _cheatSet = (delegate* unmanaged<uint, byte, byte*, void>)Export("retro_cheat_set");
        _unserialize = (delegate* unmanaged<void*, nuint, byte>)Export("retro_unserialize");
        _getMemoryData = (delegate* unmanaged<uint, void*>)Export("retro_get_memory_data");
        _getMemorySize = (delegate* unmanaged<uint, nuint>)Export("retro_get_memory_size");
        IntPtr Optional(string name) => NativeLibrary.TryGetExport(_library, name, out var address) ? address : IntPtr.Zero;
        _dolphinCheats = (delegate* unmanaged<uint*, nuint, byte>)Optional("texel_dolphin_set_direct_cheats");
        _pspCheats = (delegate* unmanaged<uint*, nuint, byte>)Optional("retro_texel_set_psp_cheats");
        _dreamcastCheats = (delegate* unmanaged<uint*, uint, void>)Optional("retro_texel_set_dreamcast_ram_cheats");
        _dolphinDiscId = (delegate* unmanaged<byte*, ushort*, byte>)Optional("texel_dolphin_get_disc_id");
        _n3dsTitleId = (delegate* unmanaged<ulong>)Optional("retro_texel_get_3ds_title_id");
    }

    private IntPtr Utf8(string text)
    {
        var pointer = Marshal.StringToCoTaskMemUTF8(text);
        _allocations.Add(pointer);
        return pointer;
    }

    /// Whether the core opens files of this type (its own list).
    public bool Opens(string extension)
    {
        SystemInfo info;
        _getSystemInfo(&info);
        return (Read(info.ValidExtensions) ?? "").Split('|').Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// The file types the core opens, from its own list (lower case, no dots).
    public string[] Extensions()
    {
        SystemInfo info;
        _getSystemInfo(&info);
        return (Read(info.ValidExtensions) ?? "").ToLowerInvariant().Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// For the package check: the core's name, version and extensions, and which of Kestrel Lab's patch exports it has,
    /// without starting it.
    public string Describe()
    {
        if (_apiVersion() != 1) return "libretro API version " + _apiVersion();
        SystemInfo info;
        _getSystemInfo(&info);
        var patches = new List<string>();
        if (_dolphinCheats != null) patches.Add("dolphin cheats");
        if (_pspCheats != null) patches.Add("psp cheats");
        if (_dreamcastCheats != null) patches.Add("dreamcast cheats");
        if (_n3dsTitleId != null) patches.Add("3ds title id");
        return $"{Read(info.LibraryName)} {Read(info.LibraryVersion)} [{Read(info.ValidExtensions)}]" + (patches.Count > 0 ? " + " + string.Join(", ", patches) : "");
    }

    private static string? Read(IntPtr text) => text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(text);

    /// retro_init, then the game. Throws with a message for the player when the core refuses the game.
    public void Start(string gamePath)
    {
        _current = this;
        if (_apiVersion() != 1) throw new InvalidOperationException("This core uses a different libretro version.");
        SystemInfo info;
        _getSystemInfo(&info);
        Name = Read(info.LibraryName) ?? "";
        Version = Read(info.LibraryVersion) ?? "";
        NeedsFullPath = info.NeedFullpath != 0;

        // A memory map belongs to the game that sent it; never let this game be read through the last one's.
        if (Achievements.WantsMemoryMap) Achievements.SetMemoryMap(null);
        Trace?.Invoke("set_environment");
        _setEnvironment((IntPtr)(delegate* unmanaged[Cdecl]<uint, void*, byte>)&Environment);
        Trace?.Invoke("init");
        _init();
        _initialized = true;
        // After retro_init, as RetroArch does: Mesen and Mesen-S keep these callbacks in objects retro_init creates.
        _setVideoRefresh((IntPtr)(delegate* unmanaged[Cdecl]<void*, uint, uint, nuint, void>)&VideoRefresh);
        _setAudioSample((IntPtr)(delegate* unmanaged[Cdecl]<short, short, void>)&AudioSample);
        _setAudioSampleBatch((IntPtr)(delegate* unmanaged[Cdecl]<short*, nuint, nuint>)&AudioSampleBatch);
        _setInputPoll((IntPtr)(delegate* unmanaged[Cdecl]<void>)&InputPoll);
        _setInputState((IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, uint, uint, short>)&InputState);

        var game = new GameInfo { Path = _gamePath = Utf8(gamePath) };
        if (!NeedsFullPath)
        {
            var bytes = File.ReadAllBytes(gamePath);
            _gameData = Marshal.AllocHGlobal(Math.Max(bytes.Length, 1));
            Marshal.Copy(bytes, 0, _gameData, bytes.Length);
            game.Data = _gameData;
            game.Size = (nuint)bytes.Length;
        }
        Trace?.Invoke("load_game");
        if (_loadGame(&game) == 0) throw new InvalidOperationException("The core couldn't open this game.");
        _loaded = true;
        Trace?.Invoke("controller ports");
        _setControllerPortDevice(0, DeviceJoypad);
        _setControllerPortDevice(1, DeviceJoypad);
        SystemAvInfo av;
        Trace?.Invoke("av info");
        _getAvInfo(&av);
        AvInfo = av;
        UpdateAspect(av.Geometry);
        if (_gl != null)
        {
            // The context is ready once the game is loaded; the core sets up its GL objects in context_reset.
            _gl.EnsureFramebuffer((int)Math.Max(av.Geometry.MaxWidth, av.Geometry.BaseWidth), (int)Math.Max(av.Geometry.MaxHeight, av.Geometry.BaseHeight));
            Trace?.Invoke("context_reset");
            LastMessage = null;
            if (_contextReset != null) _contextReset();
            ContextResetMessage = LastMessage;
        }
        else if (_vk != null)
        {
            // As RetroArch: the device (through the core's negotiation interface) once the game is loaded, then the
            // core's context_reset, which asks for the interface (GET_HW_RENDER_INTERFACE).
            Trace?.Invoke("vulkan device");
            if (!_vk.Start(_vkNegotiation, out var why))
            {
                HardwareError = "Vulkan couldn't start: " + why;
                Models.Log.Write("vulkan: " + why);
                throw new InvalidOperationException(HardwareError + ". Choose OpenGL for this game in its settings.");
            }
            Trace?.Invoke("context_reset");
            LastMessage = null;
            if (_contextReset != null) _contextReset();
            _vkContextReset = true;
            ContextResetMessage = LastMessage;
        }
    }

    /// The core's last on-screen message (RETRO_ENVIRONMENT_SET_MESSAGE), if any.
    public string? LastMessage { get; private set; }
    /// The message the core sent while setting up its graphics, after the game was loaded: Azahar opens the game
    /// there and reports a failure only this way.
    public string? ContextResetMessage { get; private set; }

    /// Whether the core draws with the GPU (it then needs this thread for the whole session).
    public bool UsesGpu => _gl != null || _vk != null;
    /// Whether the core draws with Vulkan (else OpenGL, when UsesGpu).
    public bool UsesVulkan => _vk != null;
    /// The GPU read-back's parts (start, wait, copy out), in Stopwatch ticks, for the speed log.
    public (long Begin, long Wait, long Copy) GpuReadTicks => _gl != null ? (_gl.BeginTicks, _gl.WaitTicks, _gl.CopyTicks)
        : _vk != null ? (_vk.BeginTicks, _vk.WaitTicks, _vk.CopyTicks) : default;

    // MARK: Vulkan (opt-in per game)

    /// The game's renderer choice that isn't a core's own option: "opengl" (the default) or "vulkan". Game settings keep
    /// it among the game's core options; the cores that draw with either ask the host which one it wants
    /// (GET_PREFERRED_HW_RENDER), and the ones with a renderer option of their own get it set to match (RendererOptions).
    public const string RendererKey = "kestrel_renderer";

    /// Cores whose own option picks the renderer outright, and its OpenGL and Vulkan values (PPSSPP, Azahar).
    private static readonly (string Key, string OpenGl, string Vulkan)[] RendererOptions =
    {
        ("ppsspp_backend", "opengl", "vulkan"),
        ("citra_graphics_api", "OpenGL", "Vulkan"),
    };

    private string? ChosenValue(string key) =>
        GameOptions.TryGetValue(key, out var own) ? own : !OnlyGameOptions && OptionOverrides.TryGetValue(key, out var chosen) ? chosen : null;

    /// Joining an online game: only the host's options (GameOptions) count, every other option at the core's default,
    /// not this PC's own choices, so both players run the core exactly alike.
    public bool OnlyGameOptions { get; set; }

    /// Every option the core declared with the value it runs with: what a netplay host sends its players.
    public Dictionary<string, string> EffectiveOptions()
    {
        var found = new Dictionary<string, string>();
        lock (_options)
            foreach (var option in _options)
                if (_variables.TryGetValue(option.Key, out var value) && Read(value) is string text) found[option.Key] = text;
        return found;
    }

    /// The game asked for Vulkan: Kestrel Lab's renderer choice, or a core's own renderer option set to Vulkan.
    private bool WantsVulkan => ChosenValue(RendererKey) == "vulkan" || RendererOptions.Any(r => ChosenValue(r.Key) == r.Vulkan);

    /// Vulkan is wanted and this PC has it. Only looked into when wanted, so other games never load the Vulkan loader.
    private bool VulkanReady => WantsVulkan && VulkanHost.Unavailable == null;

    /// A renderer option's value for this game: Vulkan's when the game chose Vulkan and the PC has it, OpenGL's when the
    /// game chose Vulkan and the PC hasn't (the core would otherwise fail to draw).
    private string RendererValue(CoreOption option, string value)
    {
        foreach (var (key, openGl, vulkan) in RendererOptions)
        {
            if (option.Key != key || !WantsVulkan) continue;
            bool Offered(string v) => option.Values.Any(o => o.Value == v);
            if (VulkanHost.Unavailable is string why)
            {
                if (Offered(openGl)) { Models.Log.Write($"vulkan: {why}; {key} stays {openGl}"); return openGl; }
            }
            else if (ChosenValue(RendererKey) == "vulkan" && Offered(vulkan)) return vulkan;
        }
        return value;
    }

    private bool SetVulkanRender(byte* callback)
    {
        if (!WantsVulkan)
        {
            Models.Log.Write($"vulkan: {Name} asked for Vulkan, but this game uses OpenGL");
            return false;
        }
        if (VulkanHost.Unavailable is string why)
        {
            Models.Log.Write($"vulkan: {why}; OpenGL instead");
            return false;
        }
        _gl?.Dispose();
        _gl = null;
        _vk?.Dispose();
        _vk = new VulkanHost { RequestedApiVersion = *(uint*)(callback + 36) };
        _contextReset = *(delegate* unmanaged<void>*)(callback + 8);
        _contextDestroy = *(delegate* unmanaged<void>*)(callback + 48);
        Models.Log.Write($"vulkan: chosen for {Name}");
        return true;
    }

    private bool SetHardwareRender(byte* callback)
    {
        var type = *(uint*)callback;
        if (type == HwContextVulkan) return SetVulkanRender(callback);
        if (type is not (HwContextOpenGl or HwContextOpenGlCore)) return false;
        if (_vk != null) { _vk.Dispose(); _vk = null; }
        var major = *(uint*)(callback + 36);
        var minor = *(uint*)(callback + 40);
        try
        {
            _gl?.Dispose();
            _gl = GlContext.Create((int)major, (int)minor, type == HwContextOpenGlCore, debug: callback[56] != 0,
                depth: callback[32] != 0, stencil: callback[33] != 0, bottomLeft: callback[34] != 0);
        }
        catch (Exception error)
        {
            Models.Log.Write("opengl: " + error.Message);
            HardwareError = error.Message;
            return false;
        }
        _contextReset = *(delegate* unmanaged<void>*)(callback + 8);
        _contextDestroy = *(delegate* unmanaged<void>*)(callback + 48);
        *(IntPtr*)(callback + 16) = (IntPtr)(delegate* unmanaged[Cdecl]<nuint>)&CurrentFramebuffer;
        *(IntPtr*)(callback + 24) = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, IntPtr>)&GetProcAddress;
        Models.Log.Write($"opengl: {(type == HwContextOpenGlCore ? "core" : "compatibility")} {major}.{minor} for {Name}, {(callback[34] != 0 ? "bottom-left" : "top-left")} origin");
        return true;
    }

    /// Core options that replace the core's defaults: Kestrel Lab's per-core choices (CoreOptions), and for tests the
    /// KESTREL_CORE_OPTIONS environment variable ("key=value;key=value").
    public static readonly Dictionary<string, string> OptionOverrides = LoadOverrides();
    /// This game's own options (GamePreferences), over the defaults. Set before Start.
    public Dictionary<string, string> GameOptions = new();
    private volatile bool _optionsChanged;

    /// Changes an option while the game runs; the core picks it up at its next GET_VARIABLE_UPDATE. On the core's thread.
    public void ChangeOption(string key, string value)
    {
        if (!_variables.ContainsKey(key)) return; // not this core's
        GameOptions[key] = value;
        SetVariable(key, value);
        _optionsChanged = true;
    }

    private static Dictionary<string, string> LoadOverrides()
    {
        var options = new Dictionary<string, string>(CoreOptions.Defaults);
        foreach (var pair in (System.Environment.GetEnvironmentVariable("KESTREL_CORE_OPTIONS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (pair.IndexOf('=') is var at and > 0) options[pair[..at].Trim()] = pair[(at + 1)..].Trim();
        return options;
    }

    /// Why the GPU couldn't be set up, for the player's error message.
    public string? HardwareError { get; private set; }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nuint CurrentFramebuffer() => _current?._gl?.Framebuffer0 ?? 0;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr GetProcAddress(byte* name)
    {
        var text = Marshal.PtrToStringUTF8((IntPtr)name);
        return text == null ? IntPtr.Zero : GlContext.ProcAddress(text);
    }

    private string? _lastGeometry;
    private int _geometryLogs;

    /// GameCube and Wii only: each change of the geometry Dolphin reports, to the log (at most 200 a game).
    private void LogGeometry(string call, GameGeometry g)
    {
        if (Name != "dolphin-emu" || _geometryLogs >= 200) return;
        var text = $"{g.BaseWidth}x{g.BaseHeight} (max {g.MaxWidth}x{g.MaxHeight}), aspect {g.AspectRatio:0.####}";
        if (text == _lastGeometry) return;
        _lastGeometry = text;
        _geometryLogs++;
        Models.Log.Write($"geometry: {call} {text}");
    }

    private void UpdateAspect(GameGeometry geometry)
    {
        AspectRatio = geometry.AspectRatio > 0 ? geometry.AspectRatio
            : geometry.BaseHeight > 0 ? (float)geometry.BaseWidth / geometry.BaseHeight : 4f / 3f;
    }

    /// Run-ahead's hidden frames (EmulatorSession.RunFrame): their picture or sound is dropped.
    public bool SkipVideo, SkipAudio;

    public void Run()
    {
        _current = this;
        CollectGpuFrame();
        if (UsesComputerInput) Computer.Poll(_keyboardEvent);
        else if (UsesKeypad) Computer.Poll(null);
        if (UsesLightgun) LightGun.Poll();
        _vk?.BeginFrame();
        _run();
        _vk?.EndFrame();
    }

    /// The keyboard and mouse of a home computer, for the systems that have them (set before the game starts).
    public static readonly ComputerInput Computer = new();
    public bool UsesComputerInput { get; set; }
    /// The console's controller has a keypad (Keypads): its keys are polled as keyboard keys. A core's own keyboard
    /// callback isn't called, as it would press them a second time.
    public bool UsesKeypad { get; set; }
    /// An arcade light-gun game (LightGuns): player 1's gun is the mouse (LightGun). Set before the game starts.
    public bool UsesLightgun { get; set; }
    /// The core's retro_keyboard_event_t, if it registered one.
    private delegate* unmanaged[Cdecl]<byte, uint, uint, ushort, void> _keyboardEvent;

    public void Reset() => _reset();

    public int TakeAudio(Span<short> destination)
    {
        var count = Math.Min(_audioCount, destination.Length);
        _audio.AsSpan(0, count).CopyTo(destination);
        _audioCount = 0;
        return count;
    }

    public int PendingAudio => _audioCount;

    public byte[]? Serialize()
    {
        var size = (int)_serializeSize();
        if (size <= 0) return null;
        var state = new byte[size];
        fixed (byte* data = state)
            return _serialize(data, (nuint)size) != 0 ? state : null;
    }

    /// Saves into a buffer `rent` gives for the state's size (rewind for large states reuses its buffers).
    public byte[]? Serialize(Func<int, byte[]> rent)
    {
        var size = (int)_serializeSize();
        if (size <= 0) return null;
        var state = rent(size);
        fixed (byte* data = state)
            return _serialize(data, (nuint)size) != 0 ? state : null;
    }

    public bool Unserialize(byte[] state)
    {
        fixed (byte* data = state)
            return _unserialize(data, (nuint)state.Length) != 0;
    }

    /// The cartridge's battery-backed memory, if it has any.
    public Span<byte> SaveRam
    {
        get
        {
            var data = _getMemoryData(MemorySaveRam);
            var size = (int)_getMemorySize(MemorySaveRam);
            return data == null || size <= 0 ? Span<byte>.Empty : new Span<byte>(data, size);
        }
    }

    public void Dispose()
    {
        // RetroArch's order: the game is unloaded while its GL context still works (Dolphin's unload stops its CPU
        // and video threads, which need it), then the context goes.
        // Azahar needs the other order: its context_destroy releases the renderer of a game it still thinks is loaded
        // (unload_game leaves its game_loaded flag set), so after the unload it freed a renderer that was already gone
        // and the app crashed on every 3DS exit. Its context goes first, while the game still runs.
        var contextFirst = _contextDestroy != null && Name == "Azahar" && (_gl != null || (_vk != null && _vkContextReset));
        if (contextFirst) { try { _contextDestroy!(); } catch { } }
        if (_loaded) _unloadGame();
        if (_gl != null && _contextDestroy != null && !contextFirst) { try { _contextDestroy(); } catch { } }
        // Vulkan: the core's context_destroy before the device goes (only once its context_reset ran).
        if (_vk != null && _vkContextReset && _contextDestroy != null && !contextFirst) { try { _contextDestroy(); } catch { } }
        _vkContextReset = false;
        if (_initialized) _deinit();
        _loaded = _initialized = false;
        if (_current == this) _current = null;
        foreach (var pointer in _allocations) Marshal.FreeCoTaskMem(pointer);
        _allocations.Clear();
        foreach (var pointer in _variables.Values) Marshal.FreeCoTaskMem(pointer);
        _variables.Clear();
        try { Presenter?.Dispose(_gl); } catch { }
        _gl?.Dispose();
        _gl = null;
        _vk?.Dispose();
        _vk = null;
        if (_gameData != IntPtr.Zero) Marshal.FreeHGlobal(_gameData);
        _gameData = IntPtr.Zero;
        if (_library != IntPtr.Zero) NativeLibrary.Free(_library);
        _library = IntPtr.Zero;
    }

    // MARK: Callbacks

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Environment(uint command, void* data)
    {
        try
        {
            Trace?.Invoke($"env {command & ~EnvExperimental}{((command & EnvExperimental) != 0 ? " (experimental)" : "")}");
            var handled = _current?.HandleEnvironment(command & ~EnvExperimental, data) == true;
            Trace?.Invoke($"  -> {handled}");
            return handled ? (byte)1 : (byte)0;
        }
        catch (Exception error) { Models.Log.Write("environment: " + error.Message); return 0; }
    }

    /// RETRO_ENVIRONMENT_GET_USERNAME: the name the next core is given (melonDS DS derives the DS's Wi-Fi address from
    /// it, OnlinePlay), or null for none. Kept until the next one is set, as the core may keep the pointer.
    public static string? Username
    {
        get => _username;
        set
        {
            if (value == _username) return;
            var old = _usernamePointer;
            _username = value;
            _usernamePointer = value != null ? Marshal.StringToCoTaskMemUTF8(value) : IntPtr.Zero;
            if (old != IntPtr.Zero) Marshal.FreeCoTaskMem(old);
        }
    }
    private static string? _username;
    private static IntPtr _usernamePointer;
    private const uint EnvGetUsername = 38;

    private bool HandleEnvironment(uint command, void* data)
    {
        switch (command)
        {
            case EnvSetRotation:
                // Only Flycast (upright NAOMI and Atomiswave games) is turned here. The others turn their own picture
                // when the host says no: WonderSwan itself, MAME with mame_rotation_mode.
                if (_name != "flycast_libretro" || data == null) return false;
                Rotation = (int)(*(uint*)data & 3);
                return true;
            case EnvGetCanDupe:
                if (data != null) *(byte*)data = 1;
                return true;
            case EnvGetUsername:
                if (data == null || _usernamePointer == IntPtr.Zero) return false;
                *(IntPtr*)data = _usernamePointer;
                return true;
            case EnvSetKeyboardCallback:
                // struct retro_keyboard_callback { retro_keyboard_event_t callback; }
                _keyboardEvent = data == null ? null : *(delegate* unmanaged[Cdecl]<byte, uint, uint, ushort, void>*)data;
                return true;
            case EnvSetPixelFormat:
                var format = *(int*)data;
                if (format is < 0 or > 2) return false;
                _pixelFormat = format;
                return true;
            case EnvGetSystemDirectory:
                *(IntPtr*)data = _systemDirectory;
                return true;
            case EnvGetSaveDirectory:
                *(IntPtr*)data = _saveDirectory;
                return true;
            case EnvSetVariables:
            {
                var found = new List<CoreOption>();
                for (var variable = (Variable*)data; variable->Key != IntPtr.Zero; variable++)
                {
                    var key = Read(variable->Key)!;
                    var description = Read(variable->Value) ?? "";
                    // "Description; first|second|third": the first choice is the default.
                    var at = description.IndexOf("; ", StringComparison.Ordinal);
                    var choices = at >= 0 ? description[(at + 2)..] : description;
                    var offered = choices.Split('|');
                    found.Add(new CoreOption(key, at >= 0 ? description[..at] : key, "", "", offered.Select(v => (v, v)).ToArray(), offered[0]));
                }
                DeclareOptions(found, new Dictionary<string, string>());
                return true;
            }
            // The newer option lists (v1 and v2, and their translated forms, whose English table comes first): titles,
            // descriptions, categories and labelled values, which Game settings › Core options shows.
            case EnvGetCoreOptionsVersion:
                if (data != null) *(uint*)data = 2;
                return true;
            case EnvSetCoreOptions:
                DeclareOptions(ReadDefinitions((nint*)data, v2: false), new Dictionary<string, string>());
                return true;
            case EnvSetCoreOptionsIntl:
                DeclareOptions(ReadDefinitions(*(nint**)data, v2: false), new Dictionary<string, string>());
                return true;
            case EnvSetCoreOptionsV2:
                DeclareV2((nint*)data);
                return true;
            case EnvSetCoreOptionsV2Intl:
                DeclareV2(*(nint**)data);
                return true;
            case EnvSetCoreOptionsDisplay:
                // struct retro_core_option_display { const char *key; bool visible; }
                if (data != null && Read(*(nint*)data) is string shown)
                {
                    var visible = *((byte*)data + sizeof(nint)) != 0;
                    lock (_options) { var i = _options.FindIndex(o => o.Key == shown); if (i >= 0) _options[i] = _options[i] with { Visible = visible }; }
                }
                return true;
            case EnvGetVariable:
                var wanted = (Variable*)data;
                var name = Read(wanted->Key);
                if (name != null && _variables.TryGetValue(name, out var value))
                {
                    wanted->Value = value;
                    return true;
                }
                // Kestrel Lab's own options that a core reads without listing them (kestrel_seed, from the shared
                // online patches): only when the game's options or a test sets them.
                if (name != null && name.StartsWith("kestrel_", StringComparison.Ordinal) && ChosenValue(name) is { } own)
                {
                    SetVariable(name, own);
                    wanted->Value = _variables[name];
                    return true;
                }
                wanted->Value = IntPtr.Zero;
                return false;
            case EnvGetVariableUpdate:
                *(byte*)data = _optionsChanged ? (byte)1 : (byte)0;
                _optionsChanged = false;
                return true;
            case EnvGetLogInterface:
                *(IntPtr*)data = LogThunk.Entry;
                return true;
            case EnvSetGeometry:
                LogGeometry("SET_GEOMETRY", *(GameGeometry*)data);
                UpdateAspect(*(GameGeometry*)data);
                return true;
            case EnvSetSystemAvInfo:
                LogGeometry("SET_SYSTEM_AV_INFO", ((SystemAvInfo*)data)->Geometry);
                AvInfo = *(SystemAvInfo*)data;
                UpdateAspect(AvInfo.Geometry);
                _gl?.EnsureFramebuffer((int)AvInfo.Geometry.MaxWidth, (int)AvInfo.Geometry.MaxHeight);
                return true;
            case EnvSetHwRender:
                return SetHardwareRender((byte*)data);
            case EnvGetPreferredHwRender:
                // OpenGL unless this game chose Vulkan and the PC has it.
                *(uint*)data = VulkanReady ? HwContextVulkan : HwContextOpenGl;
                return true;
            case EnvSetHwRenderContextNegotiationInterface:
                _vkNegotiation = (IntPtr)data;
                return _vk != null;
            case EnvGetHwRenderContextNegotiationInterfaceSupport:
                // struct retro_hw_render_context_negotiation_interface { type; version; }: Vulkan's up to version 2.
                if (data == null || *(uint*)data != 0) return false;
                *((uint*)data + 1) = 2;
                return true;
            case EnvGetHwRenderInterface:
                if (data == null || _vk?.Interface is not { } vulkan || vulkan == IntPtr.Zero) return false;
                *(IntPtr*)data = vulkan;
                return true;
            case EnvGetInputBitmasks:
                return true;
            case EnvGetAudioVideoEnable:
                if (data != null) *(int*)data = 3;
                return true;
            case EnvGetSensorInterface when WiiMotion.Offered:
                *(WiiMotion.SensorInterface*)data = WiiMotion.Interface;
                return true;
            case EnvGetRumbleInterface:
                *(IntPtr*)data = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, ushort, byte>)&SetRumbleState;
                return true;
            case EnvSetDiskControl:
            case EnvSetDiskControlExt:
                _disk = *(DiskControl*)data;
                return true;
            case EnvGetDiskControlVersion:
                if (data != null) *(uint*)data = 1;
                return true;
            case EnvGetFastForwarding:
                if (data != null) *(byte*)data = FastForwarding ? (byte)1 : (byte)0;
                return true;
            case EnvGetLanguage:
                if (data != null) *(uint*)data = 0; // English
                return true;
            case EnvSetMemoryMaps:
                // Where the game's memory is, for RetroAchievements: kept only while someone is signed in.
                if (data != null && Achievements.WantsMemoryMap) Achievements.SetMemoryMap(data);
                return true;
            case EnvSetInputDescriptors:
            case EnvSetControllerInfo:
            case EnvSetSubsystemInfo:
            case EnvSetSerializationQuirks:
            case EnvSetPerformanceLevel:
            case EnvSetSupportNoGame:
            case EnvSetContentInfoOverride:
                return true;
            case EnvSetMessage:
                // struct retro_message { const char *msg; unsigned frames; }: kept and logged.
                if (data != null && *(nint*)data != 0)
                {
                    LastMessage = Marshal.PtrToStringUTF8(*(nint*)data);
                    Models.Log.Write("core message: " + LastMessage);
                }
                return true;
            case EnvShutdown:
                return true;
            case EnvGetMessageInterfaceVersion:
            case EnvGetGameInfoExt:
            default:
                return false;
        }
    }

    /// Core option overrides, by key, before the core reads them.
    // MARK: Core options

    /// One option a core offers: its key, title and description, the category it's in (v2), its values with their
    /// labels, and its default.
    public sealed record CoreOption(string Key, string Title, string Info, string Category, (string Value, string Label)[] Values, string Default)
    {
        public bool Visible { get; init; } = true;
    }

    private readonly List<CoreOption> _options = new();
    private Dictionary<string, string> _categories = new();

    /// The core's options (a copy) and its categories' titles, for Game settings.
    public (List<CoreOption> Options, Dictionary<string, string> Categories) OptionList()
    {
        lock (_options) return (_options.ToList(), new Dictionary<string, string>(_categories));
    }

    /// An option's value now.
    public string? OptionValue(string key) => _variables.TryGetValue(key, out var value) ? Read(value) : null;

    private void DeclareV2(nint* table)
    {
        if (table == null) return;
        // struct retro_core_options_v2 { categories*; definitions* }; a category is { key, desc, info }.
        var categories = new Dictionary<string, string>();
        for (var category = (nint*)table[0]; category != null && category[0] != 0; category += 3)
            if (Read(category[0]) is string key) categories[key] = Read(category[1]) ?? key;
        DeclareOptions(ReadDefinitions((nint*)table[1], v2: true), categories);
    }

    /// Reads retro_core_option_definition (key, desc, info, 128 value/label pairs, default) or its v2 form (key, desc,
    /// desc_categorized, info, info_categorized, category_key, the pairs, default).
    private static List<CoreOption> ReadDefinitions(nint* entry, bool v2)
    {
        var found = new List<CoreOption>();
        if (entry == null) return found;
        var head = v2 ? 6 : 3;
        var stride = head + 128 * 2 + 1;
        for (; entry[0] != 0; entry += stride)
        {
            var key = Read(entry[0])!;
            var values = new List<(string, string)>();
            for (var i = 0; i < 128 && entry[head + i * 2] != 0; i++)
            {
                var value = Read(entry[head + i * 2])!;
                values.Add((value, Read(entry[head + i * 2 + 1]) is { Length: > 0 } label ? label : value));
            }
            if (values.Count == 0) continue;
            var fallback = Read(entry[head + 256]) is string d && values.Any(v => v.Item1 == d) ? d : values[0].Item1;
            // v2: the title inside its category (desc_categorized) reads better there; the plain one otherwise.
            var title = v2 && Read(entry[5]) is { Length: > 0 } && Read(entry[2]) is { Length: > 0 } categorized ? categorized : Read(entry[1]) ?? key;
            var info = (v2 ? Read(entry[3]) : Read(entry[2])) ?? "";
            found.Add(new CoreOption(key, title, info, v2 ? Read(entry[5]) ?? "" : "", values.ToArray(), fallback));
        }
        return found;
    }

    /// Takes a core's option list and gives each option its value: this game's own (GameOptions), else Kestrel Lab's
    /// (OptionOverrides), else the core's default; a value is used only when the core offers it.
    private void DeclareOptions(List<CoreOption> options, Dictionary<string, string> categories)
    {
        lock (_options)
        {
            _options.Clear();
            _options.AddRange(options);
            _categories = categories;
        }
        foreach (var option in options)
        {
            bool Offered(string v) => option.Values.Any(o => o.Value == v);
            var value = GameOptions.TryGetValue(option.Key, out var own) && Offered(own) ? own
                : !OnlyGameOptions && OptionOverrides.TryGetValue(option.Key, out var chosen) && Offered(chosen) ? chosen : option.Default;
            SetVariable(option.Key, RendererValue(option, value));
        }
    }

    public void SetVariable(string key, string value)
    {
        if (_variables.TryGetValue(key, out var old))
        {
            if (Read(old) == value) return;
            Marshal.FreeCoTaskMem(old);
        }
        _variables[key] = Marshal.StringToCoTaskMemUTF8(value);
    }

    /// The core's printf-style log, reached through LogThunk: `slots[0]` is the format, then its arguments as 64-bit slots
    /// (more are read than the core passed; the format says how many are real).
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static void CoreLog(int level, nint* slots)
    {
        try
        {
            var format = (byte*)slots[0];
            if (format == null) return;
            var text = Printf.Format(Marshal.PtrToStringUTF8((IntPtr)format) ?? "", new ReadOnlySpan<nint>(slots + 1, 8)).TrimEnd();
            Trace?.Invoke("log: " + text);
            if (level >= 2) Models.Log.Write("core: " + text); // warnings and errors
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void VideoRefresh(void* data, uint width, uint height, nuint pitch)
    {
        var core = _current;
        if (core == null || data == null || width == 0 || height == 0) return; // null data: the same picture again
        if (core.SkipVideo) return;
        if (data == HwFrameBufferValid)
        {
            core.ReadGpuFrame((int)width, (int)height);
            return;
        }
        core.CopyFrame((byte*)data, (int)width, (int)height, (int)pitch);
    }

    /// Time spent copying GPU frames back for display (Stopwatch ticks), for the speed log.
    public long PictureCopyTicks;

    /// Quarter turns counter-clockwise the core asks for (SET_ROTATION). A turned picture is read back and turned here
    /// instead of going straight to the window; the aspect ratio the core reports is already the turned one.
    public int Rotation { get; private set; }

    /// Frame, turned by Rotation. Under FrameLock, after a frame was read into it.
    private void TurnFrame()
    {
        if (Rotation == 0) return;
        int width = FrameWidth, height = FrameHeight;
        var source = Frame;
        var turned = new uint[width * height];
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var to = Rotation switch
                {
                    1 => (width - 1 - x) * height + y,
                    2 => (height - 1 - y) * width + width - 1 - x,
                    _ => x * height + height - 1 - y,
                };
                turned[to] = source[row + x];
            }
        }
        Frame = turned;
        if (Rotation != 2) (FrameWidth, FrameHeight) = (height, width);
    }

    private void ReadGpuFrame(int width, int height)
    {
        if (_vk != null) { ReadVulkanFrame(width, height); return; }
        if (_gl == null) return;
        if (Rotation == 0 && Presenter is { Active: true } presenter)
        {
            var presented = System.Diagnostics.Stopwatch.GetTimestamp();
            var shown = presenter.Present(_gl, width, height);
            PictureCopyTicks += System.Diagnostics.Stopwatch.GetTimestamp() - presented;
            if (shown)
            {
                _gpuWidth = width;
                _gpuHeight = height;
                return;
            }
        }
        if (_gl.CanReadAsync)
        {
            // Started now, collected at the start of the next frame (CollectGpuFrame), when the card has finished it.
            CollectGpuFrame(); // a core that shows two pictures in one frame
            var begun = System.Diagnostics.Stopwatch.GetTimestamp();
            _gl.BeginRead(width, height);
            PictureCopyTicks += System.Diagnostics.Stopwatch.GetTimestamp() - begun;
            return;
        }
        lock (FrameLock)
        {
            if (Frame.Length != width * height) Frame = new uint[width * height];
            FrameWidth = width;
            FrameHeight = height;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            _gl.ReadFrame(Frame, width, height);
            TurnFrame();
            PictureCopyTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
            FrameSerial++;
        }
    }

    /// A Vulkan core's frame: into the window's shared texture, else read back (collected at the next frame's start).
    private void ReadVulkanFrame(int width, int height)
    {
        var vk = _vk!;
        if (Presenter is { Active: true } presenter)
        {
            var presented = System.Diagnostics.Stopwatch.GetTimestamp();
            var shown = presenter.Present(vk, width, height);
            PictureCopyTicks += System.Diagnostics.Stopwatch.GetTimestamp() - presented;
            if (shown)
            {
                _gpuWidth = width;
                _gpuHeight = height;
                return;
            }
        }
        CollectGpuFrame(); // a core that shows two pictures in one frame
        var begun = System.Diagnostics.Stopwatch.GetTimestamp();
        vk.BeginRead(width, height);
        PictureCopyTicks += System.Diagnostics.Stopwatch.GetTimestamp() - begun;
    }

    /// Shows GPU frames straight in the window (set by the player before frames arrive); null: frames are read back.
    public volatile GpuPresenter? Presenter;
    private int _gpuWidth, _gpuHeight;

    /// While the presenter shows frames, Frame isn't kept up to date: this reads the last frame back once (for a save
    /// state's picture or a screenshot). On the core's thread, between frames.
    public void CaptureGpuFrame()
    {
        if ((_gl == null && _vk == null) || Presenter is not { Active: true } || _gpuWidth == 0) return;
        lock (FrameLock)
        {
            if (Frame.Length != _gpuWidth * _gpuHeight) Frame = new uint[_gpuWidth * _gpuHeight];
            FrameWidth = _gpuWidth;
            FrameHeight = _gpuHeight;
            if (_vk != null) _vk.ReadNow(Frame, _gpuWidth, _gpuHeight);
            else _gl!.ReadFrame(Frame, _gpuWidth, _gpuHeight);
            FrameSerial++;
        }
    }

    /// Puts the GPU frame ReadGpuFrame started into Frame.
    private void CollectGpuFrame()
    {
        if (_vk != null) { CollectVulkanFrame(); return; }
        if (_gl == null || !_gl.HasPendingFrame) return;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (FrameLock)
        {
            int width = _gl.PendingWidth, height = _gl.PendingHeight;
            var target = Frame.Length == width * height ? Frame : new uint[width * height];
            if (_gl.FinishRead(target))
            {
                Frame = target;
                FrameWidth = width;
                FrameHeight = height;
                TurnFrame();
                FrameSerial++;
            }
        }
        PictureCopyTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
    }

    private void CollectVulkanFrame()
    {
        if (_vk == null || !_vk.HasPendingFrame) return;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (FrameLock)
        {
            int width = _vk.PendingWidth, height = _vk.PendingHeight;
            var target = Frame.Length == width * height ? Frame : new uint[width * height];
            if (_vk.FinishRead(target))
            {
                Frame = target;
                FrameWidth = width;
                FrameHeight = height;
                FrameSerial++;
            }
        }
        PictureCopyTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
    }

    private void CopyFrame(byte* source, int width, int height, int pitch)
    {
        lock (FrameLock)
        {
            if (Frame.Length != width * height) Frame = new uint[width * height];
            FrameWidth = width;
            FrameHeight = height;
            fixed (uint* frame = Frame)
            {
                for (var y = 0; y < height; y++)
                {
                    var target = frame + y * width;
                    var row = source + y * pitch;
                    switch (_pixelFormat)
                    {
                        case PixelFormatXrgb8888:
                            var xrgb = (uint*)row;
                            for (var x = 0; x < width; x++) target[x] = xrgb[x] | 0xFF000000u;
                            break;
                        case PixelFormatRgb565:
                            var rgb565 = (ushort*)row;
                            for (var x = 0; x < width; x++)
                            {
                                uint p = rgb565[x];
                                uint r = (p >> 11) & 0x1F, g = (p >> 5) & 0x3F, b = p & 0x1F;
                                target[x] = 0xFF000000u | ((r << 3 | r >> 2) << 16) | ((g << 2 | g >> 4) << 8) | (b << 3 | b >> 2);
                            }
                            break;
                        default:
                            var rgb555 = (ushort*)row;
                            for (var x = 0; x < width; x++)
                            {
                                uint p = rgb555[x];
                                uint r = (p >> 10) & 0x1F, g = (p >> 5) & 0x1F, b = p & 0x1F;
                                target[x] = 0xFF000000u | ((r << 3 | r >> 2) << 16) | ((g << 3 | g >> 2) << 8) | (b << 3 | b >> 2);
                            }
                            break;
                    }
                }
            }
            FrameSerial++;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void AudioSample(short left, short right)
    {
        var core = _current;
        if (core == null || core.SkipAudio) return;
        core.EnsureAudio(2);
        core._audio[core._audioCount++] = left;
        core._audio[core._audioCount++] = right;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nuint AudioSampleBatch(short* data, nuint frames)
    {
        var core = _current;
        if (core == null || data == null || core.SkipAudio) return frames;
        var count = (int)frames * 2;
        core.EnsureAudio(count);
        new ReadOnlySpan<short>(data, count).CopyTo(core._audio.AsSpan(core._audioCount));
        core._audioCount += count;
        return frames;
    }

    private void EnsureAudio(int more)
    {
        if (_audioCount + more <= _audio.Length) return;
        Array.Resize(ref _audio, Math.Max(_audio.Length * 2, _audioCount + more));
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void InputPoll() { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static short InputState(uint port, uint device, uint index, uint id)
    {
        var core = _current;
        if (core == null || port >= 4) return 0;
        switch (device & 0xFF)
        {
            case DeviceJoypad:
                var buttons = core.Buttons((int)port);
                if (id == JoypadMask) return (short)(buttons & 0xFFFF);
                return id < 32 && (buttons & (1 << (int)id)) != 0 ? (short)1 : (short)0;
            case DeviceAnalog:
                if (index == 2) return id < 16 ? core.AnalogButton((int)port, (int)id) : (short)0;
                return index < 2 && id < 2 ? core.Axis((int)port, (int)index, (int)id) : (short)0;
            case DeviceKeyboard when core.UsesComputerInput || core.UsesKeypad && port == 0:
                return Computer.Key(id);
            case DeviceMouse when core.UsesComputerInput && port == 0:
                return Computer.Mouse(id);
            case DeviceLightgun when core.UsesLightgun && port == 0:
                // Flycast reads Start and the coin from the gun as well (its START and SELECT): the pad's Start and Select.
                if (id is 6 or 7 && core._name == "flycast_libretro")
                    return (core.Buttons(0) & (1 << (id == 6 ? 3 : 2))) != 0 ? (short)1 : (short)0;
                return LightGun.Value(id);
            case DevicePointer when (port == 0 || WiiMotion.Offered) && index == 0:
                // Wii motion aims the chosen player's Remote, and each phone its own player's, while the mouse rests;
                // the mouse is Player 1's.
                if (id < 2 && System.Environment.TickCount64 > MouseAimUntil && WiiMotion.TryAim(port, out var aimX, out var aimY))
                    return id == 0 ? aimX : aimY;
                if (port != 0) return 0;
                return id switch
                {
                    0 => PointerX,
                    1 => PointerY,
                    2 => PointerDown ? (short)1 : (short)0,
                    3 => PointerDown ? (short)1 : (short)0, // touch count
                    _ => 0,
                };
            default:
                return 0;
        }
    }

    private const uint DevicePointer = 6;

    /// The mouse over the picture, as libretro's pointer (a finger on iPhone): -0x7FFF..0x7FFF across the picture,
    /// -0x8000 off it. Set by the player window.
    public static volatile short PointerX = -0x8000, PointerY = -0x8000;
    public static volatile bool PointerDown;
    /// Until when (Environment.TickCount64) the mouse has the pointer after it last moved, over Wii motion aiming.
    public static long MouseAimUntil;

    /// Plugs a device into a port again (Dolphin asks again whether it has motion sensors). The core's thread only.
    public void SetPortDevice(uint port, uint device) => _setControllerPortDevice(port, device);

    public static string Describe(string dllPath)
    {
        var builder = new StringBuilder();
        var core = new LibretroCore { _library = NativeLibrary.Load(dllPath) };
        try
        {
            core.Bind();
            SystemInfo info;
            core._getSystemInfo(&info);
            builder.Append(Read(info.LibraryName)).Append(' ').Append(Read(info.LibraryVersion)).Append(" (").Append(Read(info.ValidExtensions)).Append(')');
        }
        finally { core.Dispose(); }
        return builder.ToString();
    }
}
