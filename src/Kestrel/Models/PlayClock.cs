using Avalonia.Threading;

namespace Kestrel.Models;

/// Adds play time to a game while it runs and isn't paused (the iPhone's PlaytimeRecorder), saved every minute, so a crash
/// loses no more than that.
public sealed class PlayClock
{
    private readonly Game _game;
    private readonly Func<bool> _paused;
    private readonly Action _save;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private double _unsaved;

    public PlayClock(Game game, Func<bool> paused, Action save)
    {
        (_game, _paused, _save) = (game, paused, save);
        _timer.Tick += (_, _) => Count();
        _timer.Start();
    }

    private void Count()
    {
        // Never more than a few seconds at a time: the PC may have slept since.
        var seconds = Math.Min(_clock.Elapsed.TotalSeconds, 5);
        _clock.Restart();
        if (_paused()) return;
        _game.PlaySeconds += seconds;
        _unsaved += seconds;
        if (_unsaved < 60) return;
        _unsaved = 0;
        _save();
    }

    public void Stop()
    {
        _timer.Stop();
        Count();
    }
}
