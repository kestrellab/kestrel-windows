using System.Text.Json;
using Kestrel.Models;

namespace Kestrel.Sync;

/// One copy per device (docs/sync-on-request.md, rule 11). The folder this PC serves over Wi-Fi doesn't keep a second copy
/// of a game or system file the PC has: this list says which pieces of the folder are read from the PC's own file. A piece
/// whose file changed or went is no longer in the folder. Only for the Wi-Fi folder; a cloud folder keeps its own files.
public static class SyncServed
{
    public sealed record Piece(string Source, long Offset, long Length, long Size, long Ticks);

    private static readonly object Gate = new();
    private static Dictionary<string, Piece>? _pieces;
    private static string ListFile => Path.Combine(AppPaths.Root, "Wi-Fi Sync", "served.json");

    private static string Plain(string folder) => Path.GetFullPath(folder).TrimEnd('\\', '/');
    public static bool Hosts(string root) => string.Equals(Plain(root), Plain(WifiSyncServer.Folder), StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, Piece> Pieces()
    {
        if (_pieces != null) return _pieces;
        try { if (File.Exists(ListFile)) _pieces = JsonSerializer.Deserialize<Dictionary<string, Piece>>(File.ReadAllText(ListFile)); }
        catch (Exception error) { Log.Write("wi-fi sync: served.json: " + error.Message); }
        return _pieces ??= new();
    }

    private static void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ListFile)!);
        AtomicFile.Write(ListFile, JsonSerializer.SerializeToUtf8Bytes(_pieces));
    }

    private static bool Valid(Piece piece) =>
        new FileInfo(piece.Source) is { Exists: true } file && file.Length == piece.Size && file.LastWriteTimeUtc.Ticks == piece.Ticks;

    /// Every piece that can be read now, by its name in the folder.
    public static List<string> Names()
    {
        lock (Gate)
        {
            var good = new Dictionary<(string, long, long), bool>();
            return Pieces().Where(p =>
            {
                var key = (p.Value.Source, p.Value.Size, p.Value.Ticks);
                if (!good.TryGetValue(key, out var valid)) good[key] = valid = Valid(p.Value);
                return valid;
            }).Select(p => p.Key).ToList();
        }
    }

    /// The PC's file at the start of the piece, or null when it isn't served any more.
    public static FileStream? Open(string name, out long length)
    {
        Piece? piece;
        lock (Gate) Pieces().TryGetValue(name, out piece);
        length = piece?.Length ?? 0;
        if (piece == null || !Valid(piece)) return null;
        return new FileStream(piece.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20) { Position = piece.Offset };
    }

    public static void Add(Dictionary<string, Piece> pieces)
    {
        lock (Gate)
        {
            foreach (var (name, piece) in pieces) Pieces()[name] = piece;
            Save();
        }
    }

    public static void Remove(string name)
    {
        lock (Gate) if (Pieces().Remove(name)) Save();
    }

    public static void Rename(string from, string to)
    {
        lock (Gate)
        {
            if (!Pieces().Remove(from, out var piece)) return;
            Pieces()[to] = piece;
            Save();
        }
    }

    /// Forgets the pieces whose file changed or went.
    public static void Prune()
    {
        var names = Names().ToHashSet();
        lock (Gate)
        {
            var gone = Pieces().Keys.Where(n => !names.Contains(n)).ToList();
            foreach (var name in gone) Pieces().Remove(name);
            if (gone.Count > 0) Save();
        }
    }
}
