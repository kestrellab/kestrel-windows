using System.Threading;

namespace Kestrel.Emulation;

/// Player 1's light gun in arcade gun games (iOS GameInput's light gun): the mouse aims at the picture, the left button
/// is the trigger, and the right button (or a shot off the picture) reloads. Read by LibretroCore.InputState as libretro's
/// RETRO_DEVICE_LIGHTGUN, only while the running game uses a gun (LibretroCore.UsesLightgun).
public static class LightGun
{
    /// Where the gun points, in libretro's light gun range (-32767..32767 across the picture). Set on the UI thread.
    private static volatile short _x, _y;
    /// The left button is held: the trigger is pulled.
    private static volatile bool _held;
    /// Frames the trigger (or reload) stays pulled after a click, so a click shorter than a frame still fires once.
    private static int _shotFrames, _reloadFrames;
    /// What the core reads this frame, refreshed by Poll.
    private static volatile bool _trigger, _reload;

    /// `x` and `y` are -1..1 across the game picture. `trigger` true pulls it, false lets go, null keeps it as it is.
    public static void Aim(double x, double y, bool? trigger)
    {
        _x = (short)Math.Round(Math.Clamp(x, -1, 1) * 0x7FFF);
        _y = (short)Math.Round(Math.Clamp(y, -1, 1) * 0x7FFF);
        if (trigger is not bool pulled) return;
        if (pulled && !_held) Interlocked.Exchange(ref _shotFrames, 4);
        _held = pulled;
    }

    public static void Release() => _held = false;

    /// A shot off the picture, which reloads in light-gun games.
    public static void Reload() => Interlocked.Exchange(ref _reloadFrames, 4);

    /// Forgets everything (a new game).
    public static void Reset()
    {
        _held = _trigger = _reload = false;
        _shotFrames = _reloadFrames = 0;
        _x = _y = 0;
    }

    /// Once a frame, on the emulation thread (LibretroCore.Run).
    internal static void Poll()
    {
        _trigger = _held || Volatile.Read(ref _shotFrames) > 0;
        if (Volatile.Read(ref _shotFrames) > 0) Interlocked.Decrement(ref _shotFrames);
        _reload = Volatile.Read(ref _reloadFrames) > 0;
        if (Volatile.Read(ref _reloadFrames) > 0) Interlocked.Decrement(ref _reloadFrames);
    }

    /// One value of the libretro light gun device.
    internal static short Value(uint id) => id switch
    {
        13 => _x,                                   // RETRO_DEVICE_ID_LIGHTGUN_SCREEN_X
        14 => _y,                                   // RETRO_DEVICE_ID_LIGHTGUN_SCREEN_Y
        2 => _trigger && !_reload ? (short)1 : (short)0,   // TRIGGER
        16 => _reload ? (short)1 : (short)0,        // RELOAD: the core fires at the off-picture corner
        _ => 0,
    };
}
