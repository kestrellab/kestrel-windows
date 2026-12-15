using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using Kestrel.Controller;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Ryujinx inside Kestrel Lab's own process, the way the iPhone app runs MeloNX: a second kind of host beside libretro.
/// Ryujinx's libraries (Ryujinx.HLE, its Vulkan renderer, its audio) and Kestrel Lab's small bridge to them
/// (emulators/ryujinx-host, Kestrel.RyujinxHost.dll) are built from source in CI and shipped in emulators\ryujinx. They
/// load into a load context of their own, so their libraries (SkiaSharp 3, their own NuGet versions) never mix with
/// Kestrel Lab's. The bridge is called by reflection and speaks only in .NET's own types.
public static class SwitchHost
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "emulators", "ryujinx");
    private static string BridgePath => Path.Combine(Folder, "Kestrel.RyujinxHost.dll");
    public static bool Available => File.Exists(BridgePath);

    /// Ryujinx's folders in Kestrel Lab's data folder (keys, firmware, saves, caches, logs), as before.
    public static string DataFolder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Emulators", "Ryujinx"));

    private static readonly object Gate = new();
    private static Type? _bridge;

    private sealed class RyujinxContext(string folder) : AssemblyLoadContext("Ryujinx")
    {
        /// Ryujinx's own copy of every library it ships; .NET's own come from the app.
        protected override Assembly? Load(AssemblyName name)
        {
            var file = Path.Combine(folder, name.Name + ".dll");
            return File.Exists(file) ? LoadFromAssemblyPath(file) : null;
        }

        /// Native libraries beside it (OpenAL Soft, FFmpeg, libSkiaSharp 3), by full path so Kestrel Lab's own copies of
        /// a library with the same name (libSkiaSharp 2 for Avalonia) stay apart.
        protected override IntPtr LoadUnmanagedDll(string name)
        {
            var bare = Path.GetFileNameWithoutExtension(name);
            var candidates = new List<string> { name, bare + ".dll", "lib" + bare + ".dll" };
            if (bare.Equals("openal32", StringComparison.OrdinalIgnoreCase) || bare.Equals("openal", StringComparison.OrdinalIgnoreCase))
                candidates.AddRange(new[] { "soft_oal.dll", "OpenAL32.dll", "openal.dll" });
            foreach (var candidate in candidates)
            {
                var file = Path.Combine(folder, candidate);
                if (File.Exists(file) && NativeLibrary.TryLoad(file, out var handle)) return handle;
            }
            return IntPtr.Zero;
        }
    }

    /// The bridge's type, loaded once, with Ryujinx set up on Kestrel Lab's data folder.
    private static Type Bridge()
    {
        lock (Gate)
        {
            if (_bridge != null) return _bridge;
            if (!Available) throw new InvalidOperationException("Switch games need Ryujinx, which is in the full Kestrel Lab download (emulators\\ryujinx next to KestrelLab.exe).");
            var context = new RyujinxContext(Folder);
            var assembly = context.LoadFromAssemblyPath(BridgePath);
            var type = assembly.GetType("Kestrel.RyujinxHost.KestrelSwitch", throwOnError: true)!;
            Call(type, "Setup", DataFolder, (Action<string>)Log.Write);
            Log.Write("Ryujinx loaded in-process from " + Folder);
            return _bridge = type;
        }
    }

    private static object? Call(Type type, string method, params object?[] args)
    {
        try { return type.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, args); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    public static string SwitchKeysFile => Path.Combine(AppPaths.Root, "Emulators", "Ryujinx", "system", "prod.keys");
    public static string SwitchTitleKeysFile => Path.Combine(AppPaths.Root, "Emulators", "Ryujinx", "system", "title.keys");
    private static string FirmwareFolder => Path.Combine(AppPaths.Root, "Emulators", "Ryujinx", "bis", "system", "Contents", "registered");
    /// Firmware is installed (Ryujinx keeps one folder per .nca there). Cheap: no Ryujinx needed.
    /// Ryujinx's saved graphics pipelines (games\<title ID>\cache\shader), kept per game so games start without stutter:
    /// one game's, or every game's with no title ID. As the iPhone's "Clear Switch graphics cache".
    private static IEnumerable<string> GraphicsCacheFolders(string? titleId)
    {
        var games = Path.Combine(AppPaths.Root, "Emulators", "Ryujinx", "games");
        if (!Directory.Exists(games)) yield break;
        var titles = titleId != null ? new[] { Path.Combine(games, titleId.ToLowerInvariant()) } : Directory.GetDirectories(games);
        foreach (var title in titles)
            if (Path.Combine(title, "cache", "shader") is var shader && Directory.Exists(shader)) yield return shader;
    }

    public static long GraphicsCacheSize(string? titleId) =>
        GraphicsCacheFolders(titleId).Sum(folder => new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length));

    public static void ClearGraphicsCache(string? titleId)
    {
        if (SwitchGame.Running) throw new InvalidOperationException("Close the Switch game first. Its graphics cache is in use while it runs.");
        foreach (var folder in GraphicsCacheFolders(titleId).ToList()) Directory.Delete(folder, recursive: true);
        Log.Write($"Switch graphics cache cleared ({titleId ?? "every game"})");
    }

    public static bool FirmwareInstalled => Directory.Exists(FirmwareFolder) && Directory.EnumerateFileSystemEntries(FirmwareFolder).Any();

    /// Homebrew (.nro, .nso) runs without keys or firmware, as on the iPhone.
    public static bool IsHomebrew(string path) => Path.GetExtension(path).ToLowerInvariant() is ".nro" or ".nso";

    /// What's missing before a Switch game can start, in words for the player; null when nothing is.
    public static string? Missing(Game? game)
    {
        if (!Available) return "Switch games need Ryujinx, which is in the full Kestrel Lab download (emulators\\ryujinx next to KestrelLab.exe).";
        if (game != null && IsHomebrew(game.Path)) return null;
        if (!File.Exists(SwitchKeysFile))
            return "Needs keys: add prod.keys from your own Switch in Settings › System files › Nintendo Switch.";
        // KESTREL_SWITCH_SKIP_FIRMWARE=1 (testing only): start anyway, to see what Ryujinx itself says without firmware.
        if (!FirmwareInstalled && Environment.GetEnvironmentVariable("KESTREL_SWITCH_SKIP_FIRMWARE") != "1")
            return "Needs firmware: add your own Switch's firmware in Settings › System files › Nintendo Switch.";
        return null;
    }

    /// Installs firmware with Ryujinx's own installer, in-process. Blocks, so call it off the window's thread.
    public static void InstallFirmware(string source)
    {
        if (!File.Exists(SwitchKeysFile)) throw new InvalidDataException("Add your prod.keys first. Ryujinx needs them to read the firmware.");
        try
        {
            var version = Call(Bridge(), "InstallFirmware", source) as string;
            Log.Write($"Switch firmware {version} installed");
        }
        catch (InvalidDataException error)
        {
            Log.Write("Switch firmware: " + error.Message);
            throw new InvalidDataException("That isn't Switch firmware these keys can read. Add a ZIP or folder of your Switch's firmware (.nca files), dumped with the prod.keys you added.");
        }
        if (!FirmwareInstalled) throw new InvalidDataException("Ryujinx couldn't install that firmware.");
    }

    public static void RemoveFirmware()
    {
        try { Directory.Delete(FirmwareFolder, recursive: true); } catch (IOException) { }
    }

    /// `KestrelLab.exe --switch-check <report>` (CI): Ryujinx loads in-process, sets up on an empty data folder, finds
    /// no firmware, and turns down a file that isn't firmware without a window.
    public static int Check(string report)
    {
        var lines = new List<string>();
        var ok = false;
        try
        {
            lines.Add("bridge: " + BridgePath);
            var type = Bridge();
            lines.Add("loaded: " + type.Assembly.FullName);
            var version = Call(type, "FirmwareVersion") as string;
            lines.Add("firmware: " + (version ?? "none"));
            try { Call(type, "InstallFirmware", Path.Combine(Path.GetTempPath(), "kestrel-no-firmware.zip")); lines.Add("install: accepted (wrong)"); }
            catch (Exception error) { lines.Add($"install: refused ({error.GetType().Name}: {error.Message})"); ok = version == null; }
        }
        catch (Exception error) { lines.Add("error: " + error); }
        lines.Add(ok ? "PASS" : "FAIL");
        File.WriteAllLines(report, lines);
        return ok ? 0 : 1;
    }

    /// A Switch game in a window Kestrel Lab made (Vulkan presents to `hwnd`).
    public static object Create(IntPtr hwnd, string path, Func<int, (long, int, int, int, int)> readPad, Func<int> players,
        Action<string, bool> message, Func<string, string, string, string?> askText, Action<int, float, float> rumble, Action firstFrame) =>
        Activator.CreateInstance(Bridge(), hwnd, path, readPad, players, message, askText, rumble, firstFrame)!;

    /// The game's own name, title ID, publisher and version from its control data (.nsp, .xci, .nro), with its icon (a
    /// JPEG) written to `iconFile`, for its library cover. Null when the file can't be read: no keys yet, or not a game.
    /// Compressed games (.nsz, .xcz) need unpacking first (CompressedPackages.Playable), so they are left to the caller.
    /// Blocks on file reading, so call it off the window's thread.
    public static (string Name, string TitleId, string Publisher, string Version)? GameInfo(string path, string iconFile)
    {
        if (!Available) return null;
        if (!IsHomebrew(path) && !File.Exists(SwitchKeysFile)) return null;
        try
        {
            if (Call(Bridge(), "GameInfo", path, iconFile) is string[] { Length: 4 } info) return (info[0], info[1], info[2], info[3]);
        }
        catch (Exception error) { Log.Write($"Switch game info {Path.GetFileName(path)}: {error.Message}"); }
        return null;
    }

    /// Hands the game's update and DLC files (those added with it, SwitchContent) to Ryujinx. A failure is logged and
    /// the game starts without them.
    /// Compressed ones (.nsz) are handed over unpacked (CompressedPackages), as the game is (`playable`).
    public static void PrepareAddOns(string gamePath, string playable)
    {
        try
        {
            var files = SwitchContent.UpdatesFor(gamePath).Concat(SwitchContent.DlcFor(gamePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { playable };
            for (var i = 0; i < files.Length; i++)
            {
                try { files[i] = CompressedPackages.Playable(files[i], keep); keep.Add(files[i]); }
                catch (Exception error) { Log.Write($"Switch add-on {Path.GetFileName(files[i])}: {error.Message}"); files[i] = ""; }
            }
            files = files.Where(f => f.Length > 0).ToArray();
            Log.Write($"Switch add-ons: {Call(Bridge(), "PrepareAddOns", playable, files)}");
        }
        catch (Exception error) { Log.Write($"Switch add-ons: {error.Message}"); }
    }
}

/// One Switch game played in-process (SwitchHost): Kestrel Lab's controllers, seats and pause card.
public sealed class SwitchGame : IHostedGame
{
    private const double MenuHoldSeconds = 0.45;
    private readonly ControllerManager _pad;
    private readonly int[] _padTable;
    private object? _game;
    /// The bridge's KestrelSwitch, called by name.
    private dynamic? _switch => _game;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private double _startDownAt = -1;
    private bool _startConsumed;
    private long _startPulseUntil;

    public Game Game { get; }
    public string EmulatorName => "Ryujinx";
    public bool CanCapture => true;
    public event Action<string, bool>? Message;
    public event Action? FirstFrame;
    public event Action? MenuRequested;
    public event Action<string?>? Ended { add { } remove { } }
    public Func<string, string, string, string?>? AskText { get; set; }
    public Func<float> Volume { get; set; } = () => 1;

    public SwitchGame(Game game, ControllerManager pad, int[] padTable)
    {
        Game = game;
        _pad = pad;
        _padTable = padTable;
    }

    public async Task StartAsync(IntPtr hwnd, int width, int height)
    {
        if (Volatile.Read(ref _closing) > 0)
            throw new InvalidOperationException("Ryujinx is still closing the last Switch game. Try again in a moment; if it keeps saying this, restart Kestrel Lab.");
        DiscordPresence.Playing(Game);
        await Task.Run(() =>
        {
            TimerResolution.Acquire();
            try
            {
                var path = CompressedPackages.Playable(Game.Path);
                SwitchHost.PrepareAddOns(Game.Path, path);
                object game = SwitchHost.Create(hwnd, path, ReadPad, () => Math.Max(1, _pad.PadCount),
                    (text, fatal) => Message?.Invoke(Friendly(text), fatal), (header, sub, initial) => AskText?.Invoke(header, sub, initial),
                    Rumble, () => FirstFrame?.Invoke());
                _game = game;
                Interlocked.Increment(ref _live);
                _switch.Resize(width, height);
                _switch.Start(EmulatorOptions.RyujinxStart(Game));
                _switch.SetVolume(Volume());
                Log.Write($"Switch: started {Game.Path} in-process");
            }
            catch (Exception error)
            {
                TimerResolution.Release();
                if (Interlocked.Exchange(ref _game, null) is IDisposable started)
                {
                    Interlocked.Decrement(ref _live);
                    started.Dispose();
                }
                Log.Write($"Switch start {Game.Path}: {error}");
                throw new InvalidOperationException(error.Message, error);
            }
        });
    }

    /// Docked or handheld at once, as undocking a Switch does (Game settings' Console mode).
    public void SetDocked(bool docked) => _switch?.SetDocked(docked);

    /// Player n's buttons as Ryujinx's ControllerKeys bits, through the player's Switch control profile. Player 1's
    /// Plus held 0.45 s opens the pause card (as on the iPhone); a tap reaches the game.
    private (long, int, int, int, int) ReadPad(int player)
    {
        var raw = _pad.PadButtons(player);
        var retro = Remap(raw) | (player == 0 ? _pad.KeyboardButtons : 0);
        if (player == 0)
        {
            const int start = 1 << ControllerManager.RetroStart;
            var now = _clock.Elapsed.TotalSeconds;
            if ((retro & start) != 0 && (_pad.KeyboardButtons & start) == 0)
            {
                if (_startDownAt < 0) { _startDownAt = now; _startConsumed = false; }
                if (!_startConsumed && now - _startDownAt >= MenuHoldSeconds)
                {
                    _startConsumed = true;
                    MenuRequested?.Invoke();
                }
                retro &= ~start;
            }
            else if (_startDownAt >= 0)
            {
                if (!_startConsumed) _startPulseUntil = _clock.ElapsedMilliseconds + 100;
                _startDownAt = -1;
            }
            if (_clock.ElapsedMilliseconds < _startPulseUntil) retro |= start;
        }
        long keys = 0;
        void Map(int retroId, long key) { if ((retro & (1 << retroId)) != 0) keys |= key; }
        // Ryujinx.Horizon ControllerKeys: A 1, B 2, X 4, Y 8, LStick 16, RStick 32, L 64, R 128, ZL 256, ZR 512,
        // Plus 1024, Minus 2048, d-pad left 4096, up 8192, right 16384, down 32768.
        Map(ControllerManager.RetroA, 1 << 0);
        Map(ControllerManager.RetroB, 1 << 1);
        Map(ControllerManager.RetroX, 1 << 2);
        Map(ControllerManager.RetroY, 1 << 3);
        Map(ControllerManager.RetroL3, 1 << 4);
        Map(ControllerManager.RetroR3, 1 << 5);
        Map(ControllerManager.RetroL, 1 << 6);
        Map(ControllerManager.RetroR, 1 << 7);
        Map(ControllerManager.RetroL2, 1 << 8);
        Map(ControllerManager.RetroR2, 1 << 9);
        Map(ControllerManager.RetroStart, 1 << 10);
        Map(ControllerManager.RetroSelect, 1 << 11);
        Map(ControllerManager.RetroLeft, 1 << 12);
        Map(ControllerManager.RetroUp, 1 << 13);
        Map(ControllerManager.RetroRight, 1 << 14);
        Map(ControllerManager.RetroDown, 1 << 15);
        static int Up(short y) => -Math.Max((int)y, -32767);
        return (keys, _pad.Axis(player, 0, 0), Up(_pad.Axis(player, 0, 1)), _pad.Axis(player, 1, 0), Up(_pad.Axis(player, 1, 1)));
    }

    /// As for every console: the d-pad and Start keep their jobs, the rest follow the player's profile.
    private int Remap(int raw)
    {
        const int kept = 1 << ControllerManager.RetroUp | 1 << ControllerManager.RetroDown | 1 << ControllerManager.RetroLeft
            | 1 << ControllerManager.RetroRight | 1 << ControllerManager.RetroStart;
        var result = raw & kept;
        var rest = raw & ~kept;
        for (var bit = 0; rest != 0; bit++, rest >>= 1)
            if ((rest & 1) != 0) result |= _padTable[bit];
        return result;
    }

    private void Rumble(int player, float low, float high)
    {
        _pad.SetRumble(player, true, (ushort)(low * 65535));
        _pad.SetRumble(player, false, (ushort)(high * 65535));
    }

    public void Pause()
    {
        _switch?.Pause();
        _pad.StopRumble();
    }

    public void Resume()
    {
        _switch?.SetVolume(Volume());
        _switch?.Resume();
    }

    public void Resize(int width, int height) => _switch?.Resize(width, height);

    /// The mouse as the Switch's touch screen: the pointer's position in the game's window (the one handed to
    /// StartAsync), in pixels of its client area, and whether the button is held. Call it on every move and press while
    /// the game runs; a press in the bars around the picture doesn't touch. Any thread.
    public void Touch(bool down, int x, int y) => _switch?.Touch(down, x, y);

    public Task<(int width, int height, byte[]? rgba)> CaptureAsync()
    {
        var done = new TaskCompletionSource<(int, int, byte[]?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_switch == null) { done.SetResult((0, 0, null)); return done.Task; }
        _switch.Capture((Action<int, int, byte[]?>)((w, h, rgba) => done.TrySetResult((w, h, rgba))));
        // A paused game draws nothing new: Ryujinx captures on its next present, so don't wait for ever.
        return done.Task.WaitAsync(TimeSpan.FromSeconds(2)).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : (0, 0, (byte[]?)null));
    }

    public void Dispose()
    {
        var game = Interlocked.Exchange(ref _game, null);
        if (game == null) return;
        Interlocked.Decrement(ref _live);
        DiscordPresence.Stopped();
        _pad.StopRumble();
        Interlocked.Increment(ref _closing);
        try { ((IDisposable)game).Dispose(); }
        catch (Exception error) { Log.Write("Switch stop: " + error); }
        finally { Interlocked.Decrement(ref _closing); }
        TimerResolution.Release();
        Log.Write("Switch: stopped");
    }

    /// Games still being closed (Ryujinx runs one game at a time in this process).
    private static int _closing;

    /// Games started and not yet stopped.
    private static int _live;

    public static bool Running => Volatile.Read(ref _live) > 0 || Volatile.Read(ref _closing) > 0;

    /// Ryujinx's own wording, in words for the player where it is about something they can fix.
    private static string Friendly(string text) =>
        text.Contains("System archive", StringComparison.OrdinalIgnoreCase) || text.Contains("firmware", StringComparison.OrdinalIgnoreCase)
            ? "Needs firmware: this game uses parts of your Switch's system software. Add your own Switch's firmware in Settings › System files › Nintendo Switch."
            : text.Contains("MissingKey", StringComparison.OrdinalIgnoreCase) || text.Contains("key", StringComparison.OrdinalIgnoreCase) && text.Contains("missing", StringComparison.OrdinalIgnoreCase)
                ? "Needs keys: add prod.keys and title.keys from your own Switch in Settings › System files › Nintendo Switch."
                : text;
}
