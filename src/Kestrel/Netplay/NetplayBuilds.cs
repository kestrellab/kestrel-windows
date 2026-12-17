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
    };

    /// Shared cores whose patch set isn't k1. MAME's k2 is mame-0001 and 0002 plus the netplay clock: in a room
    /// (KESTREL_NETPLAY_RTC set) the machine's clock starts from the room's, in universal time, and the front end adds
    /// -nodrc, so the room's MAME turns its recompiler off (the emulators chat's patch). The same on Android (ps2
    /// a36070d) and the iPhone. MAME stays out of Recompilers, so its build reads mame_libretro@cbcc8281+k2:interp.
    private static readonly Dictionary<string, string> PatchSets = new(StringComparer.OrdinalIgnoreCase) { ["mame_libretro"] = "k2" };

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
    };

    /// The options that make `core` play as its shared build, or null when it has no other mode.
    public static IReadOnlyDictionary<string, string>? SharedMode(string core) => SharedModes.TryGetValue(core, out var mode) ? mode : null;

    /// The shared build of a core with another mode (SharedModes), or null.
    public static string? ForShared(string core) => SharedModes.ContainsKey(core) ? Build(core, true) : null;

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
            var build = $"{core.ToLowerInvariant()}@{revision[..8].ToLowerInvariant()}+{(PatchSets.TryGetValue(core, out var set) && SharedCores.Contains(core) ? set : shared || SharedCores.Contains(core) ? "k1" : "w1")}:{(!shared && Recompilers.Contains(core) ? "jit-x64" : "interp")}";
            return Valid(build) ? build : null;
        }
        catch (Exception) { return null; }
    }

    /// Only letters, digits and _ - @ + :, with a core name before the @ (a build comes from the other device).
    public static bool Valid(string? build) => build is { Length: > 2 and <= 128 } && build.IndexOf('@') > 0
        && build.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '@' or '+' or ':');

    public static string CoreOf(string build) => build[..build.IndexOf('@')];
}
