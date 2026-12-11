using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// HD texture packs for GameCube and Wii games (Dolphin's custom textures). Dolphin looks in Load\Textures under its
/// user folder (Saves\User here) for a folder named after the game's ID ("GM4E01", or "GM4" for every region), or for
/// a "<game id>.txt" file anywhere inside. A pack is linked there, not copied: packs are often gigabytes, and a link
/// (an NTFS junction, which needs no administrator rights) costs no space.
public static partial class TexturePacks
{
    public static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Saves, "User", "Load", "Textures"));

    [GeneratedRegex(@"^[A-Z0-9]{3}([A-Z0-9]{3})?$")]
    private static partial Regex GameId();

    [GeneratedRegex(@"^tex1_", RegexOptions.IgnoreCase)]
    private static partial Regex TextureName();

    /// Whether a folder is a Dolphin texture pack: it holds tex1_… images (looked for a few folders deep).
    public static bool IsPack(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "tex1_*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true })
                .Any(file => TextureName().IsMatch(Path.GetFileName(file)) && Path.GetExtension(file).ToLowerInvariant() is ".png" or ".dds");
        }
        catch (Exception) { return false; }
    }

    /// The game ID the pack is for: its folder's name, or a "<game id>.txt" inside. Null when it has neither.
    public static string? IdOf(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        if (GameId().IsMatch(name)) return name;
        try
        {
            return Directory.EnumerateFiles(folder, "*.txt", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                .Select(Path.GetFileNameWithoutExtension).FirstOrDefault(stem => stem != null && GameId().IsMatch(stem));
        }
        catch (Exception) { return null; }
    }

    /// Links a pack into Dolphin's textures folder. Returns the game ID, or throws with words for the player.
    public static string Add(string folder)
    {
        var id = IdOf(folder) ?? throw new InvalidDataException(
            $"{Path.GetFileName(folder)} looks like a texture pack, but Kestrel Lab can't tell which game it's for. Rename the folder to the game's ID (for example GM4E01) and drop it again.");
        // A folder named after the ID goes in under that name; one marked by an <id>.txt inside keeps its own name.
        var name = GameId().IsMatch(Path.GetFileName(folder.TrimEnd('\\', '/'))) ? id : Path.GetFileName(folder.TrimEnd('\\', '/'));
        var link = Path.Combine(Folder, name);
        if (Directory.Exists(link))
        {
            var info = new DirectoryInfo(link);
            // Only a link Kestrel Lab made is replaced; a real folder someone put there is left alone.
            if (info.LinkTarget == null && !info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException($"There's already a texture folder for {id} in {Folder}.");
            info.Delete();
        }
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, Path.GetFullPath(folder) }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows couldn't link the texture pack.");
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(10000);
        if (!Directory.Exists(link)) throw new InvalidOperationException("Windows couldn't link the texture pack" + (error.Trim() is { Length: > 0 } why ? ": " + why : "."));
        Log.Write($"texture pack {id}: {link} -> {folder}");
        return id;
    }

    /// Whether any pack is installed (Dolphin's custom textures are turned on only then).
    public static bool Any()
    {
        var folder = Path.Combine(AppPaths.Saves, "User", "Load", "Textures");
        try { return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any(); }
        catch (Exception) { return false; }
    }
}
