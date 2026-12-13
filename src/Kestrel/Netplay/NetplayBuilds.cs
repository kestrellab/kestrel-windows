using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Netplay;

/// The build text that says exactly which emulator a device plays a game on, so devices of every kind can tell whether
/// they run a console alike (the Android app's docs/online-cores.md, section 1):
/// `<core>@<first 8 of the revision>+<patch set>:<cpu>`, for example `stella_libretro@f8fa2f1f+k1:interp`.
public static class NetplayBuilds
{
    /// Cores whose patches that change emulation are the same in all three apps: patch set k1 (section 6), the consoles
    /// already played between devices and the four new ones. Every other core gets this app's own set, so it matches
    /// only another PC with the same core.
    private static readonly HashSet<string> SharedCores = new(StringComparer.OrdinalIgnoreCase)
    {
        "mesen_libretro", "mesens_libretro", "clownmdemu_libretro", "mgba_libretro", "gearsystem_libretro", "mednafen_pce_fast_libretro",
        "mednafen_ngp_libretro", "mednafen_wswan_libretro", "handy_libretro", "mednafen_vb_libretro", "prosystem_libretro",
        "stella_libretro", "gearcoleco_libretro", "freeintv_libretro", "a5200_libretro", "geolith_libretro",
    };

    public static bool Shared(string core) => SharedCores.Contains(core);

    /// Consoles played between devices only with a host that names its build: an older app may run another revision.
    public static bool NeedsBuild(GameSystem system) =>
        system is GameSystem.atari2600 or GameSystem.colecoVision or GameSystem.intellivision or GameSystem.atari5200;
    /// Cores that run the console's processor with a recompiler here by default.
    private static readonly HashSet<string> Recompilers = new(StringComparer.OrdinalIgnoreCase)
        { "pcsx_rearmed_libretro", "mupen64plus_next_libretro", "dolphin_libretro" };

    /// The build of a core of this copy, from the revision in the SOURCE.txt beside it; null when that's unknown.
    public static string? For(string core)
    {
        try
        {
            var source = Path.Combine(AppPaths.Cores, core + ".SOURCE.txt");
            if (!File.Exists(source)) return null;
            var url = File.ReadLines(source).FirstOrDefault(line => line.Contains("/tree/") || line.Contains("/commit/"))?.Trim();
            var revision = url?.Split('/').LastOrDefault() ?? "";
            if (revision.Length < 8 || !revision.Take(8).All(Uri.IsHexDigit)) return null;
            var build = $"{core.ToLowerInvariant()}@{revision[..8].ToLowerInvariant()}+{(SharedCores.Contains(core) ? "k1" : "w1")}:{(Recompilers.Contains(core) ? "jit-x64" : "interp")}";
            return Valid(build) ? build : null;
        }
        catch (Exception) { return null; }
    }

    /// Only letters, digits and _ - @ + :, with a core name before the @ (a build comes from the other device).
    public static bool Valid(string? build) => build is { Length: > 2 and <= 128 } && build.IndexOf('@') > 0
        && build.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '@' or '+' or ':');

    public static string CoreOf(string build) => build[..build.IndexOf('@')];

    /// The cores this PC could play a game online on, as builds, best first: the one it uses now, then the others it
    /// has for the console that open the game (its BIOS included) and can play online.
    public static List<string> Can(Game game)
    {
        var cores = new List<string?> { CoreChoice.For(game) };
        cores.AddRange(CoreChoice.Options(game.System).Select(option => option.Core));
        cores.Add(CoreCatalog.CoreName(game.System));
        return cores.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(core => EmulatorSession.CanRunAhead(game.System, core) && CoreChoice.CanRun(core, game))
            .Select(For).OfType<string>().ToList();
    }
}
