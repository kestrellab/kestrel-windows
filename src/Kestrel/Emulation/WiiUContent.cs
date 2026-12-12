using System.Text.RegularExpressions;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Wii U updates and DLC, unpacked as code, content and meta folders. They go into Cemu's own storage
/// (mlc01\usr\title\0005000e for updates, 0005000c for DLC), where its File › Install game title puts them and where the
/// game finds them. The player's folder is only read.
public static class WiiUContent
{
    private const string Update = "0005000E", AddOn = "0005000C";

    public sealed record Result(int Installed, List<string> Problems);

    /// The title ID and version in a title folder's meta\meta.xml.
    private static (string id, int version)? Title(string folder)
    {
        try
        {
            var meta = Path.Combine(folder, "meta", "meta.xml");
            if (!File.Exists(meta)) return null;
            var text = File.ReadAllText(meta);
            var id = Regex.Match(text, @"<title_id[^>]*>\s*([0-9A-Fa-f]{16})\s*<");
            if (!id.Success) return null;
            var version = Regex.Match(text, @"<title_version[^>]*>\s*(\d+)\s*<");
            return (id.Groups[1].Value.ToUpperInvariant(), version.Success && int.TryParse(version.Groups[1].Value, out var number) ? number : 0);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public static bool IsAddOn(string folder) => Title(folder) is { } title && (title.id.StartsWith(Update) || title.id.StartsWith(AddOn));

    /// Whether a game file (code\*.rpx) is inside an update or DLC, which isn't a game of its own.
    public static bool IsInAddOn(string file) => Path.GetDirectoryName(Path.GetDirectoryName(file)) is string folder && IsAddOn(folder);

    /// The updates and DLC in a folder: itself, or folders up to three levels inside it.
    public static List<string> FindIn(string folder)
    {
        if (IsAddOn(folder)) return new List<string> { folder };
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
            return Directory.EnumerateFiles(folder, "meta.xml", options)
                .Select(meta => Path.GetDirectoryName(Path.GetDirectoryName(meta))).OfType<string>().Where(IsAddOn).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return new List<string>(); }
    }

    /// Where Cemu keeps a title ("0005000E101C9500").
    private static string HomeOf(string id) =>
        Path.Combine(ExternalEmulator.For(GameSystem.wiiu)!.DataFolder, "mlc01", "usr", "title", id[..8].ToLowerInvariant(), id[8..].ToLowerInvariant());

    public static Result Install(IEnumerable<string> folders)
    {
        var installed = 0;
        var problems = new List<string>();
        foreach (var folder in folders)
        {
            var name = Path.GetFileName(folder.TrimEnd('\\', '/'));
            if (Title(folder) is not { } title) continue;
            var home = HomeOf(title.id);
            // Copied beside its place first, so a copy that stops halfway never stands in for a whole one.
            var part = home + ".part";
            try
            {
                if (Title(home) is { } there && there.version > title.version) { problems.Add($"{name} is older than the one already installed"); continue; }
                if (Directory.Exists(part)) Directory.Delete(part, recursive: true);
                var files = new[] { "code", "content", "meta" }.Select(p => Path.Combine(folder, p)).Where(Directory.Exists)
                    .SelectMany(p => new DirectoryInfo(p).EnumerateFiles("*", SearchOption.AllDirectories)).ToList();
                var needed = files.Sum(f => f.Length);
                if (new DriveInfo(Path.GetPathRoot(home)!).AvailableFreeSpace < needed + (200L << 20))
                {
                    problems.Add($"{name} needs {Game.FormatBytes(needed)} free on the drive with the data folder");
                    continue;
                }
                foreach (var file in files)
                {
                    var target = Path.Combine(part, Path.GetRelativePath(folder, file.FullName));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    file.CopyTo(target, overwrite: true);
                }
                if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
                Directory.Move(part, home);
                installed++;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Write("wii u content: " + error.Message);
                problems.Add($"{name} couldn't be installed. Close the Wii U game if it's running");
                try { if (Directory.Exists(part)) Directory.Delete(part, recursive: true); } catch (Exception) { }
            }
        }
        return new Result(installed, problems);
    }

    /// For `--wiiu-content-check`: installs a made-up update and checks what's there. Run with a test data folder.
    public static List<string> Check()
    {
        var lines = new List<string>();
        void Test(bool ok, string what) => lines.Add((ok ? "pass: " : "FAIL: ") + what);
        var root = Path.Combine(AppPaths.Root, "wiiu-check");
        string Make(string at, string id, int version, string text)
        {
            var folder = Path.Combine(root, at);
            foreach (var part in new[] { "code", "content\\sub", "meta" }) Directory.CreateDirectory(Path.Combine(folder, part));
            File.WriteAllText(Path.Combine(folder, "meta", "meta.xml"), $"<menu><title_id type=\"hexBinary\" length=\"8\">{id}</title_id><title_version type=\"unsignedInt\" length=\"4\">{version}</title_version></menu>");
            File.WriteAllText(Path.Combine(folder, "code", "game.rpx"), text);
            File.WriteAllText(Path.Combine(folder, "content", "sub", "data.bin"), text);
            return folder;
        }
        try
        {
            var game = Make("game", "00050000101C9500", 0, "base");
            var update = Make("set\\update", "0005000E101C9500", 32, "new");
            var older = Make("older", "0005000E101C9500", 16, "old");
            Make("set\\dlc", "0005000C101C9500", 0, "dlc");
            var home = HomeOf("0005000E101C9500");
            Test(!IsAddOn(game) && IsAddOn(update), "an update is told from a game");
            Test(RomIdentifier.Classify(Path.Combine(update, "code", "game.rpx")) == null && RomIdentifier.Classify(Path.Combine(game, "code", "game.rpx")) == GameSystem.wiiu, "only the game is listed");
            Test(FindIn(Path.Combine(root, "set")).Count == 2, "both are found in a folder of them");
            Test(Install(FindIn(Path.Combine(root, "set"))) is { Installed: 2, Problems.Count: 0 }, "both are installed");
            Test(File.ReadAllText(Path.Combine(home, "content", "sub", "data.bin")) == "new" && File.Exists(Path.Combine(update, "code", "game.rpx")), "copied, and the player's folder is untouched");
            Test(Install(new[] { older }) is { Installed: 0, Problems.Count: 1 } && File.ReadAllText(Path.Combine(home, "code", "game.rpx")) == "new", "an older update doesn't replace a newer one");
            Test(!Directory.Exists(home + ".part"), "nothing half-copied is left");
        }
        catch (Exception error) { Test(false, error.ToString()); }
        finally { try { Directory.Delete(root, recursive: true); } catch (Exception) { } }
        return lines;
    }
}
