using System.Diagnostics;
using System.Text.RegularExpressions;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// PlayStation 3 packages (.pkg) and the licences that unlock them (.rap, .edat), added like any game file. A package
/// is installed by RPCS3's own installer without its window (`--headless --installpkg`, as the firmware is), into
/// RPCS3's dev_hdd0/game in Kestrel Lab's data folder; a game it installs joins the library by its EBOOT.BIN, and an
/// update or DLC goes in beside its game. Licences are copied where RPCS3 looks for them
/// (dev_hdd0/home/00000001/exdata), as its own installer does.
public static class Ps3Packages
{
    private static string Hdd0 => Path.Combine(ExternalEmulator.Rpcs3.DataFolder, "dev_hdd0");
    private static string Exdata => Path.Combine(Hdd0, "home", "00000001", "exdata");
    private static string GameFolder => Path.Combine(Hdd0, "game");

    /// A PS3 package: "\x7FPKG" with package type 1 (2 is a PSP or Vita package).
    public static bool IsPackage(string path)
    {
        if (!Path.GetExtension(path).Equals(".pkg", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[8];
            return file.Read(header, 0, 8) == 8 && header[0] == 0x7F && header[1] == 'P' && header[2] == 'K' && header[3] == 'G'
                && header[6] == 0 && header[7] == 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// A licence: a .rap (16 bytes, named after its content ID) or an .edat ("NPD\0").
    public static bool IsLicence(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            if (ext == ".rap") return new FileInfo(path).Length == 16;
            if (ext != ".edat") return false;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var magic = new byte[4];
            return file.Read(magic, 0, 4) == 4 && magic[0] == 'N' && magic[1] == 'P' && magic[2] == 'D' && magic[3] == 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool Handles(string path) => IsPackage(path) || IsLicence(path);

    /// What an install did: the EBOOT.BIN of each game installed (for the library), how many updates and DLC went in
    /// beside their games, how many licences were copied, and why a file couldn't be installed.
    public sealed record Result(List<string> Games, int AddOns, int Licences, List<string> Problems);

    /// Installs the packages one at a time (RPCS3 takes one per run) and copies the licences. Blocks, so call it off the
    /// window's thread: a large package takes minutes.
    public static Result Install(IEnumerable<string> files)
    {
        var games = new List<string>();
        var problems = new List<string>();
        var addOns = 0;
        var licences = 0;
        foreach (var file in files.Where(IsLicence))
        {
            try
            {
                Directory.CreateDirectory(Exdata);
                File.Copy(file, Path.Combine(Exdata, Path.GetFileName(file)), overwrite: true);
                licences++;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                problems.Add($"couldn't copy the licence {Path.GetFileName(file)}: {error.Message}");
            }
        }
        foreach (var package in files.Where(IsPackage))
        {
            if (!ExternalEmulator.Rpcs3.Available) { problems.Add(ExternalEmulator.Rpcs3.NotReady()); break; }
            if (InstallOne(package) is not string titleId)
            {
                problems.Add($"RPCS3 couldn't install {Path.GetFileName(package)}");
                continue;
            }
            var folder = Path.Combine(GameFolder, titleId);
            var eboot = Path.Combine(folder, "USRDIR", "EBOOT.BIN");
            // HG is a game installed to the drive; a disc game's update (GD) and DLC go with the game they're for.
            var category = ConsoleFolders.SfoValue(Path.Combine(folder, "PARAM.SFO"), "CATEGORY");
            if (category == "HG" && File.Exists(eboot)) games.Add(eboot);
            else addOns++;
        }
        return new Result(games, addOns, licences, problems);
    }

    private static readonly Regex Installed = new(@"Successfully installed (.+?) \(title_id=([A-Z0-9_]+)", RegexOptions.Compiled);

    /// Runs RPCS3's installer on one package and returns the title ID it installed, from RPCS3's log (its exit code is
    /// 0 either way), or null when it failed.
    private static string? InstallOne(string package)
    {
        var rpcs3 = ExternalEmulator.Rpcs3;
        var info = new ProcessStartInfo(rpcs3.ExePath) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(rpcs3.ExePath)! };
        info.Environment["RPCS3_CONFIG_DIR"] = rpcs3.DataFolder + Path.DirectorySeparatorChar;
        info.ArgumentList.Add("--headless");
        info.ArgumentList.Add("--installpkg");
        info.ArgumentList.Add(package);
        using (var process = Process.Start(info) ?? throw new InvalidOperationException("RPCS3 didn't start."))
        {
            if (!process.WaitForExit(TimeSpan.FromMinutes(60))) { try { process.Kill(entireProcessTree: true); } catch (Exception) { } }
            Log.Write($"RPCS3 package install of {Path.GetFileName(package)}: exit {(process.HasExited ? process.ExitCode : -1)}");
        }
        var log = Path.Combine(rpcs3.DataFolder, "log", "RPCS3.log");
        try
        {
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            var name = Path.GetFileName(package);
            return Installed.Matches(text).Cast<Match>()
                .LastOrDefault(match => Path.GetFileName(match.Groups[1].Value).Equals(name, StringComparison.OrdinalIgnoreCase))?.Groups[2].Value;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write($"couldn't read RPCS3's log after installing {Path.GetFileName(package)}: {error.Message}");
            return null;
        }
    }
}
