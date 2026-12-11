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
    /// Automatic saves of one game stop at this much disk (the newest few are always kept): a GameCube or Wii state is
    /// 25-100 MB even packed, and 40 of them would fill gigabytes.
    public const long AutoBytes = 1L << 30;
    private const int AutoKeep = 5;
    /// States from this size up are packed (iOS SaveStateStore.largeState); smaller ones save instantly as they are.
    private const int LargeState = 8 << 20;

    /// Manual and automatic saves together, newest first (the rewind timeline).
    public static List<SaveSlot> Timeline(Guid gameId) =>
        Slots(gameId).Concat(Slots(gameId, "auto")).OrderByDescending(slot => slot.Date).ToList();

    public static SaveSlot? Write(byte[] state, byte[]? thumbnailPng, Guid gameId, string kind = "manual")
    {
        if (state.Length == 0) return null;
        var existing = Slots(gameId, kind);
        var next = (existing.Select(slot => slot.Index).DefaultIfEmpty(0).Max()) + 1;
        var slot = new SaveSlot(gameId, kind, next, DateTime.UtcNow);
        var stored = state;
        if (state.Length >= LargeState && AppleLz4.Encode(state) is { } packed)
        {
            stored = new byte[packed.Length + 4];
            "TXL4"u8.CopyTo(stored);
            packed.CopyTo(stored, 4);
        }
        if (kind == "auto")
        {
            foreach (var old in existing.Skip(AutoLimit - 1)) Delete(old);
            // Then by size: the oldest go until this one fits in AutoBytes.
            long used = stored.Length;
            foreach (var old in existing.Take(AutoLimit - 1).Select((slot, index) => (slot, index)))
            {
                used += SizeOf(old.slot);
                if (old.index >= AutoKeep - 1 && used > AutoBytes) Delete(old.slot);
            }
        }
        AtomicFile.Write(slot.StatePath, stored);
        if (thumbnailPng != null) AtomicFile.Write(slot.ThumbnailPath, thumbnailPng);
        return slot;
    }

    private static long SizeOf(SaveSlot slot)
    {
        try { return new FileInfo(slot.StatePath).Length; } catch (IOException) { return 0; }
    }

    public static void Delete(SaveSlot slot)
    {
        try { File.Delete(slot.StatePath); File.Delete(slot.ThumbnailPath); }
        catch (IOException) { }
    }

    /// The state's bytes. Large states are packed: TXL4 (Apple's LZ4, written by both apps) and TXLZ (LZFSE, from older
    /// iPhone builds).
    public static byte[]? Read(SaveSlot slot)
    {
        var data = File.ReadAllBytes(slot.StatePath);
        if (data.Length >= 4 && data[0] == 'T' && data[1] == 'X' && data[2] == 'L' && data[3] == '4') return AppleLz4.Decode(data.AsSpan(4));
        if (data.Length >= 4 && data[0] == 'T' && data[1] == 'X' && data[2] == 'L' && data[3] == 'Z') return AppleLzfse.Decode(data.AsSpan(4));
        return data.Length == 0 ? null : data;
    }
}
