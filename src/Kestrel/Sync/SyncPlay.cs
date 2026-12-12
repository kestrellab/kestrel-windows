using System.Text.Json;
using Kestrel.Models;

namespace Kestrel.Sync;

// Play history in the cloud library, as the iPhone app keeps it (its SyncPlay.swift): each device writes only its own
// Devices/<device> [<UUID>]/play-<play ID>.json, with when each game was last played and how long on that device. Last
// played is the latest of all the files, and total time their sum: each device only reports time it counted itself.

public sealed record PlayRecord(DateTime? LastPlayed, double Seconds);

/// What a sync learned about a game here: this PC's own time as the cloud remembers it, the other devices' time, and the
/// latest play on any of them.
public sealed record PlayUpdate(double Own, double Others, DateTime? LastPlayed);

public sealed partial class SyncEngine
{
    private const string PlayPrefix = "play-";

    /// The play ID in a play file's name, at the top of the folder or in a device's folder, or null.
    private static Guid? PlayDevice(string path)
    {
        var parts = path.Split('/');
        if (parts.Length != 1 && !(parts.Length == 3 && parts[0] == "Devices")) return null;
        var name = parts[^1];
        return name.StartsWith(PlayPrefix, StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)
            && Guid.TryParse(name[PlayPrefix.Length..^5], out var id) && name == PlayPrefix + Upper(id) + ".json" ? id : null;
    }

    /// Play history is a convenience: a file that can't be read is skipped, never a reason to stop syncing.
    private static Dictionary<string, PlayRecord>? ReadPlay(string file, Guid device)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            var root = document.RootElement;
            if (root.GetProperty("format").GetInt32() != 1 || root.GetProperty("device").GetGuid() != device) return null;
            var games = new Dictionary<string, PlayRecord>();
            foreach (var game in root.GetProperty("games").EnumerateObject())
            {
                var seconds = game.Value.GetProperty("seconds").GetDouble();
                if (seconds is not (>= 0 and < 1e9)) return null;
                DateTime? last = game.Value.TryGetProperty("lastPlayed", out var date) && date.ValueKind == JsonValueKind.Number
                    ? SyncLibrary.Reference.AddSeconds(date.GetDouble()) : null;
                games[game.Name] = new PlayRecord(last, seconds);
            }
            return games;
        }
        catch (Exception error)
        {
            Log.Write("sync: play history: " + error.Message);
            return null;
        }
    }

    private static byte[] PlayWire(Guid device, Dictionary<string, PlayRecord> games)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("format", 1);
            w.WriteString("device", Upper(device));
            w.WriteStartObject("games");
            foreach (var (key, record) in games.OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                w.WriteStartObject(key);
                // Whole milliseconds, so reading a file back gives the same numbers and it isn't written again.
                if (record.LastPlayed is DateTime last) w.WriteNumber("lastPlayed", Math.Round((last.ToUniversalTime() - SyncLibrary.Reference).TotalSeconds, 3));
                w.WriteNumber("seconds", Math.Round(record.Seconds, 1));
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static DateTime? Later(DateTime? a, DateTime? b) => a == null || (b != null && b > a) ? b : a;

    /// Publishes this PC's play history for the games it has, and finds each game's history on every device.
    private Dictionary<Guid, PlayUpdate> SyncPlay(IReadOnlyList<Game> games, Dictionary<string, Guid> ids)
    {
        var updates = new Dictionary<Guid, PlayUpdate>();
        if (_ask.PlayDevice is not Guid device) return updates;
        var files = new Dictionary<Guid, Dictionary<string, PlayRecord>>();
        var mineAt = new List<string>();
        foreach (var name in _objects.ToList())
        {
            if (PlayDevice(name) is not Guid id) continue;
            if (id == device) mineAt.Add(name);
            if (ReadPlay(Full(name), id) is { } read) files[id] = read;
            Release(Full(name));
        }
        // Games this PC no longer has keep their record, so the time comes back if the game is added again.
        var mine = new Dictionary<string, PlayRecord>(files.GetValueOrDefault(device) ?? new());
        var byId = games.ToDictionary(g => g.Id);
        foreach (var (key, id) in ids)
        {
            if (!byId.TryGetValue(id, out var game)) continue;
            var earlier = mine.GetValueOrDefault(key);
            var seconds = Math.Max(game.PlaySeconds, earlier?.Seconds ?? 0);
            // Not a date another device gave this game: this PC didn't play it then.
            var last = game.PlaySeconds > 0 ? Later(game.LastPlayedAt?.ToUniversalTime(), earlier?.LastPlayed) : earlier?.LastPlayed;
            if (seconds > 0 || last != null) mine[key] = new PlayRecord(last, seconds);
        }
        var place = OwnFolder + "/" + PlayPrefix + Upper(device) + ".json";
        var wire = PlayWire(device, mine);
        if (mine.Count > 0 && (!mineAt.SequenceEqual(new[] { place }) || !PlayWire(device, files.GetValueOrDefault(device) ?? new()).AsSpan().SequenceEqual(wire)))
        {
            WriteAtomically(place, wire);
            foreach (var old in mineAt.Where(n => n != place))
                try { File.Delete(Full(old)); _objects.Remove(old); } catch (IOException) { }
        }
        foreach (var (key, id) in ids)
        {
            var own = mine.GetValueOrDefault(key);
            var others = files.Where(f => f.Key != device).Select(f => f.Value.GetValueOrDefault(key)).OfType<PlayRecord>().ToList();
            updates[id] = new PlayUpdate(own?.Seconds ?? 0, others.Sum(o => o.Seconds), others.Aggregate(own?.LastPlayed, (last, o) => Later(last, o.LastPlayed)));
        }
        return updates;
    }
}
