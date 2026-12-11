using System.Runtime.InteropServices;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// The display's vertical blank, for "Follow the display" pacing (PLAN B12): the game's thread waits for the monitor's
/// next refresh (D3DKMTWaitForVerticalBlankEvent, as browsers do) instead of the sound card, so each refresh shows
/// exactly one new frame and scrolling doesn't judder. Used only when the game's frame rate is within 2% of the
/// refresh rate, or of half or a third of it (60 fps on 120 or 180 Hz); otherwise the sound card keeps time as before.
public sealed class DisplayClock : IDisposable
{
    private uint _adapter;
    private uint _source;
    private IntPtr _monitor;
    private readonly double[] _intervals = new double[64];
    private int _intervalCount;
    private long _lastBlank;

    /// The monitor's measured refresh period in seconds (0 until a few refreshes have been timed).
    public double Period { get; private set; }
    public string Device { get; private set; } = "";

    private DisplayClock() { }

    /// The clock of the monitor showing the game window (the foreground window, when it is Kestrel Lab's), else the
    /// primary monitor. Null when Windows won't give the vertical blank (logged).
    public static DisplayClock? Open()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var clock = new DisplayClock();
            if (!clock.Attach(GameMonitor())) return null;
            // Time a few refreshes for the rate (Windows reports whole hertz; 59.94 Hz panels matter here).
            for (var i = 0; i < 12 && clock.Wait(); i++) { }
            if (clock.Period <= 0) { clock.Dispose(); return null; }
            return clock;
        }
        catch (Exception error)
        {
            Log.Write("pacing: " + error.Message);
            return null;
        }
    }

    private static IntPtr GameMonitor()
    {
        var window = GetForegroundWindow();
        if (window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 && process == Environment.ProcessId)
            return MonitorFromWindow(window, 2 /* nearest */);
        return MonitorFromWindow(IntPtr.Zero, 1 /* primary */);
    }

    private bool Attach(IntPtr monitor)
    {
        var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfoW(monitor, ref info)) return false;
        var dc = CreateDCW(null, info.Device, IntPtr.Zero, IntPtr.Zero);
        if (dc == IntPtr.Zero) return false;
        try
        {
            var open = new OpenAdapterFromHdc { Hdc = dc };
            var status = D3DKMTOpenAdapterFromHdc(ref open);
            if (status != 0) { Log.Write($"pacing: no vertical blank for {info.Device} (0x{status:X8})"); return false; }
            CloseAdapter();
            _adapter = open.Adapter;
            _source = open.VidPnSourceId;
            _monitor = monitor;
            Device = info.Device;
            _intervalCount = 0;
            _lastBlank = 0;
            return true;
        }
        finally { DeleteDC(dc); }
    }

    /// Moves to the monitor the game window is now on, if it moved (cheap; call every second or so).
    public void Follow()
    {
        var monitor = GameMonitor();
        if (monitor != IntPtr.Zero && monitor != _monitor) Attach(monitor);
    }

    /// Waits for the next refresh; false when the wait failed (the display went away: pace by sound instead).
    public bool Wait()
    {
        var wait = new WaitForVBlank { Adapter = _adapter, VidPnSourceId = _source };
        if (D3DKMTWaitForVerticalBlankEvent(ref wait) != 0) return false;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_lastBlank != 0)
        {
            var seconds = (now - _lastBlank) / (double)System.Diagnostics.Stopwatch.Frequency;
            // Only plain refresh-to-refresh gaps go into the rate (a frame that ran long skips one).
            if (Period <= 0 || seconds < Period * 1.5)
            {
                _intervals[_intervalCount++ % _intervals.Length] = seconds;
                var n = Math.Min(_intervalCount, _intervals.Length);
                if (n >= 8)
                {
                    var sorted = _intervals.Take(n).OrderBy(v => v).ToArray();
                    Period = sorted[n / 2];
                }
            }
        }
        _lastBlank = now;
        return true;
    }

    /// Refreshes per game frame (1, 2 or 3) when the game's rate fits the display's, else 0.
    public int RefreshesPerFrame(double fps)
    {
        if (Period <= 0 || fps <= 0) return 0;
        var hz = 1 / Period;
        for (var k = 1; k <= 3; k++)
            if (Math.Abs(hz / k - fps) / fps < 0.02) return k;
        return 0;
    }

    private void CloseAdapter()
    {
        if (_adapter == 0) return;
        var close = new CloseAdapterArgs { Adapter = _adapter };
        D3DKMTCloseAdapter(ref close);
        _adapter = 0;
    }

    public void Dispose() => CloseAdapter();

    [StructLayout(LayoutKind.Sequential)]
    private struct OpenAdapterFromHdc { public IntPtr Hdc; public uint Adapter; public uint LuidLow; public int LuidHigh; public uint VidPnSourceId; }
    [StructLayout(LayoutKind.Sequential)]
    private struct WaitForVBlank { public uint Adapter; public uint DeviceHandle; public uint VidPnSourceId; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CloseAdapterArgs { public uint Adapter; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public int MonitorLeft, MonitorTop, MonitorRight, MonitorBottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromHdc(ref OpenAdapterFromHdc args);
    [DllImport("gdi32.dll")] private static extern int D3DKMTWaitForVerticalBlankEvent(ref WaitForVBlank args);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref CloseAdapterArgs args);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateDCW(string? driver, string device, IntPtr output, IntPtr init);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfoEx info);
}
