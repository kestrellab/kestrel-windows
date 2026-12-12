using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// One Kestrel Lab at a time on a data folder: two would write the same library, settings and saves over each other.
/// A second start (a shortcut, the taskbar menu, another build) hands its game to the one that is open and ends.
public static class SingleInstance
{
    private static Mutex? _mark;
    private static CancellationTokenSource? _stop;
    private static readonly object Lock = new();

    /// What a second start asked for: its own exe and version, and the game file to play (null: only come forward).
    public sealed record Request(string Exe, string Version, string? Play);

    /// Answers a second start on the UI thread. Null until the main window is up; the second start waits for it.
    public static volatile Action<Request>? Handler;

    private static string Name
    {
        get
        {
            var folder = Path.GetFullPath(AppPaths.Root).TrimEnd('\\', '/').ToUpperInvariant();
            return "KestrelLab-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..24];
        }
    }

    /// True when this start should go on. False when the open Kestrel Lab took it over.
    public static bool Claim(string? play)
    {
        try
        {
            // The mark can be a copy that is just closing (an update or a restart): that one goes away by itself.
            var until = Environment.TickCount64 + 12_000;
            while (!Mark())
            {
                if (HandOver(play)) return false;
                if (Environment.TickCount64 < until) { Thread.Sleep(200); continue; }
                Log.Write("second start: the open Kestrel Lab doesn't answer");
                if (Environment.GetEnvironmentVariable("KESTREL_TEST_SCRIPT") != null) return true;
                const uint yesNo = 0x4, warning = 0x30, second = 0x100;
                return MessageBoxW(IntPtr.Zero,
                    "Kestrel Lab is already open, but it isn't answering.\n\nClose it first, so the two don't write over each other's saves. Open another one anyway?",
                    "Kestrel Lab", yesNo | warning | second) == 6;
            }
            Listen();
        }
        catch (Exception error) { Log.Write("single instance: " + error.Message); }
        return true;
    }

    /// Lets go, before this Kestrel Lab starts the one that takes its place.
    public static void Release()
    {
        lock (Lock)
        {
            _stop?.Cancel();
            _stop = null;
            _mark?.Dispose();
            _mark = null;
        }
    }

    /// The data folder moved: the mark follows it.
    public static void Follow()
    {
        Release();
        try { if (Mark()) Listen(); }
        catch (Exception error) { Log.Write("single instance: " + error.Message); }
    }

    private static bool Mark()
    {
        lock (Lock)
        {
            // Its being there is the mark (nobody waits on it), so any thread can let it go, and a crash does too.
            var mark = new Mutex(false, @"Local\" + Name, out var first);
            if (!first) { mark.Dispose(); return false; }
            _mark = mark;
            return true;
        }
    }

    private static bool HandOver(string? play)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect(1000);
            // Windows lets only the program just started come to the front: it passes that on.
            AllowSetForegroundWindow(uint.MaxValue);
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var message = string.Join('\n', new[] { Environment.ProcessPath ?? "", AppVersion.Display, play ?? "" }.Select(s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)))) + "\n";
            return Task.Run(async () =>
            {
                await pipe.WriteAsync(Encoding.ASCII.GetBytes(message), patience.Token);
                using var reader = new StreamReader(pipe, Encoding.ASCII, false, 256, leaveOpen: true);
                return await reader.ReadLineAsync(patience.Token) == "ok";
            }).GetAwaiter().GetResult();
        }
        catch (Exception) { return false; }
    }

    private static void Listen()
    {
        var stop = new CancellationTokenSource();
        lock (Lock) _stop = stop;
        var name = Name;
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(stop.Token);
                    using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    patience.CancelAfter(TimeSpan.FromSeconds(9));
                    using var reader = new StreamReader(pipe, Encoding.ASCII, false, 256, leaveOpen: true);
                    var parts = new string[3];
                    for (var i = 0; i < parts.Length; i++)
                        parts[i] = Encoding.UTF8.GetString(Convert.FromBase64String(await reader.ReadLineAsync(patience.Token) ?? throw new EndOfStreamException()));
                    while (Handler == null) await Task.Delay(100, patience.Token);
                    var request = new Request(parts[0], parts[1], parts[2].Length > 0 ? parts[2] : null);
                    // Answered once the UI thread has it, so a copy that hangs or is closing doesn't swallow the start.
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Normal, patience.Token);
                    await pipe.WriteAsync("ok\n"u8.ToArray(), patience.Token);
                    await pipe.FlushAsync(patience.Token);
                    Dispatcher.UIThread.Post(() => Handler?.Invoke(request));
                    pipe.WaitForPipeDrain();
                }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    if (stop.IsCancellationRequested) break;
                    Log.Write("second start: " + error.Message);
                    try { await Task.Delay(500, stop.Token); } catch (OperationCanceledException) { }
                }
            }
        });
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint process);
}
