using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// Switch and Switch 2 updates and DLC by their file names: dumps carry the title ID in brackets, "Game [0100ABCD12340000][v0].nsp" (Switch 2: 04…).
/// A base game's ID ends in 000, its update's in 800, its DLC in anything else. Updates and DLC aren't games of their
/// own, so the library leaves them out; updates beside a game are handed to Ryujinx with it.
public static partial class SwitchContent
{
    [GeneratedRegex(@"\[(0[14][0-9A-Fa-f]{14})\]")]
    private static partial Regex TitleIdPattern();
    [GeneratedRegex(@"\[v(\d+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex VersionPattern();

    public static ulong? TitleId(string path) =>
        TitleIdPattern().Match(Path.GetFileName(path)) is { Success: true } match ? Convert.ToUInt64(match.Groups[1].Value, 16) : null;

    /// A Switch 2 game, update or DLC (program IDs 04…), when the file name carries the ID.
    public static bool IsSwitch2(string path) => TitleId(path) is ulong id && id >> 56 == 0x04;

    /// An update or DLC file (not a game to list).
    public static bool IsAddOn(string path) => TitleId(path) is ulong id && (id & 0xFFF) != 0;

    /// The update files for a base game, from the game's own folder and the folders inside it, newest version first.
    public static IReadOnlyList<string> UpdatesFor(string gamePath)
    {
        if (TitleId(gamePath) is not ulong id || (id & 0xFFF) != 0) return Array.Empty<string>();
        var folder = Path.GetDirectoryName(gamePath);
        if (folder == null || !Directory.Exists(folder)) return Array.Empty<string>();
        try
        {
            var files = Directory.EnumerateFiles(folder, "*.nsp")
                .Concat(Directory.EnumerateDirectories(folder).Take(50).SelectMany(sub => Directory.EnumerateFiles(sub, "*.nsp")));
            return files.Where(f => TitleId(f) == (id | 0x800))
                .OrderByDescending(f => VersionPattern().Match(Path.GetFileName(f)) is { Success: true } v ? long.Parse(v.Groups[1].Value) : 0)
                .ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }
}
