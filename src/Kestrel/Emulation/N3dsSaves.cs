using Kestrel.Models;

namespace Kestrel.Emulation;

/// A 3DS game's own save and extra data in the 3DS core's virtual SD card (Saves\Azahar\sdmc), moved in and out as
/// folders of save files: the layout Checkpoint and JKSM use on a 3DS, so saves go between Kestrel Lab, a 3DS and other
/// emulators (the iPhone's N3DSPackage saves and extra data). Also says whether an update is installed for the game.
public static class N3dsSaves
{
    public sealed class Problem : Exception { public Problem(string message) : base(message) { } }

    private static string Sdmc => Path.Combine(N3dsContent.UserFolder, "sdmc", "Nintendo 3DS");

    /// The game's title ID, from its cartridge image or program header.
    public static ulong? TitleId(Game game) =>
        game.System == GameSystem.n3ds && ConsoleSaves.GameId(game) is { Length: 16 } text
        && ulong.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var id) && id != 0 ? id : null;

    /// `sdmc/Nintendo 3DS/<id0>/<id1>`, for each ID pair present (the core uses zeros).
    public static List<string> Roots()
    {
        var roots = new List<string>();
        if (Directory.Exists(Sdmc))
            foreach (var id0 in Directory.EnumerateDirectories(Sdmc).Where(d => Path.GetFileName(d).Length == 32))
                roots.AddRange(Directory.EnumerateDirectories(id0).Where(d => Path.GetFileName(d).Length == 32));
        if (roots.Count == 0)
        {
            var zeros = new string('0', 32);
            roots.Add(Path.Combine(Sdmc, zeros, zeros));
        }
        return roots;
    }

    private static string High(ulong id) => ((uint)(id >> 32)).ToString("x8");
    private static string Low(ulong id) => ((uint)id).ToString("x8");

    /// The game's title folder (`title/<high>/<low>`), holding `data` (its save) and, for an installed title, `content`.
    public static string TitleFolder(ulong id)
    {
        var candidates = Roots().Select(r => Path.Combine(r, "title", High(id), Low(id))).ToList();
        return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
    }

    /// The folder holding the save archive's files (`title/00040000/<low>/data/00000001`).
    public static string SaveFolder(ulong id) => Path.Combine(TitleFolder(id), "data", "00000001");

    public static bool HasSave(ulong id) => Directory.Exists(SaveFolder(id)) && Directory.EnumerateFileSystemEntries(SaveFolder(id)).Any();

    /// The installed update's title folder (0004000E), when one is installed.
    public static string? InstalledUpdate(ulong id)
    {
        foreach (var root in Roots())
        {
            var folder = Path.Combine(root, "title", "0004000e", Low(id));
            if (Directory.Exists(Path.Combine(folder, "content"))) return folder;
        }
        return null;
    }

    /// The game's extra data ID from its program's extended header (readable when the program isn't encrypted).
    public static ulong? ExtDataId(string gameFile)
    {
        try
        {
            using var file = File.OpenRead(gameFile);
            byte[]? Read(long offset, int count)
            {
                if (offset < 0 || offset + count > file.Length) return null;
                file.Position = offset;
                var bytes = new byte[count];
                return file.Read(bytes, 0, count) == count ? bytes : null;
            }
            if (Read(0, 0x200) is not { } head) return null;
            long ncch = 0;
            if (head.AsSpan(0x100, 4).SequenceEqual("NCSD"u8)) ncch = BitConverter.ToUInt32(head, 0x120) * 0x200L;
            if (Read(ncch, 0x200) is not { } header || !header.AsSpan(0x100, 4).SequenceEqual("NCCH"u8) || (header[0x18F] & 0x04) == 0) return null;
            if (Read(ncch + 0x200, 0x400) is not { } exheader) return null;
            var id = BitConverter.ToUInt64(exheader, 0x230);
            return id == 0 ? null : id;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// The game's extra data folder (the archive's `user` files), when the game has made it: Azahar's
    /// `extdata/00000000/<ID>/user`. Most games use the middle of their title ID.
    public static string? ExtDataFolder(ulong titleId, string? gameFile)
    {
        var ids = new List<ulong>();
        if (gameFile != null && File.Exists(gameFile) && ExtDataId(gameFile) is ulong own) ids.Add(own);
        ids.Add((titleId & 0xFFFFFFFF) >> 8);
        foreach (var root in Roots())
            foreach (var id in ids)
                foreach (var name in new[] { ((uint)id).ToString("X8"), ((uint)id).ToString("x8") })
                {
                    var user = Path.Combine(root, "extdata", "00000000", name, "user");
                    if (Directory.Exists(user)) return user;
                }
        return null;
    }

    private static string SafeName(string text) =>
        string.Concat(text.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim() is { Length: > 0 } safe ? safe : "Game";

    /// A new folder in `parent`, numbered when the name is taken.
    private static string NewFolder(string parent, string name)
    {
        var path = Path.Combine(parent, name);
        for (var i = 2; Directory.Exists(path) || File.Exists(path); i++) path = Path.Combine(parent, $"{name} ({i})");
        return path;
    }

    /// Copies the game's save files into a new "<title> save" folder in `parent`. Returns the folder.
    public static string ExportSave(ulong id, string title, string parent)
    {
        if (!HasSave(id)) throw new Problem("This game has no save yet. Play it and save in the game first.");
        var folder = NewFolder(parent, SafeName(title) + " save");
        CopyFolder(SaveFolder(id), folder);
        return folder;
    }

    public static string ExportExtData(ulong id, string? gameFile, string title, string parent)
    {
        if (ExtDataFolder(id, gameFile) is not string source) throw new Problem("This game has no extra data yet. Play it first.");
        var folder = NewFolder(parent, SafeName(title) + " extra data");
        CopyFolder(source, folder);
        return folder;
    }

    /// Replaces the game's save with the files in `picked`: a folder of save files (Checkpoint, JKSM or another emulator)
    /// or a folder that contains `00000001`. The current save comes back if a step fails. Only while the game is closed.
    public static void ImportSave(string picked, ulong id)
    {
        if (!Directory.Exists(picked)) throw new Problem("The save couldn't be read.");
        var files = Directory.Exists(Path.Combine(picked, "00000001")) ? Path.Combine(picked, "00000001") : picked;
        if (!Directory.EnumerateFileSystemEntries(files).Any(f => !Path.GetFileName(f).StartsWith('.'))) throw new Problem("That folder is empty.");
        Replace(files, SaveFolder(id), "00000001.before-import");
    }

    /// Replaces the game's extra data with the files in `picked` (Checkpoint's extra data backup: the archive's files).
    /// The game must have made its extra data once, so the archive exists.
    public static void ImportExtData(string picked, ulong id, string? gameFile)
    {
        if (ExtDataFolder(id, gameFile) is not string destination) throw new Problem("Start the game once so it creates its extra data, then import.");
        if (!Directory.Exists(picked)) throw new Problem("Choose the folder with the extra data files.");
        var files = Directory.Exists(Path.Combine(picked, "user")) ? Path.Combine(picked, "user") : picked;
        if (!Directory.EnumerateFileSystemEntries(files).Any(f => !Path.GetFileName(f).StartsWith('.'))) throw new Problem("That folder is empty.");
        Replace(files, destination, "user.before-import");
    }

    /// Puts a copy of `source` in place of `destination`; the one it replaces stays beside it (`aside`) until the copy is
    /// in place, and comes back if the copy fails.
    private static void Replace(string source, string destination, string aside)
    {
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        var backup = Path.Combine(parent, aside);
        if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
        var had = Directory.Exists(destination);
        if (had) Directory.Move(destination, backup);
        try { CopyFolder(source, destination); }
        catch
        {
            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            if (had) Directory.Move(backup, destination);
            throw;
        }
        if (had)
            try { Directory.Delete(backup, recursive: true); } catch (IOException error) { Log.Write("3ds save: " + error.Message); }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(from, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(p => p.StartsWith('.'))) continue;
            var target = Path.Combine(to, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    /// The saves of the game a save import replaces, as Save History names them (relative to the data folder).
    public static List<string> Units(ulong id, string? gameFile, bool extData)
    {
        string Relative(string path) => Path.GetRelativePath(AppPaths.Root, path).Replace(Path.DirectorySeparatorChar, '/');
        if (!extData) return Directory.Exists(TitleFolder(id)) ? new List<string> { Relative(TitleFolder(id)) } : new List<string>();
        return ExtDataFolder(id, gameFile) is string folder
            ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(Relative).ToList() : new List<string>();
    }
}
