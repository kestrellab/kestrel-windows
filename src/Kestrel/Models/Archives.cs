using System.IO.Compression;

namespace Kestrel.Models;

/// Cartridge games kept in a .zip, as most collections keep them (the iOS importer unpacks them on import). The
/// library keeps the .zip; playing unpacks the game once into the data folder's Cache\Unpacked, which keeps the most
/// recently played few.
public static class Archives
{
    private const long LargestGame = 512L << 20;
    private const int KeepUnpacked = 8;

    /// The game file inside, its console and extension: the largest entry with a cartridge extension.
    public static (string entry, GameSystem system, string ext)? GameInside(string zip)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            (string, GameSystem, string)? best = null;
            long bestSize = -1;
            foreach (var entry in archive.Entries)
            {
                if (entry.Length == 0 || entry.Length > LargestGame || entry.FullName.EndsWith('/')) continue;
                var ext = Path.GetExtension(entry.Name).TrimStart('.').ToLowerInvariant();
                if (RomIdentifier.CartridgeSystem(ext) is not GameSystem system || entry.Length <= bestSize) continue;
                best = (entry.FullName, system, ext);
                bestSize = entry.Length;
            }
            return best;
        }
        catch (Exception) { return null; }
    }

    private static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "Unpacked"));

    /// The game's file to hand the core: the zip's game unpacked (reused while the zip is unchanged), or the path as is.
    public static string Playable(Game game)
    {
        if (!game.Path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return game.Path;
        if (GameInside(game.Path) is not { } inside) throw new InvalidDataException("This .zip has no game in it that Kestrel Lab can play.");
        var folder = AppPaths.Ensure(Path.Combine(Folder, game.Id.ToString().ToUpperInvariant()));
        var target = Path.Combine(folder, Path.GetFileName(inside.entry));
        var zipTime = File.GetLastWriteTimeUtc(game.Path);
        if (!File.Exists(target) || File.GetLastWriteTimeUtc(target) < zipTime)
        {
            using var archive = ZipFile.OpenRead(game.Path);
            var entry = archive.GetEntry(inside.entry) ?? throw new InvalidDataException("The game in this .zip couldn't be read.");
            entry.ExtractToFile(target + ".tmp", overwrite: true);
            File.Move(target + ".tmp", target, overwrite: true);
        }
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow);
        Tidy();
        return target;
    }

    /// Keeps the most recently played unpacked games.
    private static void Tidy()
    {
        try
        {
            foreach (var old in new DirectoryInfo(Folder).GetDirectories().OrderByDescending(d => d.LastWriteTimeUtc).Skip(KeepUnpacked))
                old.Delete(recursive: true);
        }
        catch (IOException) { }
    }
}
