using System.Text.Json;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Which save states came from another device (Texel 1.0.6's SaveOrigins): sync records the device name and the save's
/// date as it puts a state from another device in place, and the Saves screen shows "From <device>". A slot saved over
/// here gets a new date, stops matching and loses its label.
public static class SaveOrigins
{
    private sealed record Origin(string Device, DateTime Date);

    private static readonly object Lock = new();
    private static Dictionary<string, Dictionary<string, Origin>>? _games;
    private static string FilePath => Path.Combine(AppPaths.Root, "save-origins.json");

    private static Dictionary<string, Dictionary<string, Origin>> Games()
    {
        if (_games != null) return _games;
        try { _games = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Origin>>>(File.ReadAllText(FilePath)) : null; }
        catch (Exception error) when (error is IOException or JsonException) { Log.Write("save origins: " + error.Message); }
        return _games ??= new();
    }

    /// Sync put a state in place: from another device (its name), or null for one this PC made.
    public static void Record(Guid game, string slot, string? device, DateTime date)
    {
        lock (Lock)
        {
            var games = Games();
            var key = game.ToString().ToUpperInvariant();
            if (device == null)
            {
                if (games.TryGetValue(key, out var slots) && slots.Remove(slot) && slots.Count == 0) games.Remove(key);
            }
            else
            {
                if (!games.TryGetValue(key, out var slots)) games[key] = slots = new();
                slots[slot] = new Origin(device, date.ToUniversalTime());
            }
            try { AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(games)); }
            catch (Exception error) { Log.Write("save origins: " + error.Message); }
        }
    }

    /// The device a state was made on: null for one made here, or saved over here since it arrived.
    public static string? Device(SaveSlot slot)
    {
        lock (Lock)
        {
            if (!Games().TryGetValue(slot.GameId.ToString().ToUpperInvariant(), out var slots) || !slots.TryGetValue(slot.Id, out var origin)) return null;
            return Math.Abs((origin.Date - slot.Date.ToUniversalTime()).TotalSeconds) < 2 ? origin.Device : null;
        }
    }
}
