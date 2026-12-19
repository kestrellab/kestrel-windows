using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Kestrel.Emulation;
using Kestrel.Views;

namespace Kestrel;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Skia, HarfBuzz, ANGLE and SDL live in runtime\ beside the exe (see Kestrel.csproj).
        var runtime = Path.Combine(AppContext.BaseDirectory, "runtime");
        if (Directory.Exists(runtime)) SetDllDirectory(runtime);
        Kestrel.Netplay.NetplayBuilds.UseAppFolders();
        if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run(args.Skip(1).ToArray());
        // `KestrelLab.exe --netplay-test <core.dll> <game> <recording.kinp> <result.txt> [system folder]`: the same buttons
        // on every app, fingerprinted.
        if (args.Length > 4 && args[0] == "--netplay-test") return Kestrel.Netplay.NetplayTest.Run(args[1], args[2], args[3], args[4], args.Length > 5 ? args[5] : null);
        // `KestrelLab.exe --netplay-check <report.txt>`: a large console's save package (message 20) round-trips.
        if (args.Length > 1 && args[0] == "--netplay-check") return Kestrel.Netplay.NetplayTest.CheckPackage(args[1]);
        // `KestrelLab.exe --switch-check <report.txt>`: loads Ryujinx in-process and checks it refuses a non-firmware file (the package check).
        // `KestrelLab.exe --package-check <report.txt>`: compressed packages unpack to the bytes they were made from.
        if (args.Length > 1 && args[0] == "--package-check") return Kestrel.Emulation.CompressedPackages.SelfCheck(args[1], args.Length > 2 ? args[2] : null);
        // `KestrelLab.exe --crash-check <report.txt>`: the watchdog and the crash reports (CrashReports).
        if (args.Length > 1 && args[0] == "--crash-check") return Kestrel.Emulation.CrashReports.SelfCheck(args[1]);
        // `KestrelLab.exe --online-check <report.txt>`: online play's settings, servers and cores (OnlinePlay).
        if (args.Length > 1 && args[0] == "--online-check") return Kestrel.Emulation.OnlinePlay.SelfCheck(args[1]);
        // `KestrelLab.exe --n3ds-content-check <report.txt>`: 3DS updates and DLC told apart and installed by the core.
        if (args.Length > 1 && args[0] == "--n3ds-content-check") return Kestrel.Emulation.N3dsContent.SelfCheck(args[1]);
        if (args.Length > 1 && args[0] == "--switch-check") return Kestrel.Emulation.SwitchHost.Check(args[1]);
        if (args.Length > 1 && args[0] == "--identify")
        {
            // `KestrelLab.exe --identify <report.txt> <files...>`: which console each file is for, as the library sees it.
            File.WriteAllLines(args[1], args.Skip(2).Select(file =>
                $"{Path.GetFileName(file)}: {Kestrel.Models.RomIdentifier.Classify(file)?.ToString() ?? "none"} / drive scan: {Kestrel.Models.RomIdentifier.Classify(file, strict: true)?.ToString() ?? "none"}"));
            return 0;
        }
        if (args.Length > 1 && args[0] == "--possible")
        {
            // `KestrelLab.exe --possible <report.txt> <files...>`: the consoles each file could be for (the picker's list).
            File.WriteAllLines(args[1], args.Skip(2).Select(file =>
                $"{Path.GetFileName(file)}: {string.Join(", ", Kestrel.Models.RomIdentifier.PossibleSystems(file))}"));
            return 0;
        }
        if (args.Length > 3 && args[0] == "--lzfse-check")
        {
            // `KestrelLab.exe --lzfse-check <report.txt> <packed> <original>...` (pairs): decodes each file the reference
            // lzfse encoder wrote and compares it with the original (the CI check for old iPhone TXLZ states).
            var lines = new List<string>();
            var failed = false;
            for (var i = 2; i + 1 < args.Length; i += 2)
            {
                var decoded = Kestrel.Emulation.AppleLzfse.Decode(File.ReadAllBytes(args[i]));
                var original = File.ReadAllBytes(args[i + 1]);
                var same = decoded != null && decoded.AsSpan().SequenceEqual(original);
                failed |= !same;
                lines.Add($"{Path.GetFileName(args[i])}: {(decoded == null ? "FAILED to decode" : same ? $"OK, {original.Length} bytes" : $"WRONG, {decoded.Length} bytes for {original.Length}")}");
            }
            File.WriteAllLines(args[1], lines);
            return failed ? 1 : 0;
        }
        if (args.Length > 1 && args[0] == "--probe")
        {
            // `KestrelLab.exe --probe <report.txt> <core dlls...>`: loads each core and says what it is (the package check).
            // Each core's file types are written beside the cores (extensions.json), for RomIdentifier.PossibleSystems.
            var lines = new List<string>();
            var failed = false;
            var extensions = new SortedDictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var dll in args.Skip(2))
            {
                try
                {
                    var core = Kestrel.Emulation.LibretroCore.Load(Path.GetFullPath(dll), Path.GetTempPath(), Path.GetTempPath());
                    lines.Add($"{Path.GetFileName(dll)}: {core.Describe()}");
                    extensions[Path.GetFileNameWithoutExtension(dll)] = core.Extensions();
                }
                catch (Exception error) { lines.Add($"{Path.GetFileName(dll)}: FAILED {error.Message}"); failed = true; }
            }
            if (args.Length > 2 && extensions.Count > 0)
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[2]))!, "extensions.json"), System.Text.Json.JsonSerializer.Serialize(extensions));
            File.WriteAllLines(args[1], lines);
            return failed ? 1 : 0;
        }
        if (args.Length > 2 && args[0] == "--pack")
        {
            // `KestrelLab.exe --pack <report.txt> <files...>`: packs each file as a large save state is packed and unpacks
            // it again (the save-state compression check): sizes, times, and whether the bytes came back the same.
            var lines = new List<string>();
            var failed = false;
            foreach (var file in args.Skip(2))
            {
                var data = File.ReadAllBytes(file);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var packed = Kestrel.Emulation.AppleLz4.Encode(data);
                var packMs = clock.ElapsedMilliseconds;
                clock.Restart();
                var back = packed == null ? data : Kestrel.Emulation.AppleLz4.Decode(packed);
                var same = back != null && back.AsSpan().SequenceEqual(data);
                failed |= !same;
                lines.Add($"{Path.GetFileName(file)}: {data.Length} -> {packed?.Length.ToString() ?? "not smaller"} bytes, pack {packMs} ms, unpack {clock.ElapsedMilliseconds} ms, {(same ? "same" : "DIFFERENT")}");
            }
            File.WriteAllLines(args[1], lines);
            return failed ? 1 : 0;
        }
        if (args.Length > 1 && args[0] == "--ra-check")
        {
            // `KestrelLab.exe --ra-check <report.txt>`: loads cores\kestrel_ra.dll and sets up RetroAchievements without
            // the network or a sign-in (the package check).
            var (ok, lines) = Kestrel.Emulation.Achievements.SelfCheck();
            File.WriteAllLines(args[1], lines);
            return ok ? 0 : 1;
        }
        if (args.Length > 1 && args[0] == "--nand-check")
        {
            // `KestrelLab.exe --nand-check <report.txt>`: decrypts and merges a made-up Wii NAND built in memory (WiiNand's
            // BootMii and folder import), and says whether cores\dolphin_libretro.dll boots NAND titles (the package check).
            return Kestrel.Emulation.WiiNand.SelfCheck(args[1]);
        }
        if (args.Length > 1 && args[0] == "--vita-pkg-check")
        {
            // `KestrelLab.exe --vita-pkg-check <report.txt>`: tells made-up PS Vita and PS3 package headers apart, reads
            // zRIFs and licence files, and pairs packages with licences, without running Vita3K (the package check).
            return Kestrel.Emulation.VitaPackages.SelfCheck(args[1]);
        }
        // `KestrelLab.exe --same-game-check <report.txt>`: made-up names told apart as the Android app does (SameGame).
        if (args.Length > 1 && args[0] == "--same-game-check") return Kestrel.Models.SameGame.SelfCheck(args[1]);
        if (args.Length > 1 && args[0] == "--verify-check")
        {
            // `KestrelLab.exe --verify-check <report.txt>`: made-up No-Intro and Redump lists and made-up games, matched
            // by CRC-32 and size (cartridges, a headered NES game, a two-track cue), mismatches and unsupported formats,
            // without the network (GameVerification, the package check).
            return Kestrel.Models.GameVerification.SelfCheck(args[1]);
        }
        if (args.Length > 1 && args[0] == "--vault-check")
        {
            // `KestrelLab.exe --vault-check <report.txt>`: made-up saves kept and put back by the save history (the
            // package check). Needs KESTREL_DATA_FOLDER set to a throwaway folder.
            return Kestrel.Models.SaveVault.SelfCheck(args[1]);
        }
        if (args.Length > 1 && args[0] == "--wiiu-content-check")
        {
            // `KestrelLab.exe --wiiu-content-check <report.txt>`: made-up Wii U updates and DLC installed for Cemu.
            // Needs KESTREL_DATA_FOLDER set to a throwaway folder.
            var lines = Kestrel.Emulation.WiiUContent.Check();
            File.WriteAllLines(args[1], lines);
            return lines.All(l => l.StartsWith("pass")) ? 0 : 1;
        }
        if (args.Length > 1 && args[0] == "--storage-check")
        {
            // `KestrelLab.exe --storage-check <report.txt>`: made-up GameCube and Wii saves found by the games' IDs,
            // exported and imported back (ConsoleSaves, the package check). Needs KESTREL_DATA_FOLDER set to a throwaway folder.
            return Kestrel.Emulation.ConsoleSaves.SelfCheck(args[1]);
        }
        if (args.Length > 1 && args[0] == "--save-import-check")
        {
            // `KestrelLab.exe --save-import-check <report.txt>`: made-up saves from other emulators scanned, matched,
            // converted and imported (SaveImport). Needs KESTREL_DATA_FOLDER set to a throwaway folder.
            return Kestrel.Models.SaveImport.SelfCheck(args[1]);
        }
        if (args.Length > 4 && args[0] == "--saves")
        {
            // `KestrelLab.exe --saves units|export|import <game file> <zip> <report.txt>`: a library game's saves.
            return Kestrel.Emulation.ConsoleSaves.Command(args[1], args[2], args[3], args[4]);
        }
        // `KestrelLab.exe --steam-check <report.txt>`: entries in a made-up Steam's list. Needs KESTREL_TEST_STEAM.
        if (args.Length > 1 && args[0] == "--steam-check") return Kestrel.Models.SteamShortcuts.Check(args[1]);
        // `KestrelLab.exe --update-check <report.txt>`: the newest release downloaded and checked, not installed.
        if (args.Length > 1 && args[0] == "--update-check") return Kestrel.Models.UpdateCheck.Check(args[1]);
        if (args.Length > 1 && args[0] == "--music-check") return Kestrel.Controller.UserMusic.SelfCheck(args[1], args.Skip(2));
        // `KestrelLab.exe --arcade-check <report.txt>`: arcade, NAOMI and Neo Geo files recognised and laid out (ArcadeCheck).
        if (args.Length > 1 && args[0] == "--arcade-check") return Kestrel.Models.ArcadeCheck.Run(args[1]);
        if (args.Length > 1 && args[0] == "--sync-check")
        {
            // `KestrelLab.exe --sync-check <report.txt>`: a made-up save synced between made-up devices, one of which is
            // then forgotten (SyncEngine, the package check). Needs KESTREL_DATA_FOLDER set to a throwaway folder.
            return Kestrel.Sync.SyncCheck.Run(args[1]);
        }
        if (args.Length > 3 && args[0] == "--verify-file")
        {
            // `KestrelLab.exe --verify-file <game> <system> <report.txt>`: checks one game file against its No-Intro or
            // Redump list (downloaded from libretro-database) without adding it to the library. Read only.
            return Kestrel.Models.GameVerification.CheckFile(args[1], args[2], args[3]);
        }
        if (args.Length > 3 && args[0] == "--shrink")
        {
            // `KestrelLab.exe --shrink <game> <system> <report.txt>`: the game page's Shrink on one disc image (RVZ or
            // CHD beside it, checked; the original to the Recycle Bin).
            return Kestrel.Emulation.DiscShrink.Command(args[1], args[2], args[3]);
        }
        if (args.Length > 2 && args[0] == "--recycle")
        {
            // `KestrelLab.exe --recycle <file> <report.txt>`: Shrink's move of an original to the Recycle Bin on its own,
            // for testing with a throwaway file: recycled, or kept with the reason (never deleted).
            var recycled = Kestrel.Emulation.DiscShrink.Recycle(new[] { args[1] }, out var why);
            File.WriteAllText(args[2], recycled ? "recycled" : "kept: " + why);
            return recycled ? 0 : 1;
        }
        if (args.Length > 1 && args[0] == "--vulkan-check")
        {
            // `KestrelLab.exe --vulkan-check <report.txt>`: whether this PC can run a Vulkan core (report only).
            var lines = new List<string>();
            var ok = Kestrel.Emulation.VulkanHost.SelfCheck(lines);
            lines.Add(ok ? "PASS" : "FAIL");
            File.WriteAllLines(args[1], lines);
            return ok ? 0 : 1;
        }
        if (args.Length > 1 && args[0] == "--play") PlayOnStart = Path.GetFullPath(args[1]);
        if (args.Length > 1 && args[0] == "--open") OpenOnStart = args[1];
        if (!Models.SingleInstance.Claim(PlayOnStart)) return 0;
        try { Models.Log.Write("Kestrel Lab " + Models.AppVersion.Full); } catch (Exception) { }
        // RetroAchievements signs in with its saved token, if there is one; with none it loads nothing.
        Kestrel.Emulation.Achievements.Start();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string path);

    /// `KestrelLab.exe --play <game file>`: opens the game in the player as soon as the window is up.
    public static string? PlayOnStart { get; private set; }
    /// `KestrelLab.exe --open <page>`: opens a Settings page at start ("Controls", "Controls:nes", "Add files"), or
    /// walks through several in turn ("Settings>Add games>Settings>Controls").
    public static string? OpenOnStart { get; private set; }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
        Name = "Kestrel Lab";
        Kestrel.Views.PadKeyboard.Install();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Nothing unexpected closes the app without a word in the log; one in a click or an async step is logged and
        // the app goes on (the library and saves are written as they change, so nothing is lost either way).
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Kestrel.Models.Log.Write("crash: " + e.ExceptionObject);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Kestrel.Models.Log.Write("unobserved: " + e.Exception.GetBaseException());
            e.SetObserved();
        };
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Kestrel.Models.Log.Write("ui error: " + e.Exception);
            e.Handled = true;
        };
        // A game the last Kestrel Lab never closed (a crash inside a core, ended in Task Manager): a crash report,
        // offered on the game's page (CrashReports.Pending). In the background: it reads Windows' crash records.
        System.Threading.Tasks.Task.Run(() =>
        {
            try { Kestrel.Emulation.CrashReports.CheckLastRun(); }
            catch (Exception error) { Kestrel.Models.Log.Write("crash reports: " + error.Message); }
        });
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
            desktop.Exit += (_, _) => Kestrel.Models.SingleInstance.Release();
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        base.OnFrameworkInitializationCompleted();
    }
}

/// `KestrelLab.exe --selftest <core.dll> <game file> <report.txt>`: runs a core headless for CI. Loads the game,
/// runs 300 frames, checks for pictures and sound, then saves, changes and restores a state.
public static class SelfTest
{
    public static int Run(string[] args)
    {
        var output = args.Length > 2 ? args[2] : "selftest.txt";
        File.WriteAllText(output, "");
        // Each line is written as it happens, so a crash inside a core still leaves the steps before it.
        var report = new Progress(output);
        var ok = false;
        try
        {
            var dll = Path.GetFullPath(args[0]);
            var game = Path.GetFullPath(args[1]);
            report.Add("core: " + LibretroCore.Describe(dll));
            var scratch = Path.Combine(Path.GetTempPath(), "kestrel-selftest");
            Directory.CreateDirectory(scratch);
            LibretroCore.Trace = report.Add;
            report.Add("loading");
            using var core = LibretroCore.Load(dll, scratch, scratch);
            report.Add("starting " + game);
            core.Start(game);
            report.Add($"av: {core.AvInfo.Geometry.BaseWidth}x{core.AvInfo.Geometry.BaseHeight} @ {core.AvInfo.Timing.Fps:0.###} fps, {core.AvInfo.Timing.SampleRate:0} Hz");
            long samples = 0;
            var audio = new short[1 << 20];
            report.Add("running");
            for (var i = 0; i < 300; i++)
            {
                core.Run();
                samples += core.TakeAudio(audio) / 2;
            }
            report.Add($"frames: serial {core.FrameSerial}, last {core.FrameWidth}x{core.FrameHeight}, aspect {core.AspectRatio:0.###}");
            lock (core.FrameLock)
            {
                if (core.FrameWidth > 0)
                {
                    var middle = core.Frame[core.FrameHeight / 2 * core.FrameWidth + core.FrameWidth / 2];
                    report.Add($"middle pixel: #{middle & 0xFFFFFF:X6}");
                    if (args.Length > 3) WriteBmp(args[3], core.Frame, core.FrameWidth, core.FrameHeight);
                }
            }
            report.Add($"audio: {samples} sample frames in 300 video frames");
            var state = core.Serialize();
            report.Add($"state: {(state == null ? "none" : state.Length + " bytes")}");
            var restored = state != null && core.Unserialize(state);
            for (var i = 0; i < 10; i++) core.Run();
            var again = state != null && core.Unserialize(state);
            report.Add($"restore: {restored}, after 10 frames: {again}");
            // Rewind: checkpoints through the history (compressed when large) come back as states the core takes.
            var rewound = true;
            if (state != null)
            {
                var history = new Kestrel.Emulation.RewindHistory();
                for (var frame = 0; frame < 4; frame++)
                {
                    core.Run();
                    history.Append(core.Serialize() ?? Array.Empty<byte>(), frame * Kestrel.Emulation.RewindHistory.Interval);
                }
                var entry = history.TakeBefore(2 * Kestrel.Emulation.RewindHistory.Interval);
                rewound = entry != null && entry.Frame == Kestrel.Emulation.RewindHistory.Interval && history.Count == 1
                    && core.Unserialize(entry.RestoreData());
                report.Add($"rewind: {(rewound ? "ok" : "failed")}{(entry?.Compressed == true ? " (compressed)" : "")}");
                // Large-state rewind: each state comes back byte for byte from the newest and the changes before it.
                var large = new Kestrel.Emulation.DeltaRewindHistory();
                var kept = new List<byte[]>();
                for (var frame = 0; frame < 5; frame++)
                {
                    for (var i = 0; i < 3; i++) core.Run();
                    var saved = core.Serialize(large.Rent);
                    if (saved == null) break;
                    kept.Add((byte[])saved.Clone());
                    large.Append(saved, frame * 10);
                }
                // The timeline's walk gives every state back too, newest first, and leaves the history as it was.
                var walked = large.Newest().Select((p, n) => p.Frame == (4 - n) * 10 && p.State().AsSpan().SequenceEqual(kept[4 - n])).ToList();
                var back = large.TakeBack(35, 25);
                var further = large.TakeBack(back?.Frame ?? 0, 0);
                var deltaOk = kept.Count == 5 && walked.Count == 5 && walked.All(same => same) && back is { Frame: 20 } && back.State.AsSpan().SequenceEqual(kept[2])
                    && further is { Frame: 0 } && further.State.AsSpan().SequenceEqual(kept[0]) && large.Count == 0
                    && core.Unserialize(further.State);
                report.Add($"rewind (large states): {(deltaOk ? "ok" : "failed")}");
                rewound &= deltaOk;
            }
            report.Add($"battery RAM: {core.SaveRam.Length} bytes");
            // A test program that never starts the sound hardware (the N64 one) makes no sound: KESTREL_SELFTEST_SILENT.
            var silentOk = System.Environment.GetEnvironmentVariable("KESTREL_SELFTEST_SILENT") == "1";
            ok = core.FrameSerial > 0 && core.FrameWidth > 0 && (samples > 0 || silentOk) && restored && again && rewound;
        }
        catch (Exception error)
        {
            report.Add("error: " + error);
        }
        report.Add(ok ? "PASS" : "FAIL");
        return ok ? 0 : 1;
    }

    /// A 32-bit top-down BMP of 0xAARRGGBB pixels (Windows opens it as is).
    private static void WriteBmp(string path, uint[] pixels, int width, int height)
    {
        using var file = new BinaryWriter(File.Create(path));
        var size = 54 + width * height * 4;
        file.Write((ushort)0x4D42); file.Write(size); file.Write(0); file.Write(54);
        file.Write(40); file.Write(width); file.Write(-height); file.Write((ushort)1); file.Write((ushort)32);
        file.Write(0); file.Write(width * height * 4); file.Write(2835); file.Write(2835); file.Write(0); file.Write(0);
        for (var i = 0; i < width * height; i++) file.Write(pixels[i]);
    }

    private sealed class Progress(string path)
    {
        public void Add(string line) => File.AppendAllText(path, line + Environment.NewLine);
    }
}
