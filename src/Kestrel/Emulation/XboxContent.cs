using System.Buffers.Binary;
using System.Text;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Xbox 360 content that isn't a game of its own: title updates, DLC and other STFS packages (CON, LIVE, PIRS), and
/// install discs (GTA V's "Disc 1 (Install)" and the like, whose packages the play disc reads from the hard drive).
/// Installing them is what Xenia's own File › Install Content does for a read-only package: the file is copied to
/// content/<profile>/<title ID>/<content type>/ under Xenia's storage root, where the game finds it.
public static class XboxContent
{
    private const uint TypeGameOnDemand = 0x00007000, TypeArcade = 0x000D0000, TypeInstaller = 0x000B0000;

    public sealed record Result(int Installed, List<string> Titles, List<string> Problems);

    /// An Xbox 360 package or install disc to install rather than list. Read from the file, whatever it's called.
    /// Xbox 360 packages inside an added folder (a title update copied as 545408A7\000B0000\tu...): they have no
    /// extension, so the folder scan passes over them.
    public static List<string> FindIn(string folder)
    {
        var found = new List<string>();
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var file in Directory.EnumerateFiles(folder, "*", options).Take(20000))
                if (Path.GetExtension(file).Length == 0 && Readable(file) is { } header && header.type is not (TypeGameOnDemand or TypeArcade))
                    found.Add(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return found;
    }

    public static bool Handles(string path)
    {
        try
        {
            if (Package(path) is { } header) return header.type is not (TypeGameOnDemand or TypeArcade);
            return IsInstallDisc(path);
        }
        catch (Exception) { return false; }
    }

    /// A disc whose own name says it installs (Redump's "(Install)") and that carries content packages.
    public static bool IsInstallDisc(string path)
    {
        if (!path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return false;
        if (Path.GetFileNameWithoutExtension(path).IndexOf("install", StringComparison.OrdinalIgnoreCase) < 0) return false;
        try { return DiscPackages(path).Count > 0; }
        catch (Exception) { return false; }
    }

    private static string ContentRoot => Path.Combine(ExternalEmulator.Xenia.DataFolder, "content");

    /// An STFS package's header: magic, content type, title ID and profile ID.
    private static (uint type, uint titleId, ulong profile, string name)? Readable(string path)
    {
        try { return Package(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private static (uint type, uint titleId, ulong profile, string name)? Package(string path)
    {
        using var file = File.OpenRead(path);
        return Package(file, 0);
    }

    private static (uint type, uint titleId, ulong profile, string name)? Package(Stream file, long at)
    {
        var header = new byte[0x500];
        file.Position = at;
        if (file.Read(header, 0, header.Length) != header.Length) return null;
        var magic = Encoding.ASCII.GetString(header, 0, 4);
        if (magic is not ("CON " or "LIVE" or "PIRS")) return null;
        var type = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x344));
        var titleId = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x360));
        var profile = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(0x371));
        var name = Encoding.BigEndianUnicode.GetString(header, 0x411, 0x80);
        var end = name.IndexOf('\0');
        return (type, titleId, profile, (end >= 0 ? name[..end] : name).Trim());
    }

    private static string Destination((uint type, uint titleId, ulong profile, string name) header, string fileName) =>
        Path.Combine(ContentRoot, header.profile.ToString("X16"), header.titleId.ToString("X8"), header.type.ToString("X8"), fileName);

    /// Installs each package or install disc; the install disc's game is the play disc the player adds with it.
    public static Result Install(IEnumerable<string> paths)
    {
        var installed = 0;
        var titles = new List<string>();
        var problems = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (Package(path) is { } header)
                {
                    var target = Destination(header, Path.GetFileName(path));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(path).Length) File.Copy(path, target, overwrite: true);
                    installed++;
                    titles.Add(header.name.Length > 0 ? header.name : Path.GetFileName(path));
                    Log.Write($"xbox content: installed {Path.GetFileName(path)} ({header.type:X8}) for {header.titleId:X8}");
                    continue;
                }
                var packages = DiscPackages(path);
                using var disc = File.OpenRead(path);
                foreach (var (name, offset, size) in packages)
                {
                    if (Package(disc, offset) is not { } inner) continue;
                    var target = Destination(inner, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (File.Exists(target) && new FileInfo(target).Length == size) { installed++; continue; }
                    var partial = target + ".part";
                    using (var output = File.Create(partial))
                    {
                        disc.Position = offset;
                        Copy(disc, output, size);
                    }
                    File.Move(partial, target, overwrite: true);
                    installed++;
                    Log.Write($"xbox content: installed {name} from {Path.GetFileName(path)} for {inner.titleId:X8}");
                }
                titles.Add(Path.GetFileNameWithoutExtension(path));
            }
            catch (Exception error)
            {
                Log.Write($"xbox content: {Path.GetFileName(path)}: {error.Message}");
                problems.Add($"couldn't install {Path.GetFileName(path)}: {error.Message}");
            }
        }
        return new Result(installed, titles, problems);
    }

    private static void Copy(Stream from, Stream to, long size)
    {
        var buffer = new byte[4 << 20];
        while (size > 0)
        {
            var read = from.Read(buffer, 0, (int)Math.Min(buffer.Length, size));
            if (read <= 0) throw new EndOfStreamException("The disc image ends early");
            to.Write(buffer, 0, read);
            size -= read;
        }
    }

    // MARK: The disc's file system (XDVDFS)

    /// The packages in a disc's content folder (content/<profile>/<title>/<type>/<file>): name, offset and size.
    public static List<(string name, long offset, long size)> DiscPackages(string path)
    {
        var found = new List<(string, long, long)>();
        using var file = File.OpenRead(path);
        long partition = -1;
        foreach (var start in new long[] { 0, 0xFD90000, 0x2080000, 0x18300000 })
        {
            var magic = new byte[20];
            file.Position = start + 32 * 2048;
            if (file.Read(magic, 0, 20) == 20 && Encoding.ASCII.GetString(magic) == "MICROSOFT*XBOX*MEDIA") { partition = start; break; }
        }
        if (partition < 0) return found;
        var root = new byte[8];
        file.Read(root, 0, 8);
        var entries = ReadFolder(file, partition, BinaryPrimitives.ReadUInt32LittleEndian(root), BinaryPrimitives.ReadUInt32LittleEndian(root.AsSpan(4)));
        if (Find(entries, "content") is not { } content || !content.folder) return found;
        // content/<profile>/<title>/<type>/<package>
        void Walk((uint sector, uint size) folder, int depth)
        {
            foreach (var entry in ReadFolder(file, partition, folder.sector, folder.size))
            {
                if (entry.folder && depth < 3) Walk((entry.sector, entry.size), depth + 1);
                else if (!entry.folder && depth == 3) found.Add((entry.name, partition + entry.sector * 2048L, entry.size));
            }
        }
        Walk((content.sector, content.size), 0);
        return found;
    }

    private static (string name, uint sector, uint size, bool folder)? Find(List<(string name, uint sector, uint size, bool folder)> entries, string name) =>
        entries.FirstOrDefault(e => e.name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { name: not null } hit ? hit : null;

    /// A directory's entries: a binary tree of records (left, right, sector, size, attributes, name).
    private static List<(string name, uint sector, uint size, bool folder)> ReadFolder(Stream file, long partition, uint sector, uint size)
    {
        var entries = new List<(string, uint, uint, bool)>();
        if (size == 0 || size > 64 << 20) return entries;
        var data = new byte[size];
        file.Position = partition + sector * 2048L;
        if (file.Read(data, 0, data.Length) != data.Length) return entries;
        var seen = new HashSet<int>();
        var stack = new Stack<int>();
        stack.Push(0);
        while (stack.Count > 0)
        {
            var at = stack.Pop() * 4;
            if (at + 14 > data.Length || !seen.Add(at)) continue;
            var left = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
            if (left == 0xFFFF) continue;
            var right = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 2));
            var start = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4));
            var length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 8));
            var attributes = data[at + 12];
            var nameLength = data[at + 13];
            if (at + 14 + nameLength > data.Length) continue;
            entries.Add((Encoding.ASCII.GetString(data, at + 14, nameLength), start, length, (attributes & 0x10) != 0));
            if (left != 0) stack.Push(left);
            if (right != 0) stack.Push(right);
        }
        return entries;
    }
}
