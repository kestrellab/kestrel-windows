namespace Kestrel.Controller;

/// Interface sounds, synthesised exactly as the iOS MenuAudio does: a sine blip with a squared fade, 0.22 loud.
/// Move 880 Hz for 35 ms, confirm 1320 Hz for 90 ms, back 520 Hz for 70 ms.
/// (The iOS menu music, off by default there, isn't ported yet.)
public sealed unsafe class MenuAudio
{
    public enum Cue { move, confirm, back }

    private const int Rate = 48000;
    private uint _device;
    private readonly Func<double> _level;

    public MenuAudio(Func<double> level) => _level = level;

    public void Play(Cue cue)
    {
        var level = _level();
        if (level <= 0) return;
        if (_device == 0) _device = Sdl.OpenOutput(Rate, 512);
        if (_device == 0) return;
        var (frequency, milliseconds) = cue switch
        {
            Cue.move => (880.0, 35),
            Cue.confirm => (1320.0, 90),
            _ => (520.0, 70),
        };
        var length = Math.Max(1, Rate * milliseconds / 1000);
        var samples = new short[length * 2];
        var phase = 0.0;
        for (var i = 0; i < length; i++)
        {
            var envelope = (double)(length - i) / length;
            var value = Math.Sin(phase) * envelope * envelope * 0.22 * level;
            phase += 2 * Math.PI * frequency / Rate;
            samples[i * 2] = samples[i * 2 + 1] = (short)Math.Clamp(value * 32767, short.MinValue, short.MaxValue);
        }
        Sdl.SDL_ClearQueuedAudio(_device);
        fixed (short* data = samples) Sdl.SDL_QueueAudio(_device, data, (uint)(samples.Length * 2));
    }

    public static Cue? CueFor(PadCommand command) => command switch
    {
        PadCommand.up or PadCommand.down or PadCommand.left or PadCommand.right or PadCommand.previousTab or PadCommand.nextTab => Cue.move,
        PadCommand.confirm or PadCommand.menu or PadCommand.favorite or PadCommand.secondary => Cue.confirm,
        PadCommand.back => Cue.back,
        _ => null,
    };
}
