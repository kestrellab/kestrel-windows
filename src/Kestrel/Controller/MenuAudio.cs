using System.Threading;
namespace Kestrel.Controller;

/// Menu music and interface sounds, synthesised as the iOS MenuAudio does: a slow ambient chord (an open A major
/// ninth, each voice swelling at its own rate) for music, off by default, and sine blips with a squared fade, 0.22
/// loud, for moves (880 Hz, 35 ms), confirms (1320 Hz, 90 ms) and backs (520 Hz, 70 ms). One thread keeps about 40 ms
/// queued while either is sounding; music is silent while a game plays.
public sealed unsafe class MenuAudio
{
    public enum Cue { move, confirm, back }

    private const int Rate = 48000, Chunk = Rate / 100; // 10 ms
    private static readonly (double frequency, double rate)[] Voices =
    {
        (110.0, 0.050), (164.81, 0.071), (220.0, 0.043), (277.18, 0.093), (329.63, 0.061), (493.88, 0.117),
    };

    private uint _device;
    private readonly Func<double> _level, _music;
    private readonly object _lock = new();
    private Thread? _thread;
    private double _time, _blipPhase, _blipFrequency;
    private int _blipRemaining, _blipLength;
    private double _blipLevel;
    private volatile bool _gamePlaying;

    public MenuAudio(Func<double> level, Func<double> music)
    {
        _level = level;
        _music = music;
    }

    /// While a game plays, the music stops (and the thread with it).
    public bool GamePlaying
    {
        get => _gamePlaying;
        set { _gamePlaying = value; MusicChanged(); }
    }

    private bool MusicOn => !_gamePlaying && _music() > 0;

    /// Starts the music after its level is raised from nothing (the thread stops by itself when silent).
    public void MusicChanged()
    {
        if (MusicOn) EnsureRunning();
    }

    public void Play(Cue cue)
    {
        var level = _level();
        if (level <= 0) return;
        var (frequency, milliseconds) = cue switch
        {
            Cue.move => (880.0, 35),
            Cue.confirm => (1320.0, 90),
            _ => (520.0, 70),
        };
        lock (_lock)
        {
            _blipFrequency = frequency;
            _blipLength = _blipRemaining = Math.Max(1, Rate * milliseconds / 1000);
            _blipPhase = 0;
            _blipLevel = level;
        }
        EnsureRunning();
    }

    private void EnsureRunning()
    {
        lock (_lock)
        {
            if (_device == 0) _device = Sdl.OpenOutput(Rate, 512);
            if (_device == 0 || _thread != null) return;
            _thread = new Thread(Feed) { IsBackground = true, Name = "Kestrel menu audio" };
            _thread.Start();
        }
    }

    private void Feed()
    {
        var samples = new short[Chunk * 2];
        while (true)
        {
            bool blip;
            lock (_lock) blip = _blipRemaining > 0;
            var music = MusicOn ? _music() : 0;
            if (!blip && music <= 0)
            {
                lock (_lock)
                {
                    if (_blipRemaining == 0) { _thread = null; return; }
                }
                continue;
            }
            // Keep about 40 ms queued: little enough that a blip is heard at once.
            if (Sdl.SDL_GetQueuedAudioSize(_device) > Chunk * 4 * 4) { Thread.Sleep(4); continue; }
            lock (_lock)
            {
                for (var i = 0; i < Chunk; i++)
                {
                    var sample = 0.0;
                    if (music > 0)
                    {
                        var chord = 0.0;
                        foreach (var (frequency, rate) in Voices)
                            chord += Math.Sin(2 * Math.PI * frequency * _time) * (0.5 + 0.5 * Math.Sin(2 * Math.PI * rate * _time));
                        sample += chord * 0.035 * music;
                    }
                    if (_blipRemaining > 0)
                    {
                        var envelope = (double)_blipRemaining / _blipLength;
                        sample += Math.Sin(_blipPhase) * envelope * envelope * 0.22 * _blipLevel;
                        _blipPhase += 2 * Math.PI * _blipFrequency / Rate;
                        _blipRemaining--;
                    }
                    _time += 1.0 / Rate;
                    samples[i * 2] = samples[i * 2 + 1] = (short)Math.Clamp(sample * 32767, short.MinValue, short.MaxValue);
                }
            }
            fixed (short* data = samples) Sdl.SDL_QueueAudio(_device, data, (uint)(samples.Length * 2));
        }
    }

    public static Cue? CueFor(PadCommand command) => command switch
    {
        PadCommand.up or PadCommand.down or PadCommand.left or PadCommand.right or PadCommand.previousTab or PadCommand.nextTab => Cue.move,
        PadCommand.confirm or PadCommand.menu or PadCommand.favorite or PadCommand.secondary => Cue.confirm,
        PadCommand.back => Cue.back,
        _ => null,
    };
}
