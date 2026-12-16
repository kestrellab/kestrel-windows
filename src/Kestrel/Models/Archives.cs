using System.IO.Compression;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Readers;

namespace Kestrel.Models;

/// Games kept in archives (the iPhone's ArchiveExtractor). Cartridge games in a .zip or .7z, as most collections keep
/// them, stay in their archive: the library keeps the archive, and playing unpacks the game once into the data folder's
/// Cache\Unpacked, which keeps the most recently played few. Everything else is unpacked once when it is added, into the
/// data folder's "Unpacked games" (the iPhone unpacks every archive on import): RAR, tar, gzip, xz and bzip2 (a .tar
/// inside any of them too), a zip or 7z with a password, and a zip or 7z holding a disc game or more archives.
/// Archives inside an archive (a ZIP of ZIPs, a 7z holding a RAR) are opened too, up to three deep. SharpCompress (MIT)
/// reads all of them.
public static class Archives
{
    private const long LargestGame = 512L << 20;
    private const int KeepUnpacked = 8;

    /// The formats, as About lists them.
    public const string FormatsText = "ZIP, 7z, RAR, tar, gzip, xz, bzip2";

    public enum Kind { zip, sevenZip, rar, tar, gzip, xz, bzip2 }

    /// A .zip or .7z: kept as it is, and its cartridge game unpacked when played.
    public static bool IsArchive(string path) =>
        path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);

    private static bool IsSevenZip(string path) => path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);

    /// The other archive types, by their extensions: unpacked when added.
    private static readonly HashSet<string> OtherExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "rar", "tar", "gz", "tgz", "xz", "txz", "bz2", "tbz", "tbz2",
    };

    /// Archive extensions opened when they are found inside an archive (ArchiveExtractor.nestedExtensions). A PS Vita
    /// .vpk is a zip too, but Vita3K installs it as it is, so it stays whole here.
    private static readonly HashSet<string> NestedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "zip", "7z", "rar", "tar", "gz", "tgz", "xz", "txz", "bz2", "tbz", "tbz2",
    };

    /// RAR, tar, gzip, xz or bzip2: always unpacked when added.
    public static bool IsOtherArchive(string path) => OtherExtensions.Contains(Path.GetExtension(path).TrimStart('.'));

    /// Any archive Kestrel Lab opens.
    public static bool IsAnyArchive(string path) => IsArchive(path) || IsOtherArchive(path);

    /// What kind of archive a file is: by its first bytes, then its extension. Games that are zip files themselves
    /// (an iPhone .ipa, a PS Vita .vpk) are not archives here.
    public static Kind? Detect(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (ext is "ipa" or "vpk") return null;
        try
        {
            using var file = File.OpenRead(path);
            var head = new byte[8];
            var got = file.Read(head, 0, head.Length);
            bool Starts(params byte[] magic) => got >= magic.Length && head.AsSpan(0, magic.Length).SequenceEqual(magic);
            if (Starts(0x50, 0x4B, 0x03, 0x04)) return Kind.zip;
            if (Starts(0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C)) return Kind.sevenZip;
            if (Starts(0x52, 0x61, 0x72, 0x21, 0x1A, 0x07)) return Kind.rar;
            if (Starts(0x1F, 0x8B)) return Kind.gzip;
            if (Starts(0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00)) return Kind.xz;
            if (Starts(0x42, 0x5A, 0x68)) return Kind.bzip2;
            if (file.Length > 262)
            {
                file.Position = 257;
                var magic = new byte[5];
                if (file.Read(magic, 0, 5) == 5 && System.Text.Encoding.ASCII.GetString(magic) == "ustar") return Kind.tar;
            }
        }
        catch (Exception) { }
        return ext switch
        {
            "zip" => Kind.zip,
            "7z" => Kind.sevenZip,
            "rar" => Kind.rar,
            "tar" => Kind.tar,
            "gz" or "tgz" => Kind.gzip,
            "xz" or "txz" => Kind.xz,
            "bz2" or "tbz" or "tbz2" => Kind.bzip2,
            _ => null,
        };
    }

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

    /// The first bytes of the game inside (a cartridge header), read without unpacking it. Null when it can't be read.
    public static byte[]? GameStart(string archive, int count)
    {
        try
        {
            if (GameInside(archive) is not { } inside) return null;
            Stream input;
            IDisposable owner;
            if (IsSevenZip(archive))
            {
                var seven = SevenZipArchive.OpenArchive(archive);
                owner = seven;
                var entry = seven.Entries.FirstOrDefault(e => e.Key == inside.entry);
                if (entry == null) { seven.Dispose(); return null; }
                input = entry.OpenEntryStream();
            }
            else
            {
                var zip = ZipFile.OpenRead(archive);
                owner = zip;
                var entry = zip.GetEntry(inside.entry);
                if (entry == null) { zip.Dispose(); return null; }
                input = entry.Open();
            }
            using (owner)
            using (input)
            {
                var buffer = new byte[count];
                var read = 0;
                while (read < count && input.Read(buffer, read, count - read) is var n && n > 0) read += n;
                return buffer[..read];
            }
        }
        catch (Exception) { return null; }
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

    // MARK: Unpacked when added

    /// The archive needs a password before it can be read (its files, or its list of files, are encrypted).
    public sealed class PasswordNeededException : Exception
    {
        public PasswordNeededException() : base("This archive needs a password.") { }
    }

    /// A zip or 7z whose files are encrypted. Unreadable archives are not.
    public static bool IsEncrypted(string path)
    {
        if (!IsArchive(path)) return false;
        try
        {
            using var archive = ArchiveFactory.OpenArchive(path, new ReaderOptions());
            return archive.Entries.Any(entry => !entry.IsDirectory && entry.IsEncrypted);
        }
        catch (Exception error) { return NeedsPassword(error); }
    }

    /// Whether an archive is unpacked when added rather than kept: every format but zip and 7z; a zip or 7z with a
    /// password; and one with no cartridge game in it but a disc game or more archives (`classified`: the library
    /// already knows it as a game, an arcade set or a DOS program, so it stays).
    public static bool UnpacksOnImport(string path, bool classified)
    {
        if (IsOtherArchive(path)) return Detect(path) != null;
        if (!IsArchive(path)) return false;
        if (IsEncrypted(path)) return true;
        if (classified) return false;
        try
        {
            return Entries(path).Any(entry =>
            {
                var ext = Path.GetExtension(entry.name).TrimStart('.').ToLowerInvariant();
                return NestedExtensions.Contains(ext) || ext is "cue" or "gdi" or "cdi" or "chd" or "iso" or "ccd" or "m3u" or "cso" or "pbp"
                    or "rvz" or "gcz" or "wbfs" or "wua" or "nsp" or "xci" or "3ds" or "cia" or "vpk" or "pkg" or "xiso";
            });
        }
        catch (Exception) { return false; }
    }

    /// Where unpacked games are kept: the data folder's "Unpacked games", a folder per archive.
    public static string UnpackedGames => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Unpacked games"));

    private static bool NeedsPassword(Exception error) =>
        error is PasswordNeededException or SharpCompress.Common.CryptographicException
        || error.Message.Contains("password", StringComparison.OrdinalIgnoreCase)
        || error.InnerException is { } inner && NeedsPassword(inner);

    /// Unpacks an archive into a new folder of its own under "Unpacked games", archives inside it too. Returns the
    /// folder and the inner archives that couldn't be read. Throws PasswordNeededException when it needs a password
    /// (or a different one), and an exception with a sentence for the player when it can't be read at all; the folder
    /// is removed then.
    public static (string folder, List<string> problems) Unpack(string path, string? password)
    {
        var kind = Detect(path) ?? throw new InvalidDataException($"{Path.GetFileName(path)} isn't an archive Kestrel Lab can open.");
        var folder = UniqueFolder(UnpackedGames, StemOf(path));
        try
        {
            ExtractAll(path, kind, folder, password);
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) throw new InvalidDataException($"{Path.GetFileName(path)} has no files in it.");
            var problems = UnpackNested(folder, password);
            return (folder, problems);
        }
        catch (Exception)
        {
            try { Directory.Delete(folder, recursive: true); } catch (Exception) { }
            throw;
        }
    }

    /// "game.tar.gz" is "game"; "game.iso.gz" keeps "game.iso" for the file inside (WriteSingle).
    private static string StemOf(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Length == 0 ? "Archive" : name;
    }

    private static string UniqueFolder(string parent, string name)
    {
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (safe.Length == 0) safe = "Archive";
        var candidate = Path.Combine(parent, safe);
        for (var number = 2; Directory.Exists(candidate) || File.Exists(candidate); number++) candidate = Path.Combine(parent, $"{safe} {number}");
        Directory.CreateDirectory(candidate);
        return candidate;
    }

    /// Where an entry goes inside `destination`, without any part that would leave it ("..", a drive). Null for none.
    private static string? Target(string destination, string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var invalid = Path.GetInvalidFileNameChars();
        var parts = name.Split('/', '\\').Where(part => part.Length > 0 && part != "." && part != "..")
            .Select(part => string.Concat(part.Select(c => invalid.Contains(c) ? '_' : c)).TrimEnd('.', ' ')).Where(part => part.Length > 0).ToList();
        if (parts.Count == 0) return null;
        var target = Path.GetFullPath(Path.Combine(new[] { destination }.Concat(parts).ToArray()));
        return target.StartsWith(Path.GetFullPath(destination) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? target : null;
    }

    private static void ExtractAll(string path, Kind kind, string destination, string? password)
    {
        var options = new ReaderOptions { Password = string.IsNullOrEmpty(password) ? null : password };
        try
        {
            switch (kind)
            {
                case Kind.zip or Kind.sevenZip or Kind.rar:
                {
                    using var archive = ArchiveFactory.OpenArchive(path, options);
                    if (string.IsNullOrEmpty(password) && archive.Entries.Any(entry => !entry.IsDirectory && entry.IsEncrypted))
                        throw new PasswordNeededException();
                    using var reader = archive.ExtractAllEntries();
                    Drain(reader, destination, StemOf(path));
                    break;
                }
                default:
                {
                    // tar, and tar inside gzip, xz or bzip2, through the reader; else a single compressed file.
                    var read = false;
                    try
                    {
                        using var stream = File.OpenRead(path);
                        using var reader = ReaderFactory.OpenReader(stream, options);
                        read = true;
                        Drain(reader, destination, Path.GetFileNameWithoutExtension(path));
                    }
                    catch (Exception error) when (!read && !NeedsPassword(error)) { }
                    if (!read) WriteSingle(path, kind, destination);
                    break;
                }
            }
        }
        catch (Exception error) when (NeedsPassword(error) && error is not PasswordNeededException) { throw new PasswordNeededException(); }
    }

    private static void Drain(IReader reader, string destination, string fallback)
    {
        while (reader.MoveToNextEntry())
        {
            var entry = reader.Entry;
            if (entry.IsDirectory) continue;
            if (Target(destination, entry.Key ?? fallback) is not string target) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = File.Create(target);
            reader.WriteEntryTo(output);
        }
    }

    /// A single compressed file: "game.iso.gz" becomes "game.iso".
    private static void WriteSingle(string path, Kind kind, string destination)
    {
        using var input = File.OpenRead(path);
        using Stream plain = kind switch
        {
            Kind.gzip => new GZipStream(input, CompressionMode.Decompress),
            Kind.xz => new SharpCompress.Compressors.Xz.XZStream(input),
            Kind.bzip2 => SharpCompress.Compressors.BZip2.BZip2Stream.Create(input, SharpCompress.Compressors.CompressionMode.Decompress, true),
            _ => throw new InvalidDataException($"{Path.GetFileName(path)} isn't an archive Kestrel Lab can open."),
        };
        var name = Path.GetFileNameWithoutExtension(path);
        if (Target(destination, name.Length == 0 ? "game" : name) is not string target) throw new InvalidDataException($"{Path.GetFileName(path)} couldn't be read.");
        using var output = File.Create(target);
        plain.CopyTo(output);
    }

    /// Opens the archives inside an unpacked archive, up to three deep and at most 64 of them, each into a folder beside
    /// it named after it; the inner archive is then deleted to free its space. Game folders (PS3, Xbox 360) are left
    /// alone, and so are zips that are games themselves (cartridges, arcade sets, DOS programs). Returns the inner
    /// archives that couldn't be read; one that needs a password other than `password` throws PasswordNeededException.
    private static List<string> UnpackNested(string folder, string? password)
    {
        var problems = new List<string>();
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var opened = 0;
        for (var level = 0; level < 3; level++)
        {
            var inner = NestedArchives(folder).Where(file => !failed.Contains(file)).ToList();
            if (inner.Count == 0) break;
            foreach (var file in inner)
            {
                if (opened >= 64 || Detect(file) is not Kind kind) { failed.Add(file); continue; }
                var destination = UniqueFolder(Path.GetDirectoryName(file)!, StemOf(file));
                try
                {
                    ExtractAll(file, kind, destination, password);
                    File.Delete(file);
                    opened++;
                }
                catch (PasswordNeededException) { try { Directory.Delete(destination, recursive: true); } catch (Exception) { } throw; }
                catch (Exception error)
                {
                    try { Directory.Delete(destination, recursive: true); } catch (Exception) { }
                    failed.Add(file);
                    problems.Add($"{Path.GetFileName(file)}: {error.Message}");
                }
            }
        }
        return problems;
    }

    private static List<string> NestedArchives(string folder)
    {
        var found = new List<string>();
        try
        {
            if (ConsoleFolders.GameIn(folder) != null) return found;
            foreach (var child in Directory.EnumerateDirectories(folder).Where(d => !Path.GetFileName(d).Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)).OrderBy(d => d))
                found.AddRange(NestedArchives(child));
            foreach (var file in Directory.EnumerateFiles(folder).OrderBy(f => f))
            {
                if (!NestedExtensions.Contains(Path.GetExtension(file).TrimStart('.'))) continue;
                // A zip that is a game as it is: a cartridge, an arcade set, a DOS program.
                if (IsArchive(file) && !IsEncrypted(file) && RomIdentifier.Classify(file) != null) continue;
                found.Add(file);
            }
        }
        catch (Exception) { }
        return found;
    }

    // MARK: Played from the archive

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
