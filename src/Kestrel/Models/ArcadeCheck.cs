using System.IO.Compression;

namespace Kestrel.Models;

/// `KestrelLab.exe --arcade-check <report.txt>`: how arcade, NAOMI and Neo Geo files are recognised, kept and laid out
/// for their cores, with made-up archives. Their files are four bytes each, chosen to have the checksums MAME's list
/// names; no game data is involved. Needs KESTREL_DATA_FOLDER set to a throwaway folder.
public static class ArcadeCheck
{
    public static int Run(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Check(bool passed, string what) { lines.Add((passed ? "ok    " : "FAIL  ") + what); failed |= !passed; }
        var root = Path.Combine(AppPaths.Root, "arcade-check");
        try
        {
            var games = Path.Combine(root, "games");
            var other = Path.Combine(root, "other");
            Directory.CreateDirectory(games);
            Directory.CreateDirectory(other);
            string Zip(string folder, string name, IEnumerable<uint> crcs, string prefix = "rom")
            {
                var path = Path.Combine(folder, name);
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                var count = 0;
                foreach (var crc in crcs)
                {
                    using var entry = zip.CreateEntry($"{prefix}{count++}.bin").Open();
                    entry.Write(WithCrc(crc));
                }
                return path;
            }
            string Named(string folder, string name, params string[] files)
            {
                var path = Path.Combine(folder, name);
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (var file in files) { using var entry = zip.CreateEntry(file).Open(); entry.Write(new byte[] { 1, 2, 3, (byte)file.Length }); }
                return path;
            }
            Game Of(string path, GameSystem system) => new() { Title = ConsoleFolders.TitleFor(path, system), System = system, Path = path };

            var sets = ArcadeSets.Sets;
            lines.Add($"MAME {ArcadeSets.MameVersion}, {sets.Count} sets");
            var sf2 = Zip(games, "sf2.zip", sets["sf2"].Crcs);
            Check(RomIdentifier.Classify(sf2, strict: true) == GameSystem.arcade, "sf2.zip is an arcade game, in a drive scan too");
            Check(ConsoleFolders.TitleFor(sf2, GameSystem.arcade) == "Street Fighter II: The World Warrior", "its title is MAME's: " + ConsoleFolders.TitleFor(sf2, GameSystem.arcade));
            Check(ArcadeSets.Missing(Of(sf2, GameSystem.arcade)) == null, "nothing is missing from it");
            Check(ArcadeSets.LaunchFile(Of(sf2, GameSystem.arcade)) == sf2, "it starts from its own folder");
            // Light guns (LightGuns): only gun games get the mouse as a gun.
            Check(!LightGuns.Uses(Of(sf2, GameSystem.arcade)), "sf2 isn't a light-gun game");
            Check(LightGuns.Uses(Of(Path.Combine(other, "desertgu.zip"), GameSystem.arcade)), "desertgu (Desert Gun) is a light-gun game");
            Check(LightGuns.Uses(Of(Path.Combine(other, "hotd2.zip"), GameSystem.naomi)), "hotd2 (NAOMI) is a light-gun game");
            Check(!LightGuns.Uses(Of(Path.Combine(other, "desertgu.zip"), GameSystem.nes)), "a NES game is never one");

            var renamed = Zip(other, "Street Fighter 2 (World).zip", sets["sf2"].Crcs);
            Check(RomIdentifier.Classify(renamed) == GameSystem.arcade, "a renamed set is known by its ROMs");
            var staged = ArcadeSets.LaunchFile(Of(renamed, GameSystem.arcade));
            Check(Path.GetFileName(staged) == "sf2.zip" && File.Exists(staged), "and starts under MAME's name");

            var console = Named(other, "pacman.zip", "Pac-Man (USA).nes");
            Check(RomIdentifier.Classify(console) == GameSystem.nes, "a zipped NES game named pacman.zip stays a NES game");
            Check(RomIdentifier.Classify(Named(other, "dkong.zip", "dkong.exe", "data.bin")) != GameSystem.arcade, "a PC program named dkong.zip isn't an arcade game");

            // A Neo Geo game: its BIOS set is kept for every game, and serves the Neo Geo too.
            var mslug = Zip(games, "mslug.zip", sets["mslug"].Crcs.Except(sets["neogeo"].Crcs));
            Check(ArcadeSets.Missing(Of(mslug, GameSystem.arcade))?.Contains("neogeo.zip") == true, "mslug.zip says it needs neogeo.zip");
            var bios = Zip(other, "neogeo.zip", sets["neogeo"].Crcs);
            Check(RomIdentifier.Classify(bios) == null && SystemFile.Recognise(bios)?.Id == "arcadeBIOS", "neogeo.zip is a system file, not a game");
            SystemFile.Recognise(bios)!.Install(bios);
            Check(ArcadeSets.Missing(Of(mslug, GameSystem.arcade)) == null, "with it added, nothing is missing");
            Check(SystemFile.All.First(file => file.Id == "neoGeoBIOS").Installed.Contains("neogeo.zip"), "and the Neo Geo has its BIOS");
            NeoGeoBios.Options(GameSystem.neoGeo);
            Check(File.Exists(Path.Combine(AppPaths.SystemFiles, "neogeo.zip")), "where Geolith opens it");
            var aes = Named(other, "aes.zip", "neo-epo.bin", "000-lo.lo");
            Check(SystemFile.Recognise(aes)?.Id == "neoGeoBIOS", "aes.zip is the Neo Geo's BIOS");
            SystemFile.Recognise(aes)!.Install(aes);
            Check(NeoGeoBios.Options(GameSystem.neoGeo)["geolith_system_type"] == "aes", "with it, games run as the home console");
            Check(SystemFile.Recognise(Named(other, "neocdz.zip", "neocd.bin"))?.Id == "neoGeoCDBIOS", "neocdz.zip is the Neo Geo CD's BIOS");

            // A clone without its parent's ROMs, the parent in another folder of the library.
            var clone = sets.First(s => s.Value.IsGame && s.Value.Parent is string p && sets[p].IsGame && sets[p].Parent == null && s.Value.Bios == null && s.Value.Devices.Length == 0
                && s.Value.Discs.Length == 0 && s.Value.Crcs.Intersect(sets[p].Crcs).Count() > 2 && s.Value.Crcs.Except(sets[p].Crcs).Count() > 2 && !File.Exists(Path.Combine(games, p + ".zip")));
            var parent = clone.Value.Parent!;
            var cloneZip = Zip(games, clone.Key + ".zip", clone.Value.Crcs.Except(sets[parent].Crcs));
            Check(ArcadeSets.Missing(Of(cloneZip, GameSystem.arcade))?.Contains(parent + ".zip") == true, $"{clone.Key}.zip says it needs {parent}.zip");
            var parentZip = Zip(other, parent + ".zip", sets[parent].Crcs);
            ArcadeSets.Library = () => new[] { parentZip, cloneZip };
            Check(ArcadeSets.Missing(Of(cloneZip, GameSystem.arcade)) == null, "with it elsewhere in the library, nothing is missing");
            staged = ArcadeSets.LaunchFile(Of(cloneZip, GameSystem.arcade));
            Check(staged != cloneZip && File.Exists(Path.Combine(Path.GetDirectoryName(staged)!, parent + ".zip")), "and it starts with its parent beside it");
            Check(!File.Exists(Path.Combine(Path.GetDirectoryName(staged)!, "sf2.zip")) && File.Exists(renamed), "the last game's links are gone, its own file isn't");

            // A disc: kept in its set's folder.
            var sf3 = Zip(games, "sfiii3.zip", sets["sfiii3"].Crcs);
            Check(ArcadeSets.Missing(Of(sf3, GameSystem.arcade))?.Contains("cap-33s-2.chd") == true, "sfiii3.zip says it needs its disc");
            var chd = Path.Combine(other, "cap-33s-2.chd");
            File.WriteAllText(chd, "MComprHD");
            Check(RomIdentifier.Classify(chd) == null && SystemFile.Recognise(chd)?.Id == "arcadeBIOS", "the disc is a system file, not a game");
            SystemFile.Recognise(chd)!.Install(chd);
            Check(ArcadeSets.Missing(Of(sf3, GameSystem.arcade)) == null, "with it added, nothing is missing");
            Check(SystemFile.Recognise(sf3) == null, "a game isn't a system file");

            // NAOMI: a GD-ROM game's disc goes where Flycast looks for it.
            var ikaruga = Named(games, "ikaruga.zip", "317-5098-com.ic3", "other.ic4");
            Check(RomIdentifier.Classify(ikaruga) == GameSystem.naomi, "ikaruga.zip is a NAOMI game");
            Check(ConsoleFolders.TitleFor(ikaruga, GameSystem.naomi) == "Ikaruga", "titled Ikaruga");
            ArcadeSets.Library = () => new[] { ikaruga };
            Check(ArcadeSets.LaunchFile(Of(ikaruga, GameSystem.naomi)) == ikaruga, "without a disc it starts from its own folder");
            var gd = Path.Combine(other, "gdl-0010.chd");
            File.WriteAllText(gd, "MComprHD");
            SystemFile.Recognise(gd)!.Install(gd);
            staged = ArcadeSets.LaunchFile(Of(ikaruga, GameSystem.naomi));
            Check(File.Exists(Path.Combine(Path.GetDirectoryName(staged)!, "ikaruga", "gdl-0010.chd")), "with one, the disc is in its set's folder beside it");

            // A set MAME knows and the core here doesn't have.
            var absent = ArcadeSets.NotIncluded(Named(other, "gauntleg.zip", "a.bin", "b.bin"));
            Check(absent != null, "a set the core doesn't include is named: " + absent);

            foreach (var id in new[] { "arcadeBIOS", "neoGeoBIOS", "neoGeoCDBIOS" }) SystemFile.All.First(file => file.Id == id).Remove();
            Check(!ArcadeSets.Installed().Any() && SystemFile.All.First(file => file.Id == "neoGeoBIOS").Installed.Count == 0, "Remove takes them all out");
        }
        catch (Exception error) { Check(false, error.ToString()); }
        finally { try { Directory.Delete(root, recursive: true); } catch (IOException) { } }
        lines.Add(failed ? "FAILED" : "PASSED");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }

    /// Four bytes whose CRC-32 is `crc`.
    private static byte[] WithCrc(uint crc)
    {
        var table = Enumerable.Range(0, 256).Select(n =>
        {
            var c = (uint)n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            return c;
        }).ToArray();
        var state = ~crc;
        for (var step = 0; step < 4; step++)
        {
            var index = Array.FindIndex(table, value => value >> 24 == state >> 24);
            state = (state ^ table[index]) << 8 | (uint)index;
        }
        return BitConverter.GetBytes(state ^ 0xFFFFFFFF);
    }
}
