namespace Kestrel.Netplay;

/// The build text that says exactly which emulator a device plays a game on, so devices of every kind can tell whether
/// they run a console alike (the Android app's docs/online-cores.md, section 1):
/// `<core>@<first 8 of the revision>+<patch set>:<cpu>`, for example `stella_libretro@f8fa2f1f+k1:interp`.
/// This file stands alone (the Android app's tests compile Netplay/*.cs as the other player); what needs the rest of
/// the app (the library, the cores' folder) is in Emulation/NetplayBuilds.App.cs.
public static partial class NetplayBuilds
{
    /// Where the cores and their SOURCE.txt are: the app sets AppPaths.Cores (UseAppFolders, NetplayBuilds.App.cs).
    public static Func<string> CoresFolder { get; set; } = () => Path.Combine(AppContext.BaseDirectory, "cores");

    /// Cores whose patches that change emulation are the same in all three apps: patch set k1 (section 6), the consoles
    /// already played between devices and the four new ones. Every other core gets this app's own set, so it matches
    /// only another PC with the same core.
    private static readonly HashSet<string> SharedCores = new(StringComparer.OrdinalIgnoreCase)
    {
        "mesen_libretro", "mesens_libretro", "clownmdemu_libretro", "mgba_libretro", "gearsystem_libretro", "mednafen_pce_fast_libretro",
        "mednafen_ngp_libretro", "mednafen_wswan_libretro", "handy_libretro", "mednafen_vb_libretro", "prosystem_libretro",
        "stella_libretro", "gearcoleco_libretro", "freeintv_libretro", "a5200_libretro", "geolith_libretro",
        // MSX: blueMSX 75de53a3 with bluemsx-0001 to 0004 (a state that repeats and holds no paths), in all three apps.
        "bluemsx_libretro",
        // Arcade: MAME cbcc8281 (0.289), played between devices with patch set k2 (PatchSets).
        "mame_libretro",
        // Saturn: Beetle Saturn 673f3e5b as it is, patch set k2 in all three apps (PatchSets). Both PCs get the same build.
        "mednafen_saturn_libretro",
    };

    /// Shared cores whose patch set isn't k1. MAME's k3 is k2 plus mame-timer-index (disabled timers' saved index is a real
    /// number, not leftover memory, so two devices' states hash the same). MAME's k2 is mame-0001 and 0002 plus the netplay clock: in a room
    /// (KESTREL_NETPLAY_RTC set) the machine's clock starts from the room's, in universal time, and the front end adds
    /// -nodrc, so the room's MAME turns its recompiler off (the emulators chat's patch). The same on Android (ps2
    /// a36070d) and the iPhone. MAME stays out of Recompilers, so its build reads mame_libretro@cbcc8281+k3:interp.
    /// Saturn's k2 is Beetle Saturn 673f3e5b with no change (mednafen_saturn_libretro@673f3e5b+k2:interp). Nintendo 64's
    /// shared build is k2 too (mupen64plus_next_libretro@15bada85+k2:interp, its SharedMode on SharedDlls' copy).
    private static readonly Dictionary<string, string> PatchSets = new(StringComparer.OrdinalIgnoreCase)
        { ["mame_libretro"] = "k3", ["mednafen_saturn_libretro"] = "k2", ["mupen64plus_next_libretro"] = "k2", ["dolphin_libretro"] = "k2" };

    /// Cores whose shared build runs from a second copy of the core: the same source and patches built for exactness.
    /// Nintendo 64: mupen64plus_next_online, without -ffast-math and with -ffp-contract=off, so its fractions are the
    /// phones' (Android docs/online-cores.md, "Fractions"). The game keeps the usual core's name and build label; only
    /// the DLL differs, and only in a room that plays the shared build.
    private static readonly Dictionary<string, string> SharedDlls = new(StringComparer.OrdinalIgnoreCase)
        { ["mupen64plus_next_libretro"] = "mupen64plus_next_online_libretro" };

    /// The DLL (without ".dll") a core's shared build runs from, when it isn't the core's own; null otherwise.
    public static string? SharedDll(string core) => SharedDlls.TryGetValue(core, out var dll) ? dll : null;

    public static bool Shared(string core) => SharedCores.Contains(core);

    /// Cores that run the console's processor with a recompiler here by default.
    private static readonly HashSet<string> Recompilers = new(StringComparer.OrdinalIgnoreCase)
        { "pcsx_rearmed_libretro", "mupen64plus_next_libretro", "dolphin_libretro" };

    /// Cores this PC plays faster than the phones by default (a recompiler), with the options that make it play exactly
    /// like them: the shared build (patch set k1, the interpreter). Used only for a room that needs it; the fast way stays
    /// the default everywhere else.
    private static readonly Dictionary<string, Dictionary<string, string>> SharedModes = new(StringComparer.OrdinalIgnoreCase)
    {
        // PlayStation: PCSX ReARMed's interpreter and its own BIOS, as Android and the iPhone play it (docs/online-cores.md).
        ["pcsx_rearmed_libretro"] = new() { ["pcsx_rearmed_drc"] = "disabled", ["pcsx_rearmed_bios"] = "HLE" },
        // Nintendo 64, as the phones play it: the cached interpreter, HLE sound, GLideN64 on the game's thread, and no
        // copies of the picture into the console's memory (on SharedDlls' copy of the core).
        ["mupen64plus_next_libretro"] = new()
        {
            ["mupen64plus-cpucore"] = "cached_interpreter", ["mupen64plus-rsp-plugin"] = "hle", ["mupen64plus-rdp-plugin"] = "gliden64",
            ["mupen64plus-ThreadedRenderer"] = "False", ["mupen64plus-EnableCopyColorToRDRAM"] = "Off",
            ["mupen64plus-EnableCopyDepthToRDRAM"] = "Off", ["mupen64plus-EnableCopyAuxToRDRAM"] = "False",
        },
        // GameCube, as the phones play it (dolphin_libretro@0863ee37+k2:interp; Android's OnlinePlay.roomOptions, exactly):
        // the cached interpreter on the CPU thread that dolphin-0012 keeps in step, DSP HLE, no reads of what is drawn.
        ["dolphin_libretro"] = new()
        {
            ["dolphin_cpu_core"] = "5", ["dolphin_main_cpu_thread"] = "enabled", ["dolphin_dsp_hle"] = "enabled", ["dolphin_dsp_jit"] = "disabled",
            ["dolphin_fast_disc_speed"] = "disabled", ["dolphin_vi_skip"] = "disabled", ["dolphin_cheats_enabled"] = "disabled",
            ["dolphin_gc_sp1"] = "255", ["dolphin_skip_gc_bios"] = "enabled", ["dolphin_emulation_speed"] = "1.0",
            ["dolphin_efb_access_enable"] = "disabled", ["dolphin_bbox_enabled"] = "disabled", ["dolphin_per_queries_enable"] = "disabled",
            ["dolphin_efb_to_texture"] = "enabled", ["dolphin_xfb_to_texture_enable"] = "enabled",
        },
    };

    /// Cores whose rooms always play the shared build, even between two PCs: GameCube's recompiler doesn't stay in step
    /// between two machines (tested PC to PC, the games parted within seconds), its shared build does. Playing alone keeps
    /// the fast one.
    private static readonly HashSet<string> ExactRooms = new(StringComparer.OrdinalIgnoreCase) { "dolphin_libretro" };

    /// The builds to offer a room, best first: for ExactRooms' cores the shared builds come first.
    public static List<string> RoomOrder(IReadOnlyList<string> builds) =>
        builds.OrderBy(build => ExactRooms.Contains(CoreOf(build)) && build != ForShared(CoreOf(build)) ? 1 : 0).ToList();

    /// Whether a room of this core takes the shared build over the host's own.
    public static bool Exact(string core) => ExactRooms.Contains(core) && ForShared(core) != null;

    /// The options that make `core` play as its shared build, or null when it has no other mode.
    public static IReadOnlyDictionary<string, string>? SharedMode(string core) => SharedModes.TryGetValue(core, out var mode) ? mode : null;

    /// The shared build of a core with another mode (SharedModes), or null.
    public static string? ForShared(string core) =>
        SharedModes.ContainsKey(core) && (SharedDll(core) is not { } dll || File.Exists(Path.Combine(CoresFolder(), dll + ".dll"))) ? Build(core, true) : null;

    /// The build a core runs as with these options: its shared build when they're its shared mode's.
    public static string? For(string core, IReadOnlyDictionary<string, string> options) =>
        SharedMode(core) is { } mode && mode.All(o => options.TryGetValue(o.Key, out var value) && string.Equals(value, o.Value, StringComparison.OrdinalIgnoreCase))
            ? ForShared(core) : For(core);

    /// The build of a core of this copy, from the revision in the SOURCE.txt beside it; null when that's unknown.
    public static string? For(string core) => Build(core, false);

    private static string? Build(string core, bool shared)
    {
        try
        {
            var source = Path.Combine(CoresFolder(), core + ".SOURCE.txt");
            if (!File.Exists(source)) return null;
            var url = File.ReadLines(source).FirstOrDefault(line => line.Contains("/tree/") || line.Contains("/commit/"))?.Trim();
            var revision = url?.Split('/').LastOrDefault() ?? "";
            if (revision.Length < 8 || !revision.Take(8).All(Uri.IsHexDigit)) return null;
            var build = $"{core.ToLowerInvariant()}@{revision[..8].ToLowerInvariant()}+{(PatchSets.TryGetValue(core, out var set) && (shared || SharedCores.Contains(core)) ? set : shared || SharedCores.Contains(core) ? "k1" : "w1")}:{(!shared && Recompilers.Contains(core) ? "jit-x64" : "interp")}";
            return Valid(build) ? build : null;
        }
        catch (Exception) { return null; }
    }

    /// Only letters, digits and _ - @ + :, with a core name before the @ (a build comes from the other device).
    public static bool Valid(string? build) => build is { Length: > 2 and <= 128 } && build.IndexOf('@') > 0
        && build.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '@' or '+' or ':');

    public static string CoreOf(string build) => build[..build.IndexOf('@')];
}
