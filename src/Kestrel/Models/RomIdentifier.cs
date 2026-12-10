namespace Kestrel.Models;

/// Which console a file belongs to, by its extension. Ported from the iOS app's RomIdentifier.classify for the
/// extensions that name one console. Shared ones (.bin, .iso, .cue, .chd, .zip, .7z, .m3u, .pbp, .cso, .rvz, .wad, .elf)
/// need the header and disc sniffing the iOS importer does; they come with the disc consoles (PLAN.md) and are skipped for now.
public static class RomIdentifier
{
    private static readonly Dictionary<string, GameSystem> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nes"] = GameSystem.nes, ["fds"] = GameSystem.nes, ["unf"] = GameSystem.nes, ["unif"] = GameSystem.nes,
        ["sfc"] = GameSystem.snes, ["smc"] = GameSystem.snes, ["fig"] = GameSystem.snes, ["swc"] = GameSystem.snes, ["bs"] = GameSystem.snes,
        ["n64"] = GameSystem.n64, ["z64"] = GameSystem.n64, ["v64"] = GameSystem.n64,
        ["gb"] = GameSystem.gb, ["sgb"] = GameSystem.gb,
        ["gbc"] = GameSystem.gbc,
        ["gba"] = GameSystem.gba,
        ["nds"] = GameSystem.nds, ["dsi"] = GameSystem.nds, ["ids"] = GameSystem.nds,
        ["gen"] = GameSystem.genesis, ["smd"] = GameSystem.genesis,
        ["sms"] = GameSystem.masterSystem,
        ["gg"] = GameSystem.gameGear,
        ["sg"] = GameSystem.sg1000, ["mv"] = GameSystem.sg1000,
        ["pce"] = GameSystem.pcEngine,
        ["a26"] = GameSystem.atari2600,
        ["lnx"] = GameSystem.lynx, ["lyx"] = GameSystem.lynx,
        ["ngp"] = GameSystem.ngp, ["ngc"] = GameSystem.ngp, ["ngpc"] = GameSystem.ngp, ["npc"] = GameSystem.ngp,
        ["ws"] = GameSystem.wonderSwan, ["wsc"] = GameSystem.wonderSwan, ["pc2"] = GameSystem.wonderSwan,
        ["vb"] = GameSystem.virtualBoy, ["vboy"] = GameSystem.virtualBoy,
        ["j64"] = GameSystem.jaguar, ["jag"] = GameSystem.jaguar, ["abs"] = GameSystem.jaguar, ["cof"] = GameSystem.jaguar,
        ["neo"] = GameSystem.neoGeo,
        ["3ds"] = GameSystem.n3ds, ["3dsx"] = GameSystem.n3ds, ["z3dsx"] = GameSystem.n3ds, ["cci"] = GameSystem.n3ds, ["zcci"] = GameSystem.n3ds,
        ["cxi"] = GameSystem.n3ds, ["zcxi"] = GameSystem.n3ds, ["cia"] = GameSystem.n3ds, ["axf"] = GameSystem.n3ds, ["bcci"] = GameSystem.n3ds, ["bcxi"] = GameSystem.n3ds,
        ["gcm"] = GameSystem.gamecube, ["gcz"] = GameSystem.gamecube, ["tgc"] = GameSystem.gamecube,
        ["wbfs"] = GameSystem.wii,
        ["cdi"] = GameSystem.dreamcast, ["gdi"] = GameSystem.dreamcast,
        ["wud"] = GameSystem.wiiu, ["wux"] = GameSystem.wiiu, ["wua"] = GameSystem.wiiu, ["rpx"] = GameSystem.wiiu, ["tmd"] = GameSystem.wiiu,
        ["nsp"] = GameSystem.nintendoSwitch, ["nro"] = GameSystem.nintendoSwitch, ["xci"] = GameSystem.nintendoSwitch,
        ["cbn"] = GameSystem.ps1,
    };

    /// The extensions each console's engine opens (RomIdentifier.coreExtensions), for the cores this build has.
    public static readonly Dictionary<GameSystem, string[]> CoreExtensions = new()
    {
        [GameSystem.nes] = new[] { "nes", "fds", "unf", "unif" },
        [GameSystem.snes] = new[] { "sfc", "smc", "fig", "swc", "bs" },
    };

    public static GameSystem? Classify(string path)
    {
        var ext = System.IO.Path.GetExtension(path).TrimStart('.');
        if (ext.Equals("md", StringComparison.OrdinalIgnoreCase)) return IsMegaDriveImage(path) ? GameSystem.genesis : null;
        return ByExtension.TryGetValue(ext, out var system) ? system : null;
    }

    /// A .md file is a Mega Drive image unless it reads as text (a Markdown document beside a game).
    private static bool IsMegaDriveImage(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var prefix = new byte[512];
            var read = file.Read(prefix, 0, prefix.Length);
            if (read == 0) return false;
            if (read >= 0x104 && prefix[0x100] == 'S' && prefix[0x101] == 'E' && prefix[0x102] == 'G' && prefix[0x103] == 'A') return true;
            if (read >= 2 && ((prefix[0] == 0xff && prefix[1] == 0xfe) || (prefix[0] == 0xfe && prefix[1] == 0xff))) return false;
            return prefix.Take(read).Any(b => b == 0x7f || (b < 0x20 && b != 0x09 && b != 0x0a && b != 0x0d));
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }
}
