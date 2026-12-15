using System.Text.Json;

namespace Kestrel.Models;

/// How fast each game ran the last time it was played (the iPhone's FrameRateLog): one reading a second while the
/// game was in front, not paused and not fast-forwarded. "How does it run?" on the game's page shows it and adds it to
/// the report. Kept in the data folder's frame-rates.json, one record per game.
public static class FrameRateLog
{
    /// The middle reading (what the game usually ran at) and the lowest twentieth, so a single hiccup doesn't count but
    /// a slow stretch does.
    public sealed record Record(double Typical, double Lowest, int Seconds, DateTime Date);

    /// Readings from the first seconds of a session are left out: loading screens and the core starting up.
    public const int SkippedSeconds = 10;
    /// Fewer readings than this make no record.
    public const int MinimumSeconds = 20;

    private static readonly object Gate = new();
    private static readonly Dictionary<Guid, List<double>> Readings = new();
    private static Dictionary<Guid, Record>? _records;

    private static string FilePath => Path.Combine(AppPaths.Root, "frame-rates.json");

    public static void Add(Guid game, double fps)
    {
        if (fps < 1 || !double.IsFinite(fps)) return;
        lock (Gate)
        {
            if (!Readings.TryGetValue(game, out var list)) Readings[game] = list = new List<double>();
            // A day's play at most.
            if (list.Count < 86_400) list.Add(fps);
        }
    }

    /// The record a session's readings make, or null when it was too short.
    public static Record? Summarize(IReadOnlyList<double> readings)
    {
        if (readings.Count < SkippedSeconds + MinimumSeconds) return null;
        var sorted = readings.Skip(SkippedSeconds).OrderBy(value => value).ToList();
        return new Record(sorted[sorted.Count / 2], sorted[sorted.Count / 20], sorted.Count, DateTime.Now);
    }

    /// Ends the game's session and keeps its record if it played long enough.
    public static void Finish(Guid game)
    {
        lock (Gate)
        {
            if (!Readings.Remove(game, out var all) || Summarize(all) is not { } record) return;
            var records = Load();
            records[game] = record;
            try { AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(records)); }
            catch (Exception error) { Log.Write("frame rate: " + error.Message); }
        }
    }

    public static Record? For(Guid game)
    {
        lock (Gate) return Load().TryGetValue(game, out var record) ? record : null;
    }

    private static Dictionary<Guid, Record> Load()
    {
        if (_records != null) return _records;
        try
        {
            _records = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<Guid, Record>>(File.ReadAllBytes(FilePath)) ?? new() : new();
        }
        catch (Exception error)
        {
            Log.Write("frame rate: " + error.Message);
            _records = new();
        }
        return _records;
    }
}
