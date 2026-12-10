using System.Runtime.InteropServices;
using System.Threading;

namespace Kestrel.Emulation;

/// Windows wakes sleeping threads on a 15.6 ms tick unless a program asks for a finer one, so a 1 ms sleep can last 15 ms.
/// That breaks frame pacing (a frame is 16.7 ms) and slows cores that wait in short sleeps (Play! takes 30 s instead of 5
/// to boot a game). While a game runs Kestrel asks for 1 ms, and keeps it when the window is covered or minimised
/// (Windows 11 drops the request for hidden windows otherwise).
internal static class TimerResolution
{
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint milliseconds);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint milliseconds);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottling info, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottling { public uint Version, ControlMask, StateMask; }

    private static int _users;

    public static void Acquire()
    {
        if (Interlocked.Increment(ref _users) != 1) return;
        try
        {
            // ProcessPowerThrottling (4): always honour the timer resolution (PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION).
            var info = new PowerThrottling { Version = 1, ControlMask = 0x4, StateMask = 0 };
            SetProcessInformation(GetCurrentProcess(), 4, ref info, Marshal.SizeOf<PowerThrottling>());
            timeBeginPeriod(1);
        }
        catch (Exception error) { Models.Log.Write("timer: " + error.Message); }
    }

    public static void Release()
    {
        if (Interlocked.Decrement(ref _users) != 0) return;
        try { timeEndPeriod(1); } catch { }
    }
}
