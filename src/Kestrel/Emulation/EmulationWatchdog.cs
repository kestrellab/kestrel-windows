using System.Threading;
using System.Diagnostics;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Watches a game's emulation thread (and the app's window thread) from a timer of its own, so a freeze reaches the log
/// and the player window even when the frozen thread is the one that would have said so (the iPhone's
/// EmulationWatchdog.swift). The emulation thread only marks what it is doing (Mark), a few times a frame: a clock read
/// and two plain writes, nothing a console can feel.
public sealed class EmulationWatchdog : IDisposable
{
    public enum Stage { starting, work, paused, waiting, core, achievements, rewind, between, sleeping, stopped }

    public enum Stall
    {
        /// The emulation thread hasn't come round its loop for StallSeconds: the game is frozen, almost always inside
        /// the core.
        noFrames,
        /// The window thread hasn't answered for StallSeconds: the app's window is frozen.
        window,
    }

    /// What the emulation thread is doing, for a sentence in the log and the report.
    public static string Activity(Stage stage) => stage switch
    {
        Stage.starting => "starting",
        Stage.work => "running work handed to it (cheats, save states, settings)",
        Stage.paused => "paused",
        Stage.waiting => "waiting for the other players (netplay)",
        Stage.core => "inside the core, running a frame",
        Stage.achievements => "checking achievements",
        Stage.rewind => "rewinding or saving a rewind checkpoint",
        Stage.between => "between frames (sound, recording, battery save)",
        Stage.sleeping => "waiting for the next frame's time",
        _ => "stopped",
    };

    /// Seconds without a turn of the loop before the game counts as frozen.
    public int StallSeconds { get; init; } = 10;
    /// The same before the first frame is done: a big core's first frame can build its shaders for a while.
    public int FirstFrameSeconds { get; init; } = 45;
    /// Seconds without an answer from the window thread before it is noted in the log.
    public const int WindowSilentSeconds = 3;

    private volatile int _stage = (int)Stage.starting;
    private long _stageSince = Stopwatch.GetTimestamp();
    private long _loops;
    private long _frames;

    private readonly System.Threading.Timer _timer;
    private readonly Func<string> _describe;
    private readonly Action<Action>? _postToWindow;
    private long _lastLoops = -1;
    private int _stalledSeconds;
    private volatile bool _windowAnswered = true;
    private int _windowSilentSeconds;
    private bool _windowStallRaised;

    /// The game has been frozen for StallSeconds or more (until it moves again).
    public bool Frozen { get; private set; }
    /// Raised on the watchdog's own thread once each time a stall reaches its limit.
    public event Action<Stall>? Stalled;
    /// Raised on the watchdog's thread when a frozen game makes frames again, with how long it was frozen.
    public event Action<int>? Recovered;

    /// What the emulation thread was doing when it stopped, for the report.
    public string Snapshot
    {
        get
        {
            var stage = (Stage)_stage;
            var since = (Stopwatch.GetTimestamp() - Interlocked.Read(ref _stageSince)) / (double)Stopwatch.Frequency;
            return $"{Activity(stage)} for {since:0} s; {Interlocked.Read(ref _frames)} frames made";
        }
    }

    /// `describe` gives the play time and the settings for a log line. `postToWindow` posts an action to the window
    /// thread (null: the window isn't watched, as in the self-check).
    public EmulationWatchdog(Func<string> describe, Action<Action>? postToWindow)
    {
        _describe = describe;
        _postToWindow = postToWindow;
        _timer = new System.Threading.Timer(_ => Tick(), null, 1000, 1000);
    }

    /// Emulation thread: it now does `stage`. `newLoop` counts a turn of the loop; `frame` a frame made.
    public void Mark(Stage stage, bool newLoop = false, bool frame = false)
    {
        if (_stage != (int)stage)
        {
            Interlocked.Exchange(ref _stageSince, Stopwatch.GetTimestamp());
            _stage = (int)stage;
        }
        if (newLoop) Interlocked.Increment(ref _loops);
        if (frame) Interlocked.Increment(ref _frames);
    }

    private void Tick()
    {
        try
        {
            var loops = Interlocked.Read(ref _loops);
            var stage = (Stage)_stage;
            var progressed = loops != _lastLoops;
            if (progressed || stage == Stage.stopped)
            {
                if (Frozen)
                {
                    Log.Write($"watchdog: the game makes frames again after {_stalledSeconds} s");
                    Frozen = false;
                    Recovered?.Invoke(_stalledSeconds);
                }
                _stalledSeconds = 0;
            }
            else
            {
                _stalledSeconds++;
                var limit = Interlocked.Read(ref _frames) == 0 ? FirstFrameSeconds : StallSeconds;
                if (_stalledSeconds == limit)
                {
                    Frozen = true;
                    Log.Write($"watchdog: no frames for {limit} s: the emulation thread has been {Snapshot}; window thread "
                        + (_windowSilentSeconds > 0 ? $"not answering for {_windowSilentSeconds} s" : "answering") + " · " + _describe());
                    Stalled?.Invoke(Stall.noFrames);
                }
            }
            _lastLoops = loops;

            // The window thread: asked once a second, answered when it gets to it.
            if (_postToWindow == null) return;
            if (_windowAnswered)
            {
                if (_windowSilentSeconds >= WindowSilentSeconds) Log.Write($"watchdog: the window answers again after {_windowSilentSeconds} s");
                _windowSilentSeconds = 0;
                _windowStallRaised = false;
                _windowAnswered = false;
                _postToWindow(() => _windowAnswered = true);
            }
            else
            {
                _windowSilentSeconds++;
                if (_windowSilentSeconds == WindowSilentSeconds)
                    Log.Write($"watchdog: the window hasn't answered for {WindowSilentSeconds} s; the emulation thread is {Activity(stage)}, "
                        + (progressed ? "still making frames" : "making no frames") + " · " + _describe());
                if (_windowSilentSeconds >= StallSeconds && !_windowStallRaised)
                {
                    _windowStallRaised = true;
                    Stalled?.Invoke(Stall.window);
                }
            }
        }
        catch (Exception error) { Log.Write("watchdog: " + error.Message); }
    }

    public void Dispose() => _timer.Dispose();
}
