using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// "Find manuals for all games" (iOS ManualBatch): looks up every game without a manual on ScreenScraper, one at a
/// time, within the allowance its answers report (requests a minute and a day), and stops with the reason when that
/// runs out, a login is refused or ScreenScraper is busy. Games it had no manual for aren't asked about again for 30
/// days. Runs on the UI thread between awaits; `Changed` fires after each step so Settings can show progress.
public sealed class ManualSearch
{
    public static ManualSearch Shared { get; } = new();

    public bool IsRunning { get; private set; }
    public int Total { get; private set; }
    public int Done { get; private set; }
    public int Found { get; private set; }
    public string? Current { get; private set; }
    /// Why the last run ended, or what it found.
    public string? Report { get; private set; }
    public event Action? Changed;

    private CancellationTokenSource? _cancel;
    private DateTime _nextStart = DateTime.MinValue;

    public static List<Game> Candidates(IEnumerable<Game> games) => games
        .Where(g => Manuals.Find(g) == null && !Manuals.KnownMissing(g) && ScreenScraper.SystemId(g.System, g.Path) != null)
        .ToList();

    public void Cancel() => _cancel?.Cancel();

    public async Task RunAsync(List<Game> games)
    {
        if (IsRunning) return;
        IsRunning = true;
        Total = games.Count;
        Done = Found = 0;
        Report = null;
        var cancel = (_cancel = new CancellationTokenSource()).Token;
        var networkErrors = 0;
        Changed?.Invoke();
        var queue = new Queue<Game>(games);
        try
        {
            while (queue.Count > 0 && !cancel.IsCancellationRequested)
            {
                if (BudgetProblem() is string budget) { Report = budget; break; }
                var game = queue.Dequeue();
                Current = game.DisplayTitle;
                Changed?.Invoke();
                await WaitTurnAsync(cancel);
                var (manuals, problem) = await ScreenScraper.LookupAsync(game, cancel);
                if (cancel.IsCancellationRequested) break;
                if (problem == null)
                {
                    networkErrors = 0;
                    byte[]? pdf = null;
                    foreach (var media in manuals.Take(2))
                    {
                        await WaitTurnAsync(cancel);
                        (pdf, problem) = await ScreenScraper.DownloadAsync(media, cancel);
                        if (pdf != null || problem?.Kind != ScreenScraper.Failure.NoManual) break;
                    }
                    if (pdf != null) { Manuals.SaveDownloaded(game, pdf); Found++; problem = null; }
                    else problem ??= new ScreenScraper.Problem(ScreenScraper.Failure.NoManual);
                }
                if (problem != null)
                {
                    switch (problem.Kind)
                    {
                        case ScreenScraper.Failure.NoManual or ScreenScraper.Failure.NotFound:
                            networkErrors = 0;
                            Manuals.MarkMissing(game);
                            break;
                        case ScreenScraper.Failure.UnsupportedConsole:
                            break;
                        case ScreenScraper.Failure.Unreachable:
                            if (++networkErrors > 3) { Report = problem.Message; queue.Clear(); continue; }
                            // Back off (5, 15, then 45 seconds) and try the game again later.
                            queue.Enqueue(game);
                            _nextStart = DateTime.UtcNow.AddSeconds(5 * Math.Pow(3, networkErrors - 1));
                            continue;
                        default:
                            Report = problem.Message + " Start again later to carry on.";
                            queue.Clear();
                            continue;
                    }
                }
                Done++;
                Changed?.Invoke();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Log.Write("manuals: " + error.Message); Report = "Stopped: " + error.Message; }
        finally
        {
            if (cancel.IsCancellationRequested) Report ??= "Stopped.";
            Report ??= Found == 0 ? $"Looked up {Done} game{(Done == 1 ? "" : "s")}; ScreenScraper had no manuals for them."
                : $"Found {Found} manual{(Found == 1 ? "" : "s")} for {Done} game{(Done == 1 ? "" : "s")} looked up.";
            if (Found > 0 && !Report.StartsWith("Found", StringComparison.Ordinal)) Report = $"Found {Found} manual{(Found == 1 ? "" : "s")}. " + Report;
            IsRunning = false;
            Current = null;
            Changed?.Invoke();
        }
    }

    /// Stops short of today's allowance: a game's search and download are two requests.
    private static string? BudgetProblem()
    {
        if (ScreenScraper.LastLimits is not { } limits) return null;
        if (limits.Today is int used && limits.PerDay is int most && most > 0 && used + 2 > most)
            return $"Stopped: today's ScreenScraper requests are used up ({used} of {most}). Start again tomorrow to carry on.";
        if (limits.MissesToday is int misses && limits.MissesPerDay is int cap && cap > 0 && misses + 1 > cap)
            return $"Stopped: today's allowance of games ScreenScraper doesn't know is used up ({misses} of {cap}). Start again tomorrow to carry on.";
        return null;
    }

    /// Requests start at most `maxrequestspermin` a minute, and never closer than a second apart.
    private async Task WaitTurnAsync(CancellationToken cancel)
    {
        var perMinute = ScreenScraper.LastLimits?.PerMinute ?? 0;
        var spacing = perMinute > 0 ? Math.Max(1.0, 60.0 / perMinute) : 1.0;
        var now = DateTime.UtcNow;
        var start = now > _nextStart ? now : _nextStart;
        _nextStart = start.AddSeconds(spacing);
        if (start > now) await Task.Delay(start - now, cancel);
    }
}
