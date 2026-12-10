using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Kestrel.Controller;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Which libretro core plays each console in this build. The same cores, at the same upstream revisions, as the
/// iOS app (LibretroCore.Kind.forSystem): Mesen for the NES, Mesen-S for the Super NES, and mGBA for the Game Boy,
/// Game Boy Color and Game Boy Advance.
public static class CoreCatalog
{
    private static readonly Dictionary<GameSystem, string> Cores = new()
    {
        [GameSystem.nes] = "mesen_libretro",
        [GameSystem.snes] = "mesens_libretro",
        [GameSystem.gb] = "mgba_libretro",
        [GameSystem.gbc] = "mgba_libretro",
        [GameSystem.gba] = "mgba_libretro",
        [GameSystem.genesis] = "clownmdemu_libretro",
        // Mega CD needs the player's own BIOS in the system files folder.
        [GameSystem.segaCD] = "clownmdemu_libretro",
        [GameSystem.ps1] = "pcsx_rearmed_libretro",
        [GameSystem.nds] = "melonds_libretro",
        [GameSystem.n64] = "mupen64plus_next_libretro",
        [GameSystem.dreamcast] = "flycast_libretro",
        [GameSystem.psp] = "ppsspp_libretro",
        [GameSystem.gamecube] = "dolphin_libretro",
        [GameSystem.wii] = "dolphin_libretro",
        [GameSystem.ps2] = "play_libretro",
        [GameSystem.n3ds] = "azahar_libretro",
    };

    public static string? CoreName(GameSystem system) => Cores.GetValueOrDefault(system);

    public static string? CorePath(GameSystem system) =>
        CoreName(system) is string name && File.Exists(Path.Combine(AppPaths.Cores, name + ".dll")) ? Path.Combine(AppPaths.Cores, name + ".dll") : null;

    public static bool CanPlay(GameSystem system) => CorePath(system) != null;
}

/// One game running: the core on its own thread, paced by the sound card, with battery saves and save states.
public sealed class EmulatorSession : IDisposable
{
    private const int OutputRate = 48000;
    /// How much sound waits in the queue before the next frame runs: the latency, and what keeps the pace.
    private const double QueueSeconds = 0.06;
    private const double MenuHoldSeconds = 0.45;

    private readonly ControllerManager _pad;
    private readonly ConcurrentQueue<Action> _jobs = new();
    private Thread? _runner;
    private long _frame;
    private volatile bool _stopping;
    private volatile bool _paused;
    private uint _audioDevice;
    private byte[]? _lastBattery;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _resamplePosition;
    private short _lastLeft, _lastRight;

    public Game Game { get; }
    public LibretroCore Core { get; }
    public Func<double> Volume = () => 1;
    /// The Start button held 0.45 s, or Guide: the player wants the pause menu. Raised on the session thread.
    public event Action? MenuRequested;
    /// The game's thread stopped on an error (logged). Raised on the session thread.
    public event Action<string>? Crashed;
    /// Set when the game's thread stopped on an error, for a window that subscribes after it happened.
    public string? Fault { get; private set; }

    public bool Paused
    {
        get => _paused;
        set => _paused = value;
    }

    /// Controller button (positional bit) to the bits it presses on this console, from the player's profile.
    private int[] _padTable = new int[16];

    private EmulatorSession(Game game, LibretroCore core, ControllerManager pad)
    {
        Game = game;
        Core = core;
        _pad = pad;
    }

    /// Loads the core and the game on the session's own thread. Throws with a message for the player.
    public static Task<EmulatorSession> StartAsync(Game game, ControllerManager pad, int[] padTable)
    {
        var dll = CoreCatalog.CorePath(game.System) ?? throw new InvalidOperationException($"{game.System.Name()} games can't be played in this build yet.");
        if (!File.Exists(game.Path)) throw new FileNotFoundException("The game's file isn't where it was added from.", game.Path);
        var ready = new TaskCompletionSource<EmulatorSession>();
        EmulatorSession? session = null;
        Thread? thread = null;
        thread = new Thread(() =>
        {
            try
            {
                var core = LibretroCore.Load(dll, AppPaths.SystemFiles, AppPaths.Saves);
                session = new EmulatorSession(game, core, pad) { _runner = thread, _padTable = padTable };
                core.Buttons = session.ButtonsFor;
                core.Axis = pad.Axis;
                core.Start(game.Path);
                session.LoadBattery();
                if (pad.AudioAvailable) session._audioDevice = Sdl.OpenOutput(OutputRate, 1024);
                ready.SetResult(session);
            }
            catch (Exception error)
            {
                Log.Write($"start {game.Path}: {error}");
                try { session?.Core.Dispose(); } catch (Exception) { }
                ready.SetException(error);
                return;
            }
            // A fault in the game's thread ends the game, not the app.
            try { session!.Loop(); }
            catch (Exception error)
            {
                Log.Write($"session {game.Path}: {error}");
                session!._stopping = true;
                session.Fault = error.Message;
                session.Crashed?.Invoke(error.Message);
            }
            finally { session!.Finish(); }
        }) { IsBackground = true, Name = "Kestrel emulation", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        return ready.Task;
    }

    /// Runs `job` between frames, on the session's thread.
    public Task<T> Invoke<T>(Func<T> job)
    {
        var done = new TaskCompletionSource<T>();
        _jobs.Enqueue(() =>
        {
            try { done.SetResult(job()); }
            catch (Exception error) { done.SetException(error); }
        });
        return done.Task;
    }

    private void Loop()
    {
        var frameStart = _clock.Elapsed.TotalSeconds;
        var lastBatterySave = frameStart;
        var output = new List<short>(4096);
        var input = new short[65536];
        while (!_stopping)
        {
            while (_jobs.TryDequeue(out var job)) job();
            if (_paused)
            {
                Thread.Sleep(5);
                frameStart = _clock.Elapsed.TotalSeconds;
                continue;
            }
            try { Core.Run(); }
            catch (Exception error)
            {
                Log.Write("run: " + error);
                _stopping = true;
                break;
            }
            _frame++;

            var fps = Core.AvInfo.Timing.Fps > 0 ? Core.AvInfo.Timing.Fps : 60;
            var rate = Core.AvInfo.Timing.SampleRate > 0 ? Core.AvInfo.Timing.SampleRate : OutputRate;
            if (Core.PendingAudio > input.Length) input = new short[Core.PendingAudio];
            var count = Core.TakeAudio(input);
            if (_audioDevice != 0 && count > 0)
            {
                output.Clear();
                Resample(input.AsSpan(0, count), rate, output);
                QueueAudio(output);
                // The sound card sets the pace: wait while more than QueueSeconds of sound is waiting.
                var limit = (uint)(OutputRate * 4 * QueueSeconds);
                var waitedSince = _clock.Elapsed.TotalSeconds;
                while (!_stopping && Sdl.SDL_GetQueuedAudioSize(_audioDevice) > limit && _clock.Elapsed.TotalSeconds - waitedSince < 0.25)
                    Thread.Sleep(1);
            }
            else
            {
                // No sound card: keep time with the clock.
                frameStart += 1 / fps;
                var now = _clock.Elapsed.TotalSeconds;
                if (frameStart > now) Thread.Sleep(TimeSpan.FromSeconds(frameStart - now));
                else if (now - frameStart > 0.25) frameStart = now;
            }

            if (_clock.Elapsed.TotalSeconds - lastBatterySave > 30)
            {
                lastBatterySave = _clock.Elapsed.TotalSeconds;
                SaveBattery();
            }
        }
    }

    /// Shuts down on this thread, where the core has always run: after the loop ends, and after a fault too.
    private void Finish()
    {
        while (_jobs.TryDequeue(out var job))
        {
            try { job(); } catch (Exception error) { Log.Write("job: " + error.Message); }
        }
        try { SaveBattery(); } catch (Exception error) { Log.Write("battery: " + error.Message); }
        if (_audioDevice != 0) Sdl.SDL_CloseAudioDevice(_audioDevice);
        _audioDevice = 0;
        try { Core.Dispose(); } catch (Exception error) { Log.Write("core: " + error.Message); }
    }

    /// Linear resampling from the core's rate to the output's 48 kHz, with the game volume.
    private void Resample(ReadOnlySpan<short> input, double sourceRate, List<short> output)
    {
        var frames = input.Length / 2;
        if (frames == 0) return;
        var step = sourceRate / OutputRate;
        var volume = Math.Clamp(Volume(), 0, 1);
        // Positions run from -1 (between the last block's final frame and this block's first) up to, but not
        // including, the last frame: each output interpolates frames i and i + 1. At equal rates (Mesen's 48 kHz) the
        // step is exactly 1, so p lands on frames - 1 itself and would read past the end; it waits for the next block.
        var p = _resamplePosition;
        while (p < frames - 1)
        {
            var i = (int)Math.Floor(p);
            var f = p - i;
            double l0, r0;
            if (i < 0) { l0 = _lastLeft; r0 = _lastRight; } else { l0 = input[i * 2]; r0 = input[i * 2 + 1]; }
            double l1 = input[(i + 1) * 2], r1 = input[(i + 1) * 2 + 1];
            output.Add((short)Math.Clamp((l0 + (l1 - l0) * f) * volume, short.MinValue, short.MaxValue));
            output.Add((short)Math.Clamp((r0 + (r1 - r0) * f) * volume, short.MinValue, short.MaxValue));
            p += step;
        }
        _resamplePosition = p - frames;
        _lastLeft = input[(frames - 1) * 2];
        _lastRight = input[(frames - 1) * 2 + 1];
    }

    private unsafe void QueueAudio(List<short> samples)
    {
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(samples);
        fixed (short* data = span) Sdl.SDL_QueueAudio(_audioDevice, data, (uint)(span.Length * 2));
    }

    // MARK: Buttons

    private double _startDownAt = -1;
    private long _startPulseUntil = -1;
    private bool _startConsumed;

    /// The buttons the game sees. On a controller, tapping Start is Start; holding it 0.45 s opens the pause menu
    /// (as on iOS), so Start reaches the game when the tap ends. The keyboard's Start (Return) goes straight through.
    private int ButtonsFor(int port)
    {
        var pad = Remap(_pad.PadButtons(port));
        if (port != 0) return pad;
        const int start = 1 << ControllerManager.RetroStart;
        var now = _clock.Elapsed.TotalSeconds;
        if ((pad & start) != 0)
        {
            if (_startDownAt < 0) { _startDownAt = now; _startConsumed = false; }
            if (!_startConsumed && now - _startDownAt >= MenuHoldSeconds)
            {
                _startConsumed = true;
                MenuRequested?.Invoke();
            }
            pad &= ~start;
        }
        else if (_startDownAt >= 0)
        {
            if (!_startConsumed) _startPulseUntil = _frame + 6;
            _startDownAt = -1;
        }
        if (_frame < _startPulseUntil) pad |= start;
        return pad | _pad.KeyboardButtons;
    }

    /// The d-pad, sticks and Start keep their jobs; every other button presses what the player's profile says.
    private int Remap(int raw)
    {
        const int kept = 1 << ControllerManager.RetroUp | 1 << ControllerManager.RetroDown | 1 << ControllerManager.RetroLeft
            | 1 << ControllerManager.RetroRight | 1 << ControllerManager.RetroStart;
        var result = raw & kept;
        var rest = raw & ~kept;
        for (var bit = 0; rest != 0; bit++, rest >>= 1)
            if ((rest & 1) != 0) result |= _padTable[bit];
        return result;
    }

    // MARK: Saves

    private string BatteryPath => Path.Combine(AppPaths.Saves, Game.Id.ToString().ToUpperInvariant() + ".sav");

    private void LoadBattery()
    {
        var ram = Core.SaveRam;
        if (ram.IsEmpty || !File.Exists(BatteryPath)) return;
        var saved = File.ReadAllBytes(BatteryPath);
        saved.AsSpan(0, Math.Min(saved.Length, ram.Length)).CopyTo(ram);
        _lastBattery = ram.ToArray();
    }

    private void SaveBattery()
    {
        var ram = Core.SaveRam;
        if (ram.IsEmpty) return;
        if (_lastBattery != null && ram.SequenceEqual(_lastBattery)) return;
        _lastBattery = ram.ToArray();
        try { AtomicFile.Write(BatteryPath, _lastBattery); }
        catch (IOException error) { Log.Write("battery: " + error.Message); }
    }

    public Task<byte[]?> SaveStateAsync() => Invoke(() => Core.Serialize());

    public Task<bool> LoadStateAsync(byte[] state) => Invoke(() => Core.Unserialize(state));

    public Task<bool> RestartAsync() => Invoke(() => { Core.Reset(); return true; });

    /// Stops the game: the session's thread saves the battery, closes the sound and unloads the core.
    public void Dispose()
    {
        _stopping = true;
        _paused = false;
        if (_runner != null && _runner != Thread.CurrentThread) _runner.Join(TimeSpan.FromSeconds(3));
    }
}
