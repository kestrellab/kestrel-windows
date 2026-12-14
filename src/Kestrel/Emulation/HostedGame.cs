using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kestrel.Controller;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// A game whose picture goes to a native window inside Kestrel Lab's game window (HostedPlayerWindow) instead of through
/// the libretro host: Switch through Ryujinx in-process (SwitchGame), and the C++ emulators through their own window,
/// adopted as a child (HostedWindowGame).
public interface IHostedGame : IDisposable
{
    Game Game { get; }
    string EmulatorName { get; }
    /// Starts the game, drawing into `hwnd` (`width` x `height` pixels). Throws with a message for the player.
    Task StartAsync(IntPtr hwnd, int width, int height);
    void Pause();
    void Resume();
    void Resize(int width, int height);
    /// The current picture as RGBA, for the pause card's backdrop and screenshots; (0, 0, null) when there is none.
    Task<(int width, int height, byte[]? rgba)> CaptureAsync();
    /// Something to tell the player (text, fatal: the game can't go on). Any thread.
    event Action<string, bool>? Message;
    /// The first picture is up. Any thread.
    event Action? FirstFrame;
    /// The player asked for the pause card on the controller. Any thread.
    event Action? MenuRequested;
    /// The game ended by itself: why, or null. Any thread.
    event Action<string?>? Ended;
    /// The software keyboard: (header, sub text, initial text) to the text typed, or null. Called off the window's thread; blocks.
    Func<string, string, string, string?>? AskText { get; set; }
    Func<float> Volume { get; set; }
}

/// Xenia, RPCS3 or Lichii, made to feel built in: started hidden, their game window taken into Kestrel Lab's game area as
/// a borderless child with no menu, paused by suspending the process (the pause card shows over a picture of the
/// last frame). A watcher ends the emulator's whole process tree and says what went wrong when it shows an error
/// window of its own, has no game window after a while, or stops answering; closing the game always ends the process.
public sealed class HostedWindowGame : IHostedGame
{
    private static readonly TimeSpan BootLimit = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan HangLimit = TimeSpan.FromSeconds(15);
    private readonly ExternalEmulator _emulator;
    private readonly ControllerManager _pad;
    private Process? _process;
    private IntPtr _job, _host, _window;
    private volatile bool _paused, _closing, _ended;
    private int _width, _height;
    private Thread? _watcher;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public Game Game { get; }
    public string EmulatorName => _emulator.Name;
    public event Action<string, bool>? Message { add { } remove { } }
    public event Action? FirstFrame;
    public event Action? MenuRequested;
    public event Action<string?>? Ended;
    public Func<string, string, string, string?>? AskText { get; set; }
    public Func<float> Volume { get; set; } = () => 1;

    public HostedWindowGame(Game game, ExternalEmulator emulator, ControllerManager pad)
    {
        Game = game;
        _emulator = emulator;
        _pad = pad;
    }

    public Task StartAsync(IntPtr hwnd, int width, int height)
    {
        _host = hwnd;
        _width = width;
        _height = height;
        var process = _emulator.Start(Game);
        _process = process;
        DiscordPresence.Playing(Game);
        // Ends with Kestrel Lab, however Kestrel Lab ends.
        _job = Native.CreateJobObjectW(IntPtr.Zero, null);
        if (_job != IntPtr.Zero)
        {
            var limits = new Native.ExtendedLimits { Basic = new Native.BasicLimits { LimitFlags = 0x2000 /* kill on job close */ } };
            Native.SetInformationJobObject(_job, 9, ref limits, Marshal.SizeOf<Native.ExtendedLimits>());
            if (!Native.AssignProcessToJobObject(_job, process.Handle)) Log.Write($"{EmulatorName}: couldn't join the job ({Marshal.GetLastWin32Error()})");
        }
        _watcher = new Thread(Watch) { IsBackground = true, Name = "Kestrel emulator watcher" };
        _watcher.Start();
        return Task.CompletedTask;
    }

    // MARK: Watching

    private void Watch()
    {
        var started = _clock.Elapsed;
        var unresponsiveSince = TimeSpan.MinValue;
        while (!_closing && !_ended)
        {
            try
            {
                if (_process!.HasExited)
                {
                    var code = _process.ExitCode;
                    End(code == 0 || _window != IntPtr.Zero && _clock.Elapsed - started > TimeSpan.FromSeconds(20)
                        ? null : $"{EmulatorName} closed straight away (exit code {code}). Its log is in the data folder, under Emulators\\{EmulatorName}.", kill: false);
                    return;
                }
                // touchHLE and Xenia are started hidden (console programs) and show their window only once, so it stays
                // hidden: it's taken in all the same (Adopt shows it).
                var windows = TopWindows(ProcessTree(), _window == IntPtr.Zero ? HiddenGameWindow : null);
                // Leaving the game (Home, Esc) takes touchHLE to its own game list, titled "Kestrel Lab …": the game is over.
                if (SmallScreen && _window != IntPtr.Zero && windows.Append(_window).Any(w => Native.Text(w).StartsWith("Kestrel Lab", StringComparison.Ordinal)))
                {
                    End(null, kill: true);
                    return;
                }
                if (_window == IntPtr.Zero)
                {
                    var game = windows.Where(w => !IsDialog(w, SmallScreen)).OrderByDescending(Area).FirstOrDefault();
                    if (game != IntPtr.Zero && Area(game) >= 320 * 200) Adopt(game);
                    else if (_clock.Elapsed - started > BootLimit) { End($"{EmulatorName} didn't start the game within {BootLimit.TotalSeconds:0} seconds, so Kestrel Lab closed it.", kill: true); return; }
                }
                // Another window: an error box ends the game and Kestrel Lab says why; anything else (a progress window
                // while shaders compile) means it's still working, so the boot clock waits.
                var busy = false;
                foreach (var other in windows.Where(w => w != _window && Native.IsWindowVisible(w)))
                {
                    if (_window == IntPtr.Zero && !IsDialog(other)) continue;
                    var text = WindowText(other);
                    // A file picker is a question for the player, not an error: Xenia's "Please insert disc 1" when a game
                    // wants another disc. Kestrel Lab answers it with that disc when it's beside this one, else shows it.
                    if (IsFilePicker(other))
                    {
                        busy = true;
                        AnswerFilePicker(other, text);
                        continue;
                    }
                    if (!LooksLikeError(other, text)) { busy = true; continue; }
                    Native.ShowWindow(other, 0);
                    Log.Write($"{EmulatorName} showed an error window: {text}");
                    End(Explain(text), kill: true);
                    return;
                }
                if (busy && _window == IntPtr.Zero) started = _clock.Elapsed;
                if (_window != IntPtr.Zero && !_paused)
                {
                    var answered = Native.SendMessageTimeoutW(_window, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero, 0x2 /* abort if hung */, 3000, out _) != IntPtr.Zero;
                    if (answered) unresponsiveSince = TimeSpan.MinValue;
                    else if (unresponsiveSince == TimeSpan.MinValue) unresponsiveSince = _clock.Elapsed;
                    else if (_clock.Elapsed - unresponsiveSince > HangLimit) { End($"{EmulatorName} stopped responding, so Kestrel Lab closed it.", kill: true); return; }
                }
                if (!_paused) WatchMenuCombo();
            }
            catch (Exception error) { Log.Write($"{EmulatorName} watcher: {error.Message}"); }
            Thread.Sleep(_window == IntPtr.Zero ? 30 : 100);
        }
    }

    /// Start and Back (Select) held together for a second: the pause card (the emulator sees them too, so a longer hold).
    private DateTime _comboSince = DateTime.MaxValue;
    private void WatchMenuCombo()
    {
        const int combo = 1 << ControllerManager.RetroStart | 1 << ControllerManager.RetroSelect;
        if ((_pad.PadButtons(0) & combo) != combo) { _comboSince = DateTime.MaxValue; return; }
        if (_comboSince == DateTime.MaxValue) _comboSince = DateTime.UtcNow;
        else if (DateTime.UtcNow - _comboSince > TimeSpan.FromSeconds(1)) { _comboSince = DateTime.MaxValue; MenuRequested?.Invoke(); }
    }

    private static bool IsFilePicker(IntPtr window)
    {
        if (Native.ClassName(window) != "#32770") return false;
        var picker = false;
        Native.EnumChildWindows(window, (child, _) =>
        {
            if (Native.ClassName(child) is "ComboBoxEx32" or "DirectUIHWND") picker = true;
            return !picker;
        }, IntPtr.Zero);
        return picker;
    }

    private readonly HashSet<IntPtr> _pickersAnswered = new();

    private void AnswerFilePicker(IntPtr picker, string text)
    {
        if (!_pickersAnswered.Add(picker)) return;
        if (System.Text.RegularExpressions.Regex.Match(text, @"disc\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } wanted
            && OtherDisc(int.Parse(wanted.Groups[1].Value)) is string disc && FileNameBox(picker) is var box && box != IntPtr.Zero)
        {
            Log.Write($"{EmulatorName} asked for disc {wanted.Groups[1].Value}: {disc}");
            Native.SendMessageW(box, 0x000C /* WM_SETTEXT */, IntPtr.Zero, disc);
            Native.PostMessageW(picker, 0x0111 /* WM_COMMAND */, new IntPtr(1) /* IDOK */, IntPtr.Zero);
            return;
        }
        // Not beside this one: the player picks it, over the game.
        Log.Write($"{EmulatorName} asks the player for a file: {text}");
        Native.SetWindowPos(picker, new IntPtr(-1) /* topmost */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040); // no size, no move, show
        Native.SetForegroundWindow(picker);
    }

    /// The file name box of a file picker (the edit field inside its ComboBoxEx32).
    private static IntPtr FileNameBox(IntPtr picker)
    {
        var box = IntPtr.Zero;
        Native.EnumChildWindows(picker, (child, _) =>
        {
            if (Native.ClassName(child) == "Edit" && Native.ClassName(Native.GetParent(child)) is "ComboBox" or "ComboBoxEx32") box = child;
            return box == IntPtr.Zero;
        }, IntPtr.Zero);
        return box;
    }

    /// Disc `number` of this game: a file named "(Disc N)" with the same name before it, in this disc's folder or one
    /// beside it ("Game (Disc 1) (Install)\Game (Disc 1) (Install).iso" next to "Game (Disc 2) (Play)\…").
    private string? OtherDisc(int number)
    {
        try
        {
            var path = Game.Path;
            var name = Path.GetFileNameWithoutExtension(path);
            var stem = System.Text.RegularExpressions.Regex.Match(name, @"^(.*?)\s*\(Disc\s*\d+\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!stem.Success) return null;
            var key = CoverKey(stem.Groups[1].Value);
            var folder = Path.GetDirectoryName(path)!;
            var places = new List<string> { folder };
            if (Path.GetDirectoryName(folder) is string parent) places.AddRange(Directory.EnumerateDirectories(parent));
            var ext = Path.GetExtension(path);
            foreach (var place in places.Distinct())
                foreach (var file in Directory.EnumerateFiles(place, "*" + ext))
                {
                    var other = Path.GetFileNameWithoutExtension(file);
                    var match = System.Text.RegularExpressions.Regex.Match(other, @"^(.*?)\s*\(Disc\s*(\d+)\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (match.Success && int.Parse(match.Groups[2].Value) == number && CoverKey(match.Groups[1].Value) == key) return file;
                }
        }
        catch (Exception error) { Log.Write($"{EmulatorName}: other disc: {error.Message}"); }
        return null;
    }

    private static string CoverKey(string name) => Models.CoverArt.Key(name);

    private static bool LooksLikeError(IntPtr window, string text)
    {
        // Xenia's one-time notice (answered in Kestrel Lab first, so it shouldn't appear) isn't an error.
        if (text.Contains("DISCLAIMER", StringComparison.Ordinal)) return false;
        if (Native.ClassName(window) == "#32770") return true; // a Win32 message box: Xenia's errors
        var lower = text.ToLowerInvariant();
        return new[] { "error", "fatal", "fail", "firmware", "missing", "unable", "cannot", "can't", "couldn't", "crash", "exception", "invalid", "not found", "not installed" }
            .Any(lower.Contains);
    }

    private string Explain(string text)
    {
        var lower = text.ToLowerInvariant();
        if (lower.Contains("firmware") || lower.Contains("system software") || lower.Contains("dev_flash"))
            return $"{EmulatorName} needs firmware: add it in Settings › System files.";
        if (lower.Contains("prod.keys") || lower.Contains("keys"))
            return $"{EmulatorName} needs keys: add prod.keys from your own Switch in Settings › System files.";
        return $"{EmulatorName} stopped with an error" + (string.IsNullOrWhiteSpace(text) ? "." : $": {text.Trim()}");
    }

    private void End(string? why, bool kill)
    {
        if (_ended) return;
        _ended = true;
        if (kill) KillAll();
        Log.Write($"{EmulatorName} ended: {why ?? "closed"}");
        Ended?.Invoke(why);
    }

    /// Takes the emulator's window into Kestrel Lab's game area: no border, no menu, no input of its own (the
    /// controllers still reach it; the keyboard and mouse stay with Kestrel Lab, which has the pause card).
    private void Adopt(IntPtr window)
    {
        Native.ShowWindow(window, 0);
        Native.SetMenu(window, IntPtr.Zero);
        const long child = 0x40000000L, clip = 0x04000000L | 0x02000000L;
        var style = Native.GetWindowLongPtrW(window, -16).ToInt64();
        style &= ~(0x00C00000L | 0x00040000L | 0x00020000L | 0x00010000L | 0x80000000L | 0x00080000L); // caption, frame, min/max, popup, sysmenu
        Native.SetWindowLongPtrW(window, -16, new IntPtr(style | child | clip));
        var ex = Native.GetWindowLongPtrW(window, -20).ToInt64();
        ex &= ~(0x00000001L | 0x00000100L | 0x00000200L | 0x00020000L | 0x00040000L); // dialog frame, window/client/static edge, app window
        Native.SetWindowLongPtrW(window, -20, new IntPtr(ex));
        Native.SetParent(window, _host);
        Native.SetWindowPos(window, IntPtr.Zero, 0, 0, _width, _height, 0x0020 | 0x0004 | 0x0040); // frame changed, no z-order, show
        // The mouse is a finger in an old iPhone game (touchHLE reads the left button as a touch), so its window takes it.
        if (!SmallScreen) Native.EnableWindow(window, false);
        _window = window;
        Log.Write($"{EmulatorName}: game window taken in ({Native.ClassName(window)})");
        FirstFrame?.Invoke();
    }

    private static long Area(IntPtr window) =>
        Native.GetWindowRect(window, out var r) ? (long)(r.Right - r.Left) * (r.Bottom - r.Top) : 0;

    /// A message box or a small owned window, as opposed to the game's window.
    private static bool IsDialog(IntPtr window, bool smallScreen = false)
    {
        if (Native.ClassName(window) == "#32770") return true;
        if (Native.GetWindow(window, 4 /* owner */) != IntPtr.Zero) return true;
        // An old iPhone game's window is 320 x 480 (or 480 x 320): small is its own size there, not a dialog's.
        if (smallScreen) return false;
        return Native.GetWindowRect(window, out var r) && (r.Right - r.Left < 640 || r.Bottom - r.Top < 360);
    }

    /// The class of the emulator's game window when it stays hidden after a hidden start.
    private string? HiddenGameWindow => _emulator.System switch
    {
        GameSystem.iphoneOS => "SDL_app",
        GameSystem.xbox360 => "XeniaWindowClass",
        _ => null,
    };

    /// The emulator's game window may be smaller than a dialog (touchHLE: an iPhone's 320 x 480 screen).
    private bool SmallScreen => _emulator.System == GameSystem.iphoneOS;

    /// The window's title and the text of its labels (a Win32 message box keeps its message in a static control).
    private static string WindowText(IntPtr window)
    {
        var parts = new List<string> { Native.Text(window) };
        Native.EnumChildWindows(window, (child, _) =>
        {
            var cls = Native.ClassName(child);
            if (cls is "Static" or "Edit") parts.Add(Native.Text(child));
            return true;
        }, IntPtr.Zero);
        return string.Join(" — ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct());
    }

    private HashSet<uint> ProcessTree()
    {
        var ids = new HashSet<uint> { (uint)_process!.Id };
        var snapshot = Native.CreateToolhelp32Snapshot(0x2, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return ids;
        try
        {
            var entries = new List<(uint id, uint parent)>();
            var entry = new Native.ProcessEntry { Size = (uint)Marshal.SizeOf<Native.ProcessEntry>() };
            for (var ok = Native.Process32FirstW(snapshot, ref entry); ok; ok = Native.Process32NextW(snapshot, ref entry))
                entries.Add((entry.ProcessId, entry.ParentProcessId));
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var (id, parent) in entries)
                    if (ids.Contains(parent) && ids.Add(id)) grew = true;
            }
        }
        finally { Native.CloseHandle(snapshot); }
        return ids;
    }

    /// `hiddenClass`: windows of this class count while still hidden.
    private static List<IntPtr> TopWindows(HashSet<uint> processes, string? hiddenClass = null)
    {
        var found = new List<IntPtr>();
        Native.EnumWindows((window, _) =>
        {
            Native.GetWindowThreadProcessId(window, out var id);
            if (processes.Contains(id) && (Native.IsWindowVisible(window) || hiddenClass != null && Native.ClassName(window) == hiddenClass)) found.Add(window);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // MARK: Control

    public void Pause()
    {
        if (_paused || _ended || _process == null) return;
        _paused = true;
        foreach (var id in ProcessTree()) Suspend(id, true);
    }

    public void Resume()
    {
        if (!_paused || _process == null) return;
        _paused = false;
        foreach (var id in ProcessTree()) Suspend(id, false);
    }

    private static void Suspend(uint id, bool suspend)
    {
        var handle = Native.OpenProcess(0x0800 /* suspend/resume */, false, id);
        if (handle == IntPtr.Zero) return;
        try { if (suspend) Native.NtSuspendProcess(handle); else Native.NtResumeProcess(handle); }
        finally { Native.CloseHandle(handle); }
    }

    public void Resize(int width, int height)
    {
        _width = width;
        _height = height;
        if (_window != IntPtr.Zero) Native.SetWindowPos(_window, IntPtr.Zero, 0, 0, width, height, 0x0004 | 0x0010);
    }

    /// The game window's picture (Windows composes it, so Vulkan and Direct3D windows come out too, mostly).
    public Task<(int width, int height, byte[]? rgba)> CaptureAsync()
    {
        var window = _window;
        if (window == IntPtr.Zero || !Native.GetClientRect(window, out var r) || r.Right <= 0 || r.Bottom <= 0)
            return Task.FromResult((0, 0, (byte[]?)null));
        return Task.FromResult(Native.Capture(window, r.Right, r.Bottom));
    }

    private void KillAll()
    {
        try
        {
            if (_paused) { _paused = false; foreach (var id in ProcessTree()) Suspend(id, false); }
        }
        catch (Exception) { }
        if (_job != IntPtr.Zero) Native.TerminateJobObject(_job, 1);
        try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); } catch (Exception) { }
    }

    /// Asks the emulator to close, then ends its whole process tree if it hasn't within a few seconds. Always ends it.
    public void Dispose()
    {
        if (_closing) return;
        _closing = true;
        DiscordPresence.Stopped();
        var process = _process;
        if (process != null)
        {
            try
            {
                if (_paused) { _paused = false; foreach (var id in ProcessTree()) Suspend(id, false); }
                if (!process.HasExited && _window != IntPtr.Zero)
                {
                    Native.PostMessageW(_window, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
                    process.WaitForExit(4000);
                }
            }
            catch (Exception error) { Log.Write($"closing {EmulatorName}: {error.Message}"); }
            KillAll();
            try { process.WaitForExit(3000); } catch (Exception) { }
            Log.Write($"{EmulatorName} closed{(process.HasExited ? "" : " (still running!)")}");
            process.Dispose();
        }
        if (_job != IntPtr.Zero) { Native.CloseHandle(_job); _job = IntPtr.Zero; }
        _watcher?.Join(TimeSpan.FromSeconds(2));
    }

    private static class Native
    {
        public delegate bool EnumProc(IntPtr window, IntPtr data);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr data);
        [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr data);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] public static extern bool SetMenu(IntPtr window, IntPtr menu);
        [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern bool EnableWindow(IntPtr window, bool enable);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] public static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);
        [DllImport("user32.dll")] public static extern IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr w, string l);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr window);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder text, int max);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint id);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);
        [DllImport("kernel32.dll")] public static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits info, int size);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] public static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll")] public static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint process);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr process);
        [DllImport("ntdll.dll")] public static extern int NtResumeProcess(IntPtr process);

        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct ProcessEntry
        {
            public uint Size, Usage, ProcessId;
            public IntPtr DefaultHeapId;
            public uint ModuleId, Threads, ParentProcessId;
            public int PriorityBase;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ExtendedLimits
        {
            public BasicLimits Basic;
            public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            public uint Size;
            public int Width, Height;
            public ushort Planes, BitCount;
            public uint Compression, SizeImage;
            public int XPels, YPels;
            public uint ClrUsed, ClrImportant;
        }

        public static string Text(IntPtr window)
        {
            var text = new StringBuilder(1024);
            GetWindowTextW(window, text, text.Capacity);
            return text.ToString();
        }

        public static string ClassName(IntPtr window)
        {
            var text = new StringBuilder(256);
            GetClassNameW(window, text, text.Capacity);
            return text.ToString();
        }

        /// PrintWindow with PW_RENDERFULLCONTENT into a top-down 32-bit DIB, as RGBA.
        public static unsafe (int, int, byte[]?) Capture(IntPtr window, int width, int height)
        {
            var screen = GetDC(IntPtr.Zero);
            var dc = CreateCompatibleDC(screen);
            var info = new BitmapInfo { Size = (uint)Marshal.SizeOf<BitmapInfo>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
            var bitmap = CreateDIBSection(dc, ref info, 0, out var bits, IntPtr.Zero, 0);
            try
            {
                if (bitmap == IntPtr.Zero) return (0, 0, null);
                var old = SelectObject(dc, bitmap);
                var ok = PrintWindow(window, dc, 2);
                SelectObject(dc, old);
                if (!ok) return (0, 0, null);
                var rgba = new byte[width * height * 4];
                var source = new Span<byte>((void*)bits, rgba.Length);
                for (var i = 0; i < rgba.Length; i += 4)
                {
                    rgba[i] = source[i + 2];
                    rgba[i + 1] = source[i + 1];
                    rgba[i + 2] = source[i];
                    rgba[i + 3] = 255;
                }
                return (width, height, rgba);
            }
            finally
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                DeleteDC(dc);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }
    }
}
