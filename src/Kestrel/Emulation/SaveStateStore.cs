using Kestrel.Models;

namespace Kestrel.Emulation;

/// One saved moment of a game: the core's state plus a screenshot and the time it was taken (iOS SaveSlot).
public sealed record SaveSlot(Guid GameId, string Kind, int Index, DateTime Date)
{
    public string Id => $"{Kind}-{Index}";
    public string StatePath => SaveStateStore.FilePath(GameId, Kind, Index, "state");
    public string ThumbnailPath => SaveStateStore.FilePath(GameId, Kind, Index, "png");
    /// Which core made the state ("mgba_libretro" and its version, one per line): beside it, so the state itself stays
    /// byte for byte what the iPhone writes and reads. States without one (older, synced or imported) load as before.
    public string CorePath => SaveStateStore.FilePath(GameId, Kind, Index, "core");
}

/// Save states on disk, under States\<game id>\, named as on iOS: manual-<n>.state and manual-<n>.png.
/// Each manual save is its own slot; automatic saves (auto-<n>) are taken while playing, the newest 40 kept (iOS
/// RewindTimelineView.autoLimit). Load state loads the newest manual save; the picker shows both.
public static class SaveStateStore
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (string Core, GameSystem System, string Version)> _cores = new();

    /// The core a game is being played on (EmulatorSession at start): states written from now on record it, and a state
    /// from another core is refused (CoreMismatch). Kept after the game closes, so the save on closing records it too.
    public static void Playing(Guid gameId, string core, GameSystem system, string version) => _cores[gameId] = (core, system, version);

    /// The core a state was made with, if it says.
    public static string? CoreOf(SaveSlot slot)
    {
        try { return File.Exists(slot.CorePath) ? File.ReadLines(slot.CorePath).FirstOrDefault()?.Trim() is { Length: > 0 } core ? core : null : null; }
        catch (IOException) { return null; }
    }

    /// A sentence for the player when this state was made with another core than the one the game runs on now (loading
    /// it would fail or crash the game); null when it can load.
    public static string? CoreMismatch(SaveSlot slot)
    {
        if (!_cores.TryGetValue(slot.GameId, out var now) || CoreOf(slot) is not string made || made == now.Core) return null;
        return $"This save state was made with {CoreChoice.Name(made, now.System)}, and this game now runs on {CoreChoice.Name(now.Core, now.System)}. " +
               "Choose that core again in Game settings to load it.";
    }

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

    /// Settings › Playing › Automatic saves kept.
    public static int AutoLimit => Math.Clamp(AppSettings.Shared?.AutoSavesKept ?? 40, 5, 200);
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
        if (_cores.TryGetValue(gameId, out var made))
        {
            try { File.WriteAllText(slot.CorePath, made.Core + "\n" + made.Version + "\n"); }
            catch (IOException) { }
        }
        return slot;
    }

    private static long SizeOf(SaveSlot slot)
    {
        try { return new FileInfo(slot.StatePath).Length; } catch (IOException) { return 0; }
    }

    public static void Delete(SaveSlot slot)
    {
        try { File.Delete(slot.StatePath); File.Delete(slot.ThumbnailPath); File.Delete(slot.CorePath); }
        catch (IOException) { }
    }

    /// The state's bytes. Large states are packed: TXL4 (Apple's LZ4, written by both apps) and TXLZ (LZFSE, from older
    /// iPhone builds).
    /// Null, as for an unreadable file, when the state is from another core than the game's (CoreMismatch says why).
    public static byte[]? Read(SaveSlot slot)
    {
        if (CoreMismatch(slot) is string mismatch) { Log.Write("state: " + mismatch); return null; }
        var data = File.ReadAllBytes(slot.StatePath);
        if (data.Length >= 4 && data[0] == 'T' && data[1] == 'X' && data[2] == 'L' && data[3] == '4') return AppleLz4.Decode(data.AsSpan(4));
        if (data.Length >= 4 && data[0] == 'T' && data[1] == 'X' && data[2] == 'L' && data[3] == 'Z') return AppleLzfse.Decode(data.AsSpan(4));
        return data.Length == 0 ? null : data;
    }
}
