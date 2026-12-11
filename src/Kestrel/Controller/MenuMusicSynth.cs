namespace Kestrel.Controller;

/// The built-in menu music, ported from the iPhone's MenuMusicSynth.swift note for note. Every track is made by the app
/// itself: nothing is recorded or downloaded. Glass is the original chord, played live by MenuAudio; the others are
/// written out once, when chosen, as a loop of whole bars whose note tails wrap round to the start, so it has no seam.
public enum MenuTrack { glass, deep, warm, arcade, lofi, ambient, synthwave }

public static class MenuTracks
{
    public static string Title(this MenuTrack track) => track switch
    {
        MenuTrack.glass => "Glass",
        MenuTrack.deep => "Deep",
        MenuTrack.warm => "Warm",
        MenuTrack.arcade => "Arcade",
        MenuTrack.lofi => "Lo-fi",
        MenuTrack.ambient => "Ambient",
        _ => "Synthwave",
    };

    public static string Summary(this MenuTrack track) => track switch
    {
        MenuTrack.glass => "A bright open chord that slowly breathes.",
        MenuTrack.deep => "A low, dark drone with a slow tide underneath.",
        MenuTrack.warm => "Soft electric piano chords, unhurried.",
        MenuTrack.arcade => "Chiptune arpeggios and a square-wave tune.",
        MenuTrack.lofi => "Dusty piano chords, lazy drums and vinyl crackle.",
        MenuTrack.ambient => "Starlit bells drifting over a quiet pad.",
        _ => "Neon pads, a pulsing bass and gated drums.",
    };
}

public static class MenuMusicSynth
{
    public const double SampleRate = 44_100.0;
    public static readonly int MaxFrames = (int)(SampleRate * 32);

    /// The loop for a track (mono, 44.1 kHz), or null for Glass (played live). Slow: call off the UI thread.
    public static float[]? Render(MenuTrack track)
    {
        Loop loop;
        switch (track)
        {
            case MenuTrack.deep: loop = Deep(); break;
            case MenuTrack.warm: loop = Warm(); break;
            case MenuTrack.arcade: loop = Arcade(); break;
            case MenuTrack.lofi: loop = Lofi(); break;
            case MenuTrack.ambient: loop = Ambient(); break;
            case MenuTrack.synthwave: loop = Synthwave(); break;
            default: return null;
        }
        loop.Normalise();
        return Array.ConvertAll(loop.Samples, value => (float)value);
    }

    // MARK: Building blocks

    /// A loop being written. Notes are added at a time and wrap past the end back to the start.
    private sealed class Loop
    {
        public readonly double Length;
        public double[] Samples;

        public Loop(double seconds)
        {
            Length = seconds;
            Samples = new double[Math.Min((int)Math.Round(seconds * SampleRate), MaxFrames)];
        }

        public int Count => Samples.Length;

        /// Adds `duration` seconds of `voice(t)` (t from the note's start) starting at `start`, wrapping round.
        public void Add(double start, double duration, double gain, Func<double, double> voice)
        {
            var n = Count;
            if (n == 0) return;
            var first = (int)Math.Round(start * SampleRate);
            var frames = (int)(duration * SampleRate);
            for (var i = 0; i < frames; i++)
            {
                var t = i / SampleRate;
                var index = ((first + i) % n + n) % n;
                Samples[index] += voice(t) * gain;
            }
        }

        /// A one-pole low-pass over the loop. It runs over the end first so the start continues from it.
        public void LowPass(double cutoff)
        {
            var k = 1 - Math.Exp(-2 * Math.PI * cutoff / SampleRate);
            var state = 0.0;
            var n = Count;
            var warm = Math.Min(n, 4410);
            for (var i = n - warm; i < n; i++) state += (Samples[i] - state) * k;
            for (var i = 0; i < n; i++)
            {
                state += (Samples[i] - state) * k;
                Samples[i] = state;
            }
        }

        /// A feedback echo that wraps round the loop (three passes let the repeats settle).
        public void Echo(double delay, double feedback, double mix)
        {
            var n = Count;
            var d = (int)(delay * SampleRate);
            if (n <= d || d <= 0) return;
            var dry = (double[])Samples.Clone();
            var wet = new double[n];
            for (var pass = 0; pass < 3; pass++)
                for (var i = 0; i < n; i++)
                {
                    var back = (i - d + n) % n;
                    wet[i] = (dry[back] + wet[back]) * feedback;
                }
            for (var i = 0; i < n; i++) Samples[i] = dry[i] + wet[i] * mix;
        }

        /// Scales to a steady loudness without letting peaks clip.
        public void Normalise()
        {
            double peak = 0, power = 0;
            foreach (var value in Samples)
            {
                peak = Math.Max(peak, Math.Abs(value));
                power += value * value;
            }
            if (peak <= 0 || Samples.Length == 0) return;
            var rms = Math.Sqrt(power / Samples.Length);
            var scale = Math.Min(0.045 / Math.Max(rms, 1e-9), 0.4 / peak);
            for (var i = 0; i < Samples.Length; i++) Samples[i] *= scale;
        }
    }

    /// A repeatable noise source (the same sequence as the iPhone's).
    private sealed class Noise
    {
        private uint _state;
        public Noise(uint state) => _state = state;
        public double Next()
        {
            _state = unchecked(_state * 1_664_525u + 1_013_904_223u);
            return (double)(_state >> 8) / (1 << 23) - 1;
        }
    }

    private static double Hz(int midi) => 440 * Math.Pow(2, (midi - 69) / 12.0);
    private static double Frac(double x) => x - Math.Floor(x);
    private static double Sine(double f, double t) => Math.Sin(2 * Math.PI * f * t);
    private static double Square(double f, double t, double duty = 0.5) => Frac(f * t) < duty ? 1 : -1;
    private static double Triangle(double f, double t) => 4 * Math.Abs(Frac(f * t) - 0.5) - 1;
    private static double Saw(double f, double t) => 2 * Frac(f * t) - 1;

    /// A note envelope: a short rise, an exponential fall, and a fade after `hold` seconds.
    private static double Envelope(double t, double attack = 0.005, double decay = 0, double hold = 0, double release = 0.08)
    {
        var rise = attack > 0 ? Math.Min(1, t / attack) : 1;
        var fall = decay > 0 ? Math.Exp(-t * decay) : 1;
        var fade = t <= hold ? 1 : Math.Max(0, 1 - (t - hold) / release);
        return rise * fall * fade;
    }

    /// Rounds a frequency to a whole number of cycles over the loop, so a held tone meets itself at the seam.
    private static double Looped(double f, double seconds) => Math.Round(f * seconds) / seconds;

    // MARK: Drums

    private static void AddKick(Loop loop, double time, double gain = 1) =>
        loop.Add(time, 0.35, gain, t =>
        {
            // The pitch drops from 120 Hz to 45 Hz; the phase is its integral.
            var phase = 45 * t + 75.0 / 18 * (1 - Math.Exp(-18 * t));
            return Math.Sin(2 * Math.PI * phase) * Math.Exp(-t * 9);
        });

    private static void AddSnare(Loop loop, double time, Noise noise, double gain = 1, double decay = 18, double tone = 190) =>
        loop.Add(time, 0.3, gain, t => noise.Next() * Math.Exp(-t * decay) * 0.8 + Sine(tone, t) * Math.Exp(-t * 30) * 0.5);

    private static void AddHat(Loop loop, double time, Noise noise, double gain = 1, double decay = 60)
    {
        var last = 0.0;
        loop.Add(time, 0.08, gain, t =>
        {
            var x = noise.Next();
            // A difference of neighbouring noise samples: the bright part only.
            var bright = x - last;
            last = x;
            return bright * Math.Exp(-t * decay) * 0.5;
        });
    }

    // MARK: Tracks

    /// Low D minor drone, held tones whose swells repeat a whole number of times per loop, and a slow tide of noise.
    private static Loop Deep()
    {
        const double seconds = 32.0;
        var loop = new Loop(seconds);
        (int midi, double gain, double swells)[] voices = { (38, 1.0, 1), (45, 0.7, 2), (50, 0.55, 3), (53, 0.35, 4), (57, 0.25, 5), (62, 0.12, 7) };
        foreach (var voice in voices)
        {
            var f = Looped(Hz(voice.midi), seconds);
            var beat = Looped(Hz(voice.midi) + 0.25, seconds);
            loop.Add(0, seconds, voice.gain, t =>
            {
                var swell = 0.55 - 0.45 * Math.Cos(2 * Math.PI * voice.swells * t / seconds);
                return (Sine(f, t) + 0.5 * Sine(beat, t)) * swell;
            });
        }
        var noise = new Noise(7);
        var smooth = 0.0;
        loop.Add(0, seconds, 0.9, t =>
        {
            smooth += (noise.Next() - smooth) * 0.01;
            var tide = 0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 8);
            return smooth * tide;
        });
        return loop;
    }

    /// Electric piano: a sine with a bell-like second harmonic and a gentle tremolo.
    private static double Epiano(double f, double t, double decay)
    {
        var body = Sine(f, t) * Math.Exp(-t * decay);
        var tine = 0.25 * Sine(2 * f, t) * Math.Exp(-t * decay * 2.5);
        var tremolo = 1 + 0.08 * Math.Sin(2 * Math.PI * 4.5 * t);
        return (body + tine) * tremolo;
    }

    /// Fmaj7, Em7, Dm7, Cmaj7 at 72 bpm, two bars each, with a soft bass.
    private static Loop Warm()
    {
        var beat = 60.0 / 72;
        var bar = beat * 4;
        var loop = new Loop(bar * 8);
        int[][] chords = { new[] { 53, 57, 60, 64 }, new[] { 52, 55, 59, 62 }, new[] { 50, 53, 57, 60 }, new[] { 48, 52, 55, 59 } };
        for (var index = 0; index < chords.Length; index++)
        {
            var chord = chords[index];
            var start = index * bar * 2;
            (double time, double length, double gain)[] hits = { (0, beat * 2.5, 1), (beat * 2.5, beat * 1.5, 0.55), (bar, beat * 2.5, 0.85), (bar + beat * 2.5, beat * 1.5, 0.5) };
            foreach (var hit in hits)
                for (var voice = 0; voice < chord.Length; voice++)
                {
                    var f = Hz(chord[voice]);
                    var at = start + hit.time + voice * 0.012;
                    loop.Add(at, hit.length + 0.4, hit.gain * 0.5, t => Epiano(f, t, 1.1) * Envelope(t, attack: 0.004, hold: hit.length, release: 0.4));
                }
            var bass = Hz(chord[0] - 12);
            for (var half = 0; half < 2; half++)
                loop.Add(start + half * bar, bar, 0.6, t => Sine(bass, t) * Envelope(t, attack: 0.01, decay: 0.7, hold: bar - 0.2, release: 0.2));
        }
        loop.LowPass(5000);
        return loop;
    }

    /// A minor chiptune at 150 bpm: square-wave arpeggios, a square lead, a triangle bass and noise drums.
    private static Loop Arcade()
    {
        var beat = 60.0 / 150;
        var bar = beat * 4;
        var eighth = beat / 2;
        var sixteenth = beat / 4;
        var loop = new Loop(bar * 16);
        int[][] chords = { new[] { 57, 60, 64 }, new[] { 53, 57, 60 }, new[] { 48, 52, 55 }, new[] { 55, 59, 62 } };
        // Two bars of eighths per chord (0 is a rest, -1 holds the note before).
        int[][] tune =
        {
            new[] { 69, -1, 72, -1, 76, -1, 74, 72, 71, -1, 69, -1, -1, -1, 64, -1 },
            new[] { 65, -1, 69, -1, 72, -1, 69, 72, 74, -1, 72, -1, -1, -1, 0, 0 },
            new[] { 67, -1, 72, -1, 76, -1, 79, -1, 77, 76, 74, -1, 72, -1, -1, -1 },
            new[] { 71, -1, 74, -1, 79, -1, 77, 76, 74, -1, -1, -1, 71, -1, 74, -1 },
            new[] { 76, -1, 74, 72, 76, -1, 81, -1, 79, -1, 76, -1, -1, -1, 72, 74 },
            new[] { 77, -1, 76, 74, 72, -1, 69, -1, 72, -1, -1, -1, 0, 0, 0, 0 },
            new[] { 76, -1, 79, -1, 84, -1, 83, 81, 79, -1, 76, -1, 72, -1, 76, -1 },
            new[] { 74, -1, -1, -1, 71, -1, 74, -1, 79, -1, -1, -1, 0, 0, 0, 0 },
        };
        var noise = new Noise(99);
        int[] order = { 0, 1, 2, 1 };
        for (var section = 0; section < 8; section++)
        {
            var chord = chords[section % 4];
            var start = section * bar * 2;
            for (var step = 0; step < 32; step++)
            {
                var f = Hz(chord[order[step % 4]] + 12 + (step % 8 >= 4 ? 12 : 0));
                loop.Add(start + step * sixteenth, sixteenth, 0.16, t => Square(f, t, 0.25) * Envelope(t, attack: 0.002, decay: 9, hold: sixteenth - 0.01, release: 0.01));
            }
            var phrase = tune[section];
            var at = 0;
            while (at < phrase.Length)
            {
                var midi = phrase[at];
                var length = 1;
                while (at + length < phrase.Length && phrase[at + length] == -1) length++;
                if (midi > 0)
                {
                    var f = Hz(midi);
                    var hold = length * eighth - 0.02;
                    loop.Add(start + at * eighth, hold + 0.03, 0.22, t =>
                    {
                        var wobble = t > 0.15 ? 1 + 0.006 * Math.Sin(2 * Math.PI * 6 * t) : 1;
                        return Square(f * wobble, t) * Envelope(t, attack: 0.003, decay: 1.2, hold: hold, release: 0.03);
                    });
                }
                at += length;
            }
            for (var step = 0; step < 16; step++)
            {
                var f = Hz(chord[0] - 24 + (step % 2 == 1 ? 12 : 0));
                loop.Add(start + step * eighth, eighth, 0.5, t => Triangle(f, t) * Envelope(t, attack: 0.002, hold: eighth - 0.03, release: 0.03));
            }
            for (var beatIndex = 0; beatIndex < 8; beatIndex++)
            {
                var time = start + beatIndex * beat;
                if (beatIndex % 2 == 0) AddKick(loop, time, 0.7); else AddSnare(loop, time, noise, 0.35, decay: 25);
                AddHat(loop, time + eighth, noise, 0.35);
            }
        }
        return loop;
    }

    /// Dm9, G13, Cmaj9, Am9 at 78 bpm: a worn piano, swung lazy drums and vinyl crackle, all darkened.
    private static Loop Lofi()
    {
        var beat = 60.0 / 78;
        var bar = beat * 4;
        var loop = new Loop(bar * 8);
        int[][] chords = { new[] { 50, 53, 57, 60, 64 }, new[] { 43, 53, 57, 59, 64 }, new[] { 48, 52, 55, 59, 62 }, new[] { 45, 52, 55, 60, 59 } };
        var noise = new Noise(2024);
        var swing = beat * 0.58;
        for (var barIndex = 0; barIndex < 8; barIndex++)
        {
            var chord = chords[barIndex % 4];
            var start = barIndex * bar;
            for (var voice = 0; voice < chord.Length; voice++)
            {
                var f = Hz(chord[voice]);
                var at = start + voice * 0.018;
                loop.Add(at, bar + 0.6, 0.32, t =>
                {
                    var drift = 1 + 0.004 * Math.Sin(2 * Math.PI * 0.6 * t);
                    return Epiano(f * drift, t, 0.55) * Envelope(t, attack: 0.01, hold: bar - 0.1, release: 0.6);
                });
                if (voice > 0)
                    loop.Add(at + beat * 2 + swing, beat * 1.2, 0.14, t => Epiano(f, t, 1.4) * Envelope(t, hold: beat, release: 0.3));
            }
            var bass = Hz(chord[0] - 12);
            loop.Add(start, beat * 2.4, 0.55, t => Sine(bass, t) * Envelope(t, attack: 0.01, decay: 0.5, hold: beat * 2, release: 0.3));
            loop.Add(start + beat * 2 + swing, beat * 1.3, 0.45, t => Sine(bass, t) * Envelope(t, attack: 0.01, decay: 0.8, hold: beat, release: 0.25));
            AddKick(loop, start, 0.8);
            AddKick(loop, start + beat + swing, 0.55);
            AddSnare(loop, start + beat, noise, 0.3, decay: 14, tone: 170);
            AddSnare(loop, start + beat * 3, noise, 0.3, decay: 14, tone: 170);
            for (var beatIndex = 0; beatIndex < 4; beatIndex++)
            {
                var time = start + beatIndex * beat;
                AddHat(loop, time, noise, 0.22, decay: 70);
                AddHat(loop, time + swing, noise, 0.14, decay: 80);
            }
        }
        var crackle = new Noise(31337);
        loop.Add(0, loop.Length, 0.02, _ => crackle.Next());
        var pops = new Noise(4242);
        for (var i = 0; i < 60; i++)
        {
            var time = (pops.Next() + 1) / 2 * loop.Length;
            var size = 0.05 + 0.1 * (pops.Next() + 1) / 2;
            var click = new Noise(unchecked((uint)(int)(time * 1000)));
            loop.Add(time, 0.004, size, t => click.Next() * Math.Exp(-t * 900));
        }
        loop.LowPass(2800);
        return loop;
    }

    /// A Cmaj9 pad that swells and fades, with FM bells on a pentatonic scale scattered over it, and an echo.
    private static Loop Ambient()
    {
        const double seconds = 24.0;
        var loop = new Loop(seconds);
        (int midi, double swells)[] pad = { (48, 1), (55, 2), (62, 3), (64, 2), (71, 3), (74, 4) };
        foreach (var voice in pad)
        {
            var f = Looped(Hz(voice.midi), seconds);
            var detuned = Looped(Hz(voice.midi) * 1.003, seconds);
            loop.Add(0, seconds, 0.35, t =>
            {
                var swell = 0.5 - 0.5 * Math.Cos(2 * Math.PI * voice.swells * t / seconds);
                return (Sine(f, t) + Sine(detuned, t)) * swell;
            });
        }
        int[] scale = { 72, 74, 76, 79, 81, 84, 86, 88 };
        var dice = new Noise(555);
        var time = 0.4;
        while (time < seconds)
        {
            var f = Hz(scale[(int)((dice.Next() + 1) / 2 * scale.Length) % scale.Length]);
            var gain = 0.18 + 0.12 * (dice.Next() + 1) / 2;
            loop.Add(time, 3.5, gain, t =>
            {
                var env = Math.Exp(-t * 1.3);
                var modulator = Sine(f * 3.5, t) * 2.2 * env;
                return Math.Sin(2 * Math.PI * f * t + modulator) * env * Math.Min(1, t / 0.003);
            });
            time += 0.9 + 1.6 * (dice.Next() + 1) / 2;
        }
        loop.Echo(0.48, 0.42, 0.45);
        loop.LowPass(7000);
        return loop;
    }

    /// Am, F, C, G at 100 bpm: detuned saw pads, a sixteenth arpeggio, a pulsing octave bass and gated drums.
    private static Loop Synthwave()
    {
        var beat = 60.0 / 100;
        var bar = beat * 4;
        var eighth = beat / 2;
        var sixteenth = beat / 4;
        var loop = new Loop(bar * 8);
        int[][] chords = { new[] { 57, 60, 64 }, new[] { 53, 57, 60 }, new[] { 48, 52, 55 }, new[] { 55, 59, 62 } };
        var noise = new Noise(1984);
        int[] order = { 0, 1, 2, 1, 2, 0, 1, 2 };
        for (var barIndex = 0; barIndex < 8; barIndex++)
        {
            var chord = chords[barIndex % 4];
            var start = barIndex * bar;
            foreach (var midi in chord)
            {
                var f = Hz(midi);
                var smooth = 0.0;
                loop.Add(start, bar + 0.5, 0.16, t =>
                {
                    var raw = Saw(f * 0.997, t) + Saw(f, t) + Saw(f * 1.004, t);
                    smooth += (raw - smooth) * 0.06;
                    return smooth * Envelope(t, attack: 0.25, hold: bar, release: 0.5);
                });
            }
            for (var step = 0; step < 16; step++)
            {
                var f = Hz(chord[order[step % 8]] + 12);
                var smooth = 0.0;
                loop.Add(start + step * sixteenth, sixteenth * 1.5, 0.2, t =>
                {
                    smooth += (Square(f, t, 0.4) - smooth) * 0.25;
                    return smooth * Envelope(t, attack: 0.002, decay: 14, hold: sixteenth, release: 0.04);
                });
            }
            for (var step = 0; step < 8; step++)
            {
                var f = Hz(chord[0] - 24 + (step % 2 == 1 ? 12 : 0));
                var smooth = 0.0;
                loop.Add(start + step * eighth, eighth, 0.45, t =>
                {
                    smooth += (Saw(f, t) - smooth) * 0.08;
                    return smooth * Envelope(t, attack: 0.003, decay: 3, hold: eighth - 0.03, release: 0.03);
                });
            }
            AddKick(loop, start, 0.9);
            AddKick(loop, start + beat * 2, 0.9);
            AddSnare(loop, start + beat, noise, 0.35, decay: 7, tone: 200);
            AddSnare(loop, start + beat * 3, noise, 0.35, decay: 7, tone: 200);
            for (var step = 0; step < 8; step++)
                AddHat(loop, start + step * eighth, noise, step % 2 == 1 ? 0.3 : 0.18);
        }
        loop.Echo(beat * 0.75, 0.3, 0.25);
        loop.LowPass(9000);
        return loop;
    }
}
