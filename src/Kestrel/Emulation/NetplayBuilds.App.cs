using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Netplay;

/// The parts of NetplayBuilds that need the rest of the app, kept out of Netplay/ so that folder compiles on its own
/// (the Android app's tests build it as the other player).
public static partial class NetplayBuilds
{
    /// Points the standalone parts at this app's folders; Program calls it before anything online can start.
    public static void UseAppFolders()
    {
        CoresFolder = () => AppPaths.Cores;
        NetplayBios.SystemFolder = () => AppPaths.SystemFiles;
    }

    /// Consoles played between devices only with a host that names its build: an older app may run another revision.
    public static bool NeedsBuild(GameSystem system) =>
        system is GameSystem.atari2600 or GameSystem.colecoVision or GameSystem.intellivision or GameSystem.atari5200 or GameSystem.msx;

    /// The cores this PC could play a game online on, as builds, best first: the one it uses now, then the others it
    /// has for the console that open the game (its BIOS included) and can play online.
    public static List<string> Can(Game game)
    {
        var cores = new List<string?> { CoreChoice.For(game) };
        cores.AddRange(CoreChoice.Options(game.System).Select(option => option.Core));
        cores.Add(CoreCatalog.CoreName(game.System));
        return cores.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(core => EmulatorSession.CanPlayOnline(game.System, core) && CoreChoice.CanRun(core, game))
            .SelectMany(core => new[] { For(core), ForShared(core) }).OfType<string>().ToList();
    }
}
