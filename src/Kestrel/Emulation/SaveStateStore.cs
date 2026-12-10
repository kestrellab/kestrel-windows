using Kestrel.Models;

namespace Kestrel.Emulation;

/// One saved moment of a game: the core's state plus a screenshot and the time it was taken (iOS SaveSlot).
public sealed record SaveSlot(Guid GameId, string Kind, int Index, DateTime Date)
{
    public string Id => $"{Kind}-{Index}";
    public string StatePath => SaveStateStore.FilePath(GameId, Kind, Index, "state");
    public string ThumbnailPath => SaveStateStore.FilePath(GameId, Kind, Index, "png");
}

/// Save states on disk, under States\<game id>\, named as on iOS: manual-<n>.state and manual-<n>.png.
/// Each manual save is its own slot; automatic saves (auto-<n>) are taken while playing, the newest 40 kept (iOS
/// RewindTimelineView.autoLimit). Load state loads the newest manual save; the picker shows both.
public static class SaveStateStore
{
    public static string Directory(Guid gameId) =>
        AppPaths.Ensure(Path.Combine(AppPaths.States, gameId.ToString().ToUpperInvariant()));

    internal static string FilePath(Guid gameId, string kind, int index, string extension) =>
        Path.Combine(Directory(gameId), $"{kind}-{index}.{extension}");

    /// Every slot of one kind, newest first.
    public static List<SaveSlot> Slots(Guid gameId, string kind = "manual")
    {
        var result = new List<SaveSlot>();
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory(gameId), "*.state"))
        {
            var parts = Path.GetFileNameWithoutExtension(file).Split('-');
            if (parts.Length != 2 || parts[0] != kind || !int.TryParse(parts[1], out var index)) continue;
            var info = new FileInfo(file);
            if (info.Length == 0) continue;
            result.Add(new SaveSlot(gameId, kind, index, info.LastWriteTimeUtc));
        }
        return result.OrderByDescending(slot => slot.Date).ToList();
    }

    public const int AutoLimit = 40;

    /// Manual and automatic saves together, newest first (the rewind timeline).
    public static List<SaveSlot> Timeline(Guid gameId) =>
        Slots(gameId).Concat(Slots(gameId, "auto")).OrderByDescending(slot => slot.Date).ToList();

    public static SaveSlot? Write(byte[] state, byte[]? thumbnailPng, Guid gameId, string kind = "manual")
    {
        if (state.Length == 0) return null;
        var existing = Slots(gameId, kind);
        var next = (existing.Select(slot => slot.Index).DefaultIfEmpty(0).Max()) + 1;
        var slot = new SaveSlot(gameId, kind, next, DateTime.UtcNow);
        if (kind == "auto") foreach (var old in existing.Skip(AutoLimit - 1)) Delete(old);
        AtomicFile.Write(slot.StatePath, state);
        if (thumbnailPng != null) AtomicFile.Write(slot.ThumbnailPath, thumbnailPng);
        return slot;
    }

    public static void Delete(SaveSlot slot)
    {
        try { File.Delete(slot.StatePath); File.Delete(slot.ThumbnailPath); }
        catch (IOException) { }
    }

    /// The state's bytes. The iPhone compresses large states: TXL4 (Apple's LZ4) is read here; TXLZ (LZFSE) not yet.
    public static byte[]? Read(SaveSlot slot)
    {
        var data = File.ReadAllBytes(slot.StatePath);
        if (data.Length >= 4 && data[0] == 'T' && data[1] == 'X' && data[2] == 'L' && data[3] == '4') return AppleLz4.Decode(data.AsSpan(4));
        if (data.Length >= 4 && data[0] == 'T' && data[1] == 'X' && data[2] == 'L' && data[3] == 'Z') return null; // LZFSE: not yet
        return data.Length == 0 ? null : data;
    }
}
