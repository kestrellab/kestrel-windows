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
    /// The chosen track's loop (44.1 kHz mono, read at 48 kHz), or null for Glass, the live chord.
    private float[]? _loop;
    private double _loopAt;
    private int _trackGeneration;
    /// The player's own song (48 kHz stereo) when one is chosen, its place, and the frame it goes back to from its end.
    private short[]? _song;
    private int _songAt, _songFrom;

    /// The MenuTrack setting: one of Kestrel Lab's tracks by name, or one of the player's songs (UserMusic).
    public void SetTrack(string choice)
    {
        if (UserMusic.Find(choice) is not UserSong song)
        {
            SetTrack(Enum.TryParse<MenuTrack>(choice, out var track) ? track : MenuTrack.glass);
            return;
        }
        var generation = Interlocked.Increment(ref _trackGeneration);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var (samples, from) = UserMusic.Load(song);
                lock (_lock)
                {
                    if (generation != _trackGeneration) return;
                    (_song, _songAt, _songFrom, _loop) = (samples, 0, from, null);
                }
                MusicChanged();
            }
            catch (Exception error) { Models.Log.Write($"menu music: {song.Name}: {error.Message}"); }
        });
    }

    /// Settings › Display › Menu music: changes the track. A loop is written on a worker thread (a second or two), the
    /// live chord carrying on until it's ready.
    public void SetTrack(MenuTrack track)
    {
        var generation = Interlocked.Increment(ref _trackGeneration);
        if (track == MenuTrack.glass) { lock (_lock) { _loop = null; _song = null; } return; }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var loop = MenuMusicSynth.Render(track);
            lock (_lock)
            {
                if (generation != _trackGeneration) return;
                _loop = loop;
                _song = null;
                _loopAt = 0;
            }
            MusicChanged();
        });
    }

    public MenuAudio(Func<double> level, Func<double> music)
    {
        _level = level;
        _music = music;
    }

    /// While a game plays, the music stops (and the thread with it).
    public bool GamePlaying
    {
        get => _gamePlaying;
        set { _gamePlaying = value; if (value) StopPreview(); MusicChanged(); }
    }

    private bool MusicOn => !_gamePlaying && (_music() > 0 || _preview != null);

    // MARK: Preview (iOS MenuAudio.togglePreview)

    /// The song being previewed (its first 20 seconds, 48 kHz stereo) and where it is; the menu music is quiet
    /// meanwhile. It plays at the music level, or half when the music is off, so a song can be heard before it's chosen.
    private short[]? _preview;
    private int _previewAt, _previewGeneration;
    private const int PreviewSeconds = 20;

    /// The player's song being previewed, if any.
    public Guid? Previewing { get; private set; }

    /// A preview started or ended (on any thread).
    public event Action? PreviewChanged;

    /// Plays the first 20 seconds of one of the player's songs; again stops it.
    public void TogglePreview(UserSong song)
    {
        if (Previewing == song.Id) { StopPreview(); return; }
        StopPreview();
        if (_gamePlaying) return;
        int generation;
        lock (_lock) { generation = ++_previewGeneration; Previewing = song.Id; }
        PreviewChanged?.Invoke();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var (samples, _) = UserMusic.Load(song);
                var length = Math.Min(samples.Length, UserMusic.Rate * 2 * PreviewSeconds);
                lock (_lock)
                {
                    if (generation != _previewGeneration) return;
                    _preview = samples[..length];
                    _previewAt = 0;
                }
                EnsureRunning();
            }
            catch (Exception error)
            {
                Models.Log.Write($"menu music: preview {song.Name}: {error.Message}");
                lock (_lock) { if (generation != _previewGeneration) return; }
                StopPreview();
            }
        });
    }

    public void StopPreview()
    {
        lock (_lock)
        {
            if (Previewing == null && _preview == null) return;
            _previewGeneration++;
            _preview = null;
            Previewing = null;
        }
        PreviewChanged?.Invoke();
    }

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
            bool blip, previewing, previewEnded = false;
            lock (_lock) { blip = _blipRemaining > 0; previewing = _preview != null; }
            var music = MusicOn ? previewing ? Math.Max(_music(), 0.5) : _music() : 0;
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
                    double left = 0, right = 0;
                    if (music > 0 && _preview is { } preview)
                    {
                        if (_previewAt * 2 + 1 >= preview.Length) { _preview = null; Previewing = null; _previewGeneration++; previewEnded = true; }
                        else
                        {
                            left = preview[_previewAt * 2] * music / 32768;
                            right = preview[_previewAt * 2 + 1] * music / 32768;
                            _previewAt++;
                        }
                    }
                    else if (music > 0 && _song is { Length: > 3 } song)
                    {
                        if (_songAt * 2 + 1 >= song.Length) _songAt = _songFrom;
                        left = song[_songAt * 2] * music / 32768;
                        right = song[_songAt * 2 + 1] * music / 32768;
                        _songAt++;
                    }
                    else if (music > 0 && _loop is { Length: > 1 } loop)
                    {
                        // The iPhone plays its loops at the music level as they are (normalised when written).
                        var index = (int)_loopAt;
                        var fraction = _loopAt - index;
                        var next = index + 1 < loop.Length ? index + 1 : 0;
                        sample += (loop[index] * (1 - fraction) + loop[next] * fraction) * music;
                        _loopAt += MenuMusicSynth.SampleRate / Rate;
                        if (_loopAt >= loop.Length) _loopAt -= loop.Length;
                    }
                    else if (music > 0)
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
                    samples[i * 2] = (short)Math.Clamp((sample + left) * 32767, short.MinValue, short.MaxValue);
                    samples[i * 2 + 1] = (short)Math.Clamp((sample + right) * 32767, short.MinValue, short.MaxValue);
                }
            }
            fixed (short* data = samples) Sdl.SDL_QueueAudio(_device, data, (uint)(samples.Length * 2));
            if (previewEnded) PreviewChanged?.Invoke();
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
