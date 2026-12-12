namespace Kestrel.Models;

/// The Neo Geo's and Neo Geo CD's BIOS zips, MAME's sets from the player's own system (the iPhone's NeoGeo). Geolith opens
/// them in the System folder: aes.zip (the home console) or neogeo.zip (the arcade MVS), irrmaze.zip for The Irritating
/// Maze, neocdz.zip for CDs and neocd.zip for the front and top loaders. A neogeo.zip added for arcade games serves too.
public static class NeoGeoBios
{
    private static readonly string[] Cartridge = { "aes.zip", "neogeo.zip", "irrmaze.zip" };
    private static readonly string[] Disc = { "neocdz.zip", "neocd.zip" };

    /// The ROMs inside each zip that Geolith reads first (geo.c).
    private static readonly Dictionary<string, string[]> Marks = new()
    {
        ["aes.zip"] = new[] { "neo-po.bin", "neo-epo.bin" }, ["neogeo.zip"] = new[] { "sfix.sfix", "000-lo.lo" },
        ["irrmaze.zip"] = new[] { "236-bios.sp1" }, ["neocdz.zip"] = new[] { "neocd.bin" },
        ["neocd.zip"] = new[] { "front-sp1.bin", "top-sp1.bin" },
    };

    private static string InSystem(string name) => Path.Combine(AppPaths.SystemFiles, name);
    private static string Shared => Path.Combine(ArcadeSets.BiosFolder, "neogeo.zip");

    /// Which BIOS zip a file is: by its name with the right ROMs inside, else (`byContents`) by the ROMs alone.
    public static string? NameOf(string path, bool cd, bool byContents = true)
    {
        var names = cd ? Disc : Cartridge;
        var lower = Path.GetFileName(path).ToLowerInvariant();
        if (!lower.EndsWith(".zip", StringComparison.Ordinal) || (!byContents && !names.Contains(lower))) return null;
        if (Archives.Checksums(path) is not { } files) return null;
        var inside = files.Select(file => Path.GetFileName(file.name).ToLowerInvariant()).ToHashSet();
        bool Fits(string name) => Marks[name].Any(inside.Contains);
        if (names.Contains(lower) && Fits(lower)) return lower;
        return byContents ? names.FirstOrDefault(Fits) : null;
    }

    /// The player's files in the System folder, as full paths.
    public static IEnumerable<string> Installed(bool cd) => (cd ? Disc : Cartridge).Select(InSystem).Where(File.Exists).ToList();

    /// Whether the arcade games' neogeo.zip is there for the Neo Geo as well.
    public static bool HasShared => File.Exists(Shared);

    /// Core options for the game about to start: the home console when its BIOS is there (no coins), else the arcade's;
    /// a 4:3 picture, as a TV showed it.
    public static Dictionary<string, string> Options(GameSystem system)
    {
        if (system == GameSystem.neoGeoCD) return new() { ["geolith_aspect"] = "4:3", ["geolith_cd_system_type"] = "cdz" };
        if (!File.Exists(InSystem("neogeo.zip")) && HasShared) File.Copy(Shared, InSystem("neogeo.zip"));
        return new() { ["geolith_aspect"] = "4:3", ["geolith_system_type"] = File.Exists(InSystem("aes.zip")) ? "aes" : "mvs" };
    }

    public static string LoadProblem(bool cd) => !cd && File.Exists(InSystem("aes.zip"))
        ? "Geolith couldn't start this game. Some games (and many bootlegs) run only on the arcade BIOS: remove the Neo Geo BIOS in Settings › System files and add neogeo.zip alone, or check the game file."
        : "Geolith couldn't start this game. Check that the BIOS zips are MAME's current sets and the game file is complete.";
}
