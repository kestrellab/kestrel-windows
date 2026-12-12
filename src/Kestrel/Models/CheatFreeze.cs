using System.Text.Json;

namespace Kestrel.Models;

/// Remembers when a game froze, or didn't close normally, while cheats were on, so the next time it's played Kestrel Lab
/// can suggest turning them off (iOS CheatFreezeWatch). Codes from the online list can patch a game's program and hang
/// it minutes later, and nothing on screen says the cheat was the cause.
///
/// Written only when a game with cheats starts, its cheats change, it stalls or it closes, never per frame. Each
/// incident is shown once. Safe from any thread.
public static class CheatFreeze
{
    public sealed class Incident
    {
        /// The game was still running when Kestrel Lab last stopped: no stall was seen.
        public bool NotClosed { get; set; }
        public List<Guid> Cheats { get; set; } = new();
        public List<string> Names { get; set; } = new();
    }

    private sealed class State
    {
        public Dictionary<Guid, Incident> Running { get; set; } = new();
        public Dictionary<Guid, Incident> Incidents { get; set; } = new();
    }

    private static readonly object Lock = new();
    private static State? _state;
    private static string FilePath => Path.Combine(AppPaths.Root, "cheat-freeze.json");

    private static State Load()
    {
        if (_state != null) return _state;
        try { if (File.Exists(FilePath)) _state = JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath)); }
        catch (Exception error) { Log.Write("cheat freeze hint: " + error.Message); }
        _state ??= new State();
        // A game left running by an earlier start never closed: it crashed, or the app was ended while it was frozen.
        foreach (var (game, run) in _state.Running) _state.Incidents.TryAdd(game, new Incident { NotClosed = true, Cheats = run.Cheats, Names = run.Names });
        if (_state.Running.Count > 0) { _state.Running.Clear(); Save(); }
        return _state;
    }

    private static void Save()
    {
        try
        {
            if (_state!.Running.Count == 0 && _state.Incidents.Count == 0) File.Delete(FilePath);
            else AtomicFile.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(_state));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("cheat freeze hint: " + error.Message); }
    }

    /// A game started with these cheats, or they changed while it runs. Only the ones turned on count.
    public static void Playing(Guid game, IEnumerable<GameCheat> cheats)
    {
        var on = cheats.Where(cheat => cheat.Enabled).ToList();
        lock (Lock)
        {
            var state = Load();
            if (on.Count > 0) state.Running[game] = new Incident { Cheats = on.Select(cheat => cheat.Id).ToList(), Names = on.Select(cheat => cheat.DisplayName).ToList() };
            // Nothing stored and nothing to store: no write, so games without cheats cost nothing.
            else if (!state.Running.Remove(game)) return;
            Save();
        }
    }

    /// The watchdog saw the game stop. Nothing happens unless cheats are on.
    public static void Stalled(Guid game)
    {
        lock (Lock)
        {
            var state = Load();
            if (!state.Running.TryGetValue(game, out var run)) return;
            state.Incidents[game] = new Incident { Cheats = run.Cheats, Names = run.Names };
            Save();
            Log.Write($"cheat freeze hint: the game stopped while these cheats were on: {List(run.Names)}");
        }
    }

    /// The game closed, or ended on an error that was reported.
    public static void Ended(Guid game)
    {
        lock (Lock)
            if (Load().Running.Remove(game)) Save();
    }

    /// The incident not shown yet for a game, taken out so it's shown once. Null when its cheats are off or gone since.
    public static Incident? Take(Guid game)
    {
        lock (Lock)
        {
            if (!Load().Incidents.Remove(game, out var incident)) return null;
            Save();
            return GameCheats.For(game).Any(cheat => cheat.Enabled && incident.Cheats.Contains(cheat.Id)) ? incident : null;
        }
    }

    /// Turns the incident's cheats off in the game's list.
    public static void TurnOff(Incident incident, Guid game)
    {
        var cheats = GameCheats.For(game);
        foreach (var cheat in cheats.Where(cheat => incident.Cheats.Contains(cheat.Id))) cheat.Enabled = false;
        GameCheats.Save(game, cheats);
        Log.Write($"cheat freeze hint: turned off {List(incident.Names)}");
    }

    public static string Title(Incident incident) => incident.NotClosed ? "The game didn't close normally" : "The game stopped responding";

    public static string Message(Incident incident) =>
        $"Last time, the game {(incident.NotClosed ? "didn't close normally" : "stopped responding")} while these cheats were on: {List(incident.Names)}. Cheats from the online list can freeze a game. Turn them off?";

    /// Names for a sentence: the first five, then how many more.
    private static string List(List<string> names) =>
        string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more" : "");
}
