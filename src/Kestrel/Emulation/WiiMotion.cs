using System.Threading;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Wii Remote motion for Dolphin (iOS WiiPhoneMotion): a controller's gyro (through SDL) or a DSU server gives
/// tilt, shake and swing through the libretro sensor interface, and aims the pointer by pointing.
///
/// Everything is in the Wii Remote's frame, as Dolphin's libretro input reads it: +X left, +Y back (toward the
/// player), +Z up; acceleration in g with gravity (flat and still reads +1 on Z), rotation in rad/s by the
/// right-hand rule. Off (no sensor reads, no socket, no work per frame) unless the running Wii game has it on.
public static class WiiMotion
{
    /// Which source feeds the running game; none when motion is off or the game isn't a Wii game.
    public static GamePreferences.MotionSource Source { get; private set; } = GamePreferences.MotionSource.off;
    public static bool Enabled => Source != GamePreferences.MotionSource.off;
    /// The Wii Remote (libretro port, 0 to 3) that gets the motion and aiming: GamePreferences.MotionPlayer - 1. That
    /// player's controller (or phone) gives the gyro.
    public static int Player { get; private set; }
    /// A Wii game is running: Dolphin is given the sensor interface (it answers "no sensors" while motion is off),
    /// so motion can be turned on from the pause card. No other core is offered it.
    public static bool Offered { get; private set; }
    /// A 3DS game: the console's own tilt (Texel 1.0.6's HandheldMotion). Azahar asks for both sensors once as the game
    /// loads, so the request is always granted; while motion is off it reads a console lying still.
    public static bool Handheld { get; private set; }
    /// Samples are arriving from the source.
    public static bool Receiving => Enabled && Stopwatch.GetTimestamp() - Volatile.Read(ref _lastSampleTicks) < Stopwatch.Frequency / 2;

    private static readonly object Lock = new();
    private static readonly float[] Accel = { 0, 0, 1 };
    private static readonly float[] Gyro = new float[3];
    private static long _lastSampleTicks;
    private static bool _accelRequested, _gyroRequested;

    // Aim: yaw and pitch from the reference orientation, in radians.
    private static bool _aim;
    private static double _yaw, _pitch, _smoothX, _smoothY, _yawRange, _pitchRange;
    private static bool _invert;
    private static volatile int _aimPacked = unchecked((int)0x80008000);

    /// Aiming when motion is on, aiming is on and samples are arriving.
    public static bool AimActive => _aim && Stopwatch.GetTimestamp() - Volatile.Read(ref _lastSampleTicks) < Stopwatch.Frequency / 2;
    private static readonly long[] PointedTicks = new long[4];
    private static readonly int[] Pointed = new int[4];

    /// A spot the Kestrel Lab iPhone app worked out itself (phone pads' "aim"): 0 to 1 across the picture from its
    /// top left. It points that phone's own player's Wii Remote (port 0 to 3) for 2 seconds after each one.
    public static void Point(int port, double x, double y)
    {
        if (!Offered || port is < 0 or > 3) return;
        var px = (short)Math.Round(Math.Clamp(x * 2 - 1, -1, 1) * 0x7FFF);
        var py = (short)Math.Round(Math.Clamp(y * 2 - 1, -1, 1) * 0x7FFF);
        Volatile.Write(ref Pointed[port], (px << 16) | (ushort)py);
        Volatile.Write(ref PointedTicks[port], Stopwatch.GetTimestamp());
    }

    /// Where this port's Wii Remote points by its phone, or by the motion source if it's the motion player's. False when
    /// neither aims it.
    public static bool TryAim(uint port, out short x, out short y)
    {
        x = y = 0;
        if (!Offered || port > 3) return false;
        int packed;
        if (Stopwatch.GetTimestamp() - Volatile.Read(ref PointedTicks[port]) < Stopwatch.Frequency * 2) packed = Volatile.Read(ref Pointed[port]);
        else if (port == Player && AimActive) packed = _aimPacked;
        else return false;
        x = (short)(packed >> 16);
        y = (short)packed;
        return true;
    }

    /// Set before the core starts (Dolphin asks for sensors on its first frame) and when the player changes it.
    public static void Configure(Game? game, GamePreferences? prefs)
    {
        var handheld = game?.System == GameSystem.n3ds;
        var source = (game?.System == GameSystem.wii || handheld) && prefs != null ? prefs.Motion : GamePreferences.MotionSource.off;
        lock (Lock)
        {
            Offered = game?.System == GameSystem.wii || handheld;
            Handheld = handheld;
            if (game?.System != GameSystem.wii) Array.Clear(PointedTicks);
            Source = source;
            // The 3DS has one player, holding the console.
            Player = handheld ? 0 : Math.Clamp((prefs?.MotionPlayer ?? 1) - 1, 0, 3);
            _aim = !handheld && source != GamePreferences.MotionSource.off && prefs!.AimWithMotion;
            var sensitivity = Math.Clamp(prefs?.MotionSensitivity ?? 1, 0.25, 4);
            _yawRange = 25 * Math.PI / 180 / sensitivity;
            _pitchRange = 15 * Math.PI / 180 / sensitivity;
            _invert = prefs?.MotionInvert ?? false;
            if (source == GamePreferences.MotionSource.off) { _accelRequested = _gyroRequested = false; Clear(); }
        }
        DsuClient.Run(source == GamePreferences.MotionSource.dsu);
    }

    private static void Clear()
    {
        Accel[0] = Accel[1] = 0; Accel[2] = 1;
        Gyro[0] = Gyro[1] = Gyro[2] = 0;
        _yaw = _pitch = _smoothX = _smoothY = 0;
        _aimPacked = unchecked((int)0x80008000);
        Volatile.Write(ref _lastSampleTicks, 0);
    }

    /// The direction the player points now becomes the middle of the screen.
    public static void Recenter()
    {
        lock (Lock) { _yaw = _pitch = _smoothX = _smoothY = 0; Publish(); }
    }

    /// The SDL thread wants the controller's sensors only while this is true.
    public static bool WantsControllerGyro => Source == GamePreferences.MotionSource.gyro;

    /// One sample in the remote's frame: acceleration in g, rotation in rad/s, over dt seconds since the last.
    public static void Feed(float ax, float ay, float az, float gx, float gy, float gz, double dt)
    {
        lock (Lock)
        {
            if (!Enabled) return;
            Accel[0] = ax; Accel[1] = ay; Accel[2] = az;
            Gyro[0] = gx; Gyro[1] = gy; Gyro[2] = gz;
            Volatile.Write(ref _lastSampleTicks, Stopwatch.GetTimestamp());
            if (!_aim || dt is <= 0 or > 0.1) return;
            // A small dead zone keeps a controller resting on a table from drifting the pointer.
            const double still = 0.02;
            var yawRate = Math.Abs(gz) < still ? 0 : gz;          // + swings the nose left
            var pitchRate = Math.Abs(gx) < still ? 0 : -gx;       // + raises the nose
            // Held past an edge, the angle stops there, so coming back moves the pointer at once.
            _yaw = Math.Clamp(_yaw + yawRate * dt, -_yawRange * 1.15, _yawRange * 1.15);
            _pitch = Math.Clamp(_pitch + pitchRate * dt, -_pitchRange * 1.15, _pitchRange * 1.15);
            var x = -_yaw / _yawRange;
            var y = (_invert ? 1 : -1) * _pitch / _pitchRange;
            _smoothX += (x - _smoothX) * 0.5;
            _smoothY += (y - _smoothY) * 0.5;
            Publish();
        }
    }

    private static void Publish()
    {
        var x = (short)Math.Round(Math.Clamp(_smoothX, -1, 1) * 0x7FFF);
        var y = (short)Math.Round(Math.Clamp(_smoothY, -1, 1) * 0x7FFF);
        _aimPacked = (x << 16) | (ushort)y;
    }

    // MARK: libretro sensor interface (RETRO_ENVIRONMENT_GET_SENSOR_INTERFACE)

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct SensorInterface
    {
        public delegate* unmanaged[Cdecl]<uint, uint, uint, byte> SetSensorState;
        public delegate* unmanaged[Cdecl]<uint, uint, float> GetSensorInput;
    }

    public static unsafe SensorInterface Interface => new()
    {
        SetSensorState = &SetSensorState,
        GetSensorInput = &GetSensorInput,
    };

    // Actions: accelerometer enable 0, disable 1; gyroscope enable 2, disable 3.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte SetSensorState(uint port, uint action, uint rate)
    {
        if (port != Player || action > 3) return 0;
        lock (Lock)
        {
            if (!Enabled && !Handheld) return 0;
            var on = action % 2 == 0;
            if (action < 2) _accelRequested = on; else _gyroRequested = on;
            return 1;
        }
    }

    // Ids: accelerometer X, Y, Z 0-2; gyroscope X, Y, Z 3-5.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static float GetSensorInput(uint port, uint id)
    {
        if (port != Player || id > 5) return 0;
        lock (Lock)
        {
            if (Handheld)
            {
                // The 3DS's axes (x left, y out of the lower screen, z toward the hinge), acceleration as gravity
                // (Azahar's Android and Texel's mapping). From the remote's frame that is the acceleration turned
                // round and the rotation as it is: a controller held flat is a 3DS held upright in front of you.
                if (!Enabled || !Receiving) return id == 1 ? -1 : 0;
                if (id < 3) return _accelRequested ? -Accel[id] : 0;
                return _gyroRequested ? Gyro[id - 3] : 0;
            }
            if (!Enabled) return id == 2 ? 1 : 0;
            if (id < 3) return _accelRequested ? Accel[id] : 0;
            return _gyroRequested ? Gyro[id - 3] : 0;
        }
    }
}
