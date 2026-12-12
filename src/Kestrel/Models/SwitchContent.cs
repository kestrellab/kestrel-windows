using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// Switch and Switch 2 updates and DLC. A title ID tells what a file is: a base game's ends in 000, its update's in 800,
/// its DLC in anything else (Switch 2: IDs start 04). The ID comes from the name when a dump carries it in brackets
/// ("Game [0100ABCD12340000][v0].nsp"), otherwise from inside the NSP: its ticket is named after it (rights ID = title
/// ID + key generation), so nothing is decrypted. Updates and DLC aren't games of their own: the library leaves them
/// out and they are handed to the emulator with their game.
public static partial class SwitchContent
{
    [GeneratedRegex(@"\[(0[14][0-9A-Fa-f]{14})\]")]
    private static partial Regex TitleIdPattern();
    [GeneratedRegex(@"\[v(\d+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex VersionPattern();
    [GeneratedRegex(@"(^|[^a-z])(update|upd|dlc|add-?on|patch)([^a-z]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex AddOnWordPattern();

    private static readonly ConcurrentDictionary<string, (long size, DateTime time, ulong[] ids)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// Every title ID a file names: from its name, else its tickets (an NSP of several DLC has several).
    public static IReadOnlyList<ulong> TitleIds(string path)
    {
        if (TitleIdPattern().Match(Path.GetFileName(path)) is { Success: true } match) return new[] { Convert.ToUInt64(match.Groups[1].Value, 16) };
        if (!IsPackage(path)) return Array.Empty<ulong>();
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return Array.Empty<ulong>();
            if (Cache.TryGetValue(path, out var cached) && cached.size == info.Length && cached.time == info.LastWriteTimeUtc) return cached.ids;
            var ids = Entries(path).Where(name => name.EndsWith(".tik", StringComparison.OrdinalIgnoreCase) && name.Length == 32 + 4)
                .Select(name => ulong.TryParse(name.AsSpan(0, 16), System.Globalization.NumberStyles.HexNumber, null, out var id) ? id : 0)
                .Where(id => id >> 56 is 0x01 or 0x04).Distinct().OrderBy(id => id).ToArray();
            Cache[path] = (info.Length, info.LastWriteTimeUtc, ids);
            return ids;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return Array.Empty<ulong>(); }
    }

    /// An NSP, or an NSZ (the same PFS0 with its content files compressed, its tickets as they are).
    private static bool IsPackage(string path) =>
        path.EndsWith(".nsp", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".nsz", StringComparison.OrdinalIgnoreCase);

    public static ulong? TitleId(string path) => TitleIds(path) is { Count: > 0 } ids ? ids[0] : null;

    /// The file names inside an NSP (a PFS0 archive): its NCAs, tickets and certificates.
    public static List<string> Entries(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var head = new byte[16];
        if (stream.Read(head, 0, 16) != 16 || head[0] != 'P' || head[1] != 'F' || head[2] != 'S' || head[3] != '0') return new();
        var count = BitConverter.ToInt32(head, 4);
        var tableSize = BitConverter.ToInt32(head, 8);
        if (count is <= 0 or > 4096 || tableSize is <= 0 or > 1 << 20) return new();
        var rest = new byte[count * 24 + tableSize];
        if (stream.Read(rest, 0, rest.Length) != rest.Length) return new();
        var names = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var offset = BitConverter.ToInt32(rest, i * 24 + 16);
            if (offset < 0 || offset >= tableSize) continue;
            var start = count * 24 + offset;
            var end = Array.IndexOf(rest, (byte)0, start);
            names.Add(Encoding.UTF8.GetString(rest, start, (end < 0 ? rest.Length : end) - start));
        }
        return names;
    }

    /// A Switch 2 game, update or DLC (IDs 04…).
    public static bool IsSwitch2(string path) => TitleId(path) is ulong id && id >> 56 == 0x04;

    /// An update or DLC file (not a game to list): by its title ID, or, when it has none to read, by its name.
    public static bool IsAddOn(string path)
    {
        if (!IsPackage(path)) return false;
        var ids = TitleIds(path);
        if (ids.Count > 0) return ids.All(id => (id & 0xFFF) != 0);
        return AddOnWordPattern().IsMatch(Path.GetFileNameWithoutExtension(path));
    }

    public static bool IsUpdate(ulong id) => (id & 0xFFF) == 0x800;

    /// Whether an update or DLC ID belongs to a base game: updates are base | 0x800, DLC are (base + 0x1000) + n.
    public static bool Belongs(ulong addOn, ulong baseId) =>
        IsUpdate(addOn) ? addOn == (baseId | 0x800) : (addOn & ~0xFFFUL) == baseId + 0x1000;

    // MARK: Files the player added

    private static string AddedFile => Path.Combine(AppPaths.Root, "switch-add-ons.json");

    /// Updates and DLC the player added by hand (Add files), wherever they are.
    public static List<string> Added()
    {
        try { return File.Exists(AddedFile) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(AddedFile)) ?? new() : new(); }
        catch (Exception) { return new(); }
    }

    public static void Remember(IEnumerable<string> files)
    {
        var list = Added();
        foreach (var file in files)
            if (!list.Contains(file, StringComparer.OrdinalIgnoreCase)) list.Add(file);
        list.RemoveAll(f => !File.Exists(f));
        AtomicFile.Write(AddedFile, JsonSerializer.SerializeToUtf8Bytes(list));
    }

    /// Update and DLC files for a base game: the ones the player added, and NSPs in the game's folder and the folders
    /// inside it.
    private static IEnumerable<string> Candidates(string gamePath)
    {
        var folder = Path.GetDirectoryName(gamePath);
        IEnumerable<string> nearby = Array.Empty<string>();
        if (folder != null && Directory.Exists(folder))
        {
            try
            {
                nearby = Directory.EnumerateFiles(folder, "*.ns?")
                    .Concat(Directory.EnumerateDirectories(folder).Take(50).SelectMany(sub => Directory.EnumerateFiles(sub, "*.ns?")))
                    .Where(IsPackage).ToList();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return Added().Where(File.Exists).Concat(nearby).Where(f => !string.Equals(f, gamePath, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static long Version(string path) => VersionPattern().Match(Path.GetFileName(path)) is { Success: true } v ? long.Parse(v.Groups[1].Value) : 0;

    /// The update files for a base game, newest version first.
    public static IReadOnlyList<string> UpdatesFor(string gamePath)
    {
        if (TitleId(gamePath) is not ulong id || (id & 0xFFF) != 0) return Array.Empty<string>();
        return Candidates(gamePath).Where(f => TitleIds(f).Any(t => IsUpdate(t) && Belongs(t, id)))
            .OrderByDescending(Version).ThenByDescending(f => new FileInfo(f).Length).ToList();
    }

    /// The DLC files for a base game.
    public static IReadOnlyList<string> DlcFor(string gamePath)
    {
        if (TitleId(gamePath) is not ulong id || (id & 0xFFF) != 0) return Array.Empty<string>();
        return Candidates(gamePath).Where(f => TitleIds(f) is { Count: > 0 } ids && ids.All(t => !IsUpdate(t) && Belongs(t, id))).ToList();
    }
}
