using System.IO.Compression;
using SharpCompress.Archives.SevenZip;

namespace Kestrel.Models;

/// Cartridge games kept in a .zip or .7z, as most collections keep them (the iOS importer unpacks them on import). The
/// library keeps the archive; playing unpacks the game once into the data folder's Cache\Unpacked, which keeps the
/// most recently played few. .7z is read with SharpCompress (MIT).
public static class Archives
{
    private const long LargestGame = 512L << 20;
    private const int KeepUnpacked = 8;

    /// The game file inside, its console and extension: the largest entry with a cartridge extension.
    public static bool IsArchive(string path) =>
        path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);

    private static bool IsSevenZip(string path) => path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);

    /// Every file in the archive: its name inside and its size.
    private static List<(string name, long size)> Entries(string path)
    {
        if (IsSevenZip(path))
        {
            using var seven = SevenZipArchive.OpenArchive(path);
            return seven.Entries.Where(entry => !entry.IsDirectory && entry.Key != null).Select(entry => (entry.Key!, entry.Size)).ToList();
        }
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.Where(entry => !entry.FullName.EndsWith('/')).Select(entry => (entry.FullName, entry.Length)).ToList();
    }

    private static void Extract(string path, string name, string target)
    {
        if (IsSevenZip(path))
        {
            using var seven = SevenZipArchive.OpenArchive(path);
            var entry = seven.Entries.FirstOrDefault(e => e.Key == name) ?? throw new InvalidDataException("The game in this archive couldn't be read.");
            using var input = entry.OpenEntryStream();
            using var output = File.Create(target);
            input.CopyTo(output);
            return;
        }
        using var zip = ZipFile.OpenRead(path);
        var file = zip.GetEntry(name) ?? throw new InvalidDataException("The game in this archive couldn't be read.");
        file.ExtractToFile(target, overwrite: true);
    }

    /// The CRC-32 and size of the game inside, as the archive records them (nothing is unpacked).
    public static (uint crc, long size)? GameChecksum(string archive)
    {
        try
        {
            if (GameInside(archive) is not { } inside) return null;
            if (IsSevenZip(archive))
            {
                using var seven = SevenZipArchive.OpenArchive(archive);
                var entry = seven.Entries.FirstOrDefault(e => e.Key == inside.entry);
                return entry == null ? null : ((uint)entry.Crc, entry.Size);
            }
            using var zip = ZipFile.OpenRead(archive);
            var file = zip.GetEntry(inside.entry);
            return file == null ? null : (file.Crc32, file.Length);
        }
        catch (Exception) { return null; }
    }

    /// Every file in the archive with its CRC-32, as the archive records them (nothing is unpacked). Null when it can't
    /// be read.
    public static List<(string name, uint crc)>? Checksums(string archive)
    {
        try
        {
            if (IsSevenZip(archive))
            {
                using var seven = SevenZipArchive.OpenArchive(archive);
                return seven.Entries.Where(entry => !entry.IsDirectory && entry.Key != null).Select(entry => (entry.Key!, (uint)entry.Crc)).ToList();
            }
            using var zip = ZipFile.OpenRead(archive);
            return zip.Entries.Where(entry => !entry.FullName.EndsWith('/')).Select(entry => (entry.FullName, entry.Crc32)).ToList();
        }
        catch (Exception) { return null; }
    }

    public static (string entry, GameSystem system, string ext)? GameInside(string archive)
    {
        try
        {
            (string, GameSystem, string)? best = null;
            long bestSize = -1;
            foreach (var (name, size) in Entries(archive))
            {
                if (size == 0 || size > LargestGame) continue;
                var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
                if (RomIdentifier.CartridgeSystem(ext) is not GameSystem system || size <= bestSize) continue;
                best = (name, system, ext);
                bestSize = size;
            }
            return best;
        }
        catch (Exception) { return null; }
    }

    private static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "Unpacked"));

    /// The game's file to hand the core: the zip's game unpacked (reused while the zip is unchanged), or the path as is.
    /// A DOS game's zip (its whole folder) is opened by DOSBox Pure as it is (DOSGames), and a DICE game's zip of ROMs
    /// by DICE.
    public static string Playable(Game game)
    {
        if (!IsArchive(game.Path) || game.System is GameSystem.dos or GameSystem.dice) return game.Path;
        if (GameInside(game.Path) is not { } inside) throw new InvalidDataException("This archive has no game in it that Kestrel Lab can play.");
        var folder = AppPaths.Ensure(Path.Combine(Folder, game.Id.ToString().ToUpperInvariant()));
        var target = Path.Combine(folder, Path.GetFileName(inside.entry));
        var zipTime = File.GetLastWriteTimeUtc(game.Path);
        if (!File.Exists(target) || File.GetLastWriteTimeUtc(target) < zipTime)
        {
            Extract(game.Path, inside.entry, target + ".tmp");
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
