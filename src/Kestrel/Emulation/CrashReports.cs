using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// What Kestrel Lab knew when a game stopped with an error, froze and was ended, or was running when the app closed
/// unexpectedly (the iPhone's CrashReport.swift). Kept in the data folder's Crash Reports (the last `Limit`) and only
/// ever sent by the player themselves. A report never holds key, BIOS or firmware contents, account names or e-mail
/// addresses, and paths are made relative (Clean).
public sealed class CrashReport
{
    public sealed record Field(string Label, string Value);
    public sealed record LogPart(string Name, string Text);

    public enum Kind
    {
        /// The game's thread stopped on an error.
        gameStopped,
        /// The game froze (EmulationWatchdog) and the player ended it.
        frozen,
        /// Kestrel Lab closed while the game was running, or was ended from outside (a crash inside a core, the
        /// window ended in Task Manager).
        unexpectedClose,
    }

    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Date { get; set; } = DateTime.Now;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public Kind What { get; set; }
    public Guid GameId { get; set; }
    public string GameTitle { get; set; } = "";
    public string Console { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Details { get; set; }
    public DateTime? PlayStarted { get; set; }
    /// File name, extension, size and the disc or title ID where Kestrel Lab knows it.
    public List<Field> Game { get; set; } = new();
    /// The core and its version, the app's version.
    public List<Field> Engine { get; set; } = new();
    public List<Field> Device { get; set; } = new();
    /// The game's core options, cheats, online play, hardcore.
    public List<Field> Settings { get; set; } = new();
    /// Installed or not, per key, BIOS or firmware the console uses. Never the contents.
    public List<Field> SystemFiles { get; set; } = new();
    public List<LogPart> Logs { get; set; } = new();
    /// The app still offers it once (a note on the game's page, say), until MarkOffered.
    public bool OfferPending { get; set; } = true;

    /// A sentence for the list.
    public string Headline => What switch
    {
        Kind.gameStopped => "The game stopped with an error",
        Kind.frozen => "The game froze and was ended",
        _ => "Kestrel Lab closed unexpectedly during the game",
    };

    public string Subject => $"Kestrel Lab crash report: {GameTitle} ({Console})";

    /// Everything but the logs.
    public string Summary
    {
        get
        {
            var lines = new List<string> { "Kestrel Lab crash report", "What happened: " + Headline, "Date: " + DateText(Date) };
            if (PlayStarted is { } started) lines.Add("Game started: " + DateText(started));
            lines.Add("Report ID: " + Id);
            lines.Add("");
            lines.Add("Game: " + GameTitle);
            lines.Add("Console: " + Console);
            foreach (var item in Game.Concat(Engine)) lines.Add($"{item.Label}: {item.Value}");
            lines.Add("");
            lines.Add("Message: " + Message);
            if (!string.IsNullOrEmpty(Details)) { lines.Add("Details:"); lines.Add(Details); }
            void Section(string title, List<Field> fields)
            {
                if (fields.Count == 0) return;
                lines.Add("");
                lines.Add($"— {title} —");
                foreach (var item in fields) lines.Add($"{item.Label}: {item.Value}");
            }
            Section("PC", Device);
            Section("Game settings", Settings);
            Section("System files (installed or not; contents never included)", SystemFiles);
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// The whole report as plain text: the summary, then each log.
    public string Text
    {
        get
        {
            var parts = new List<string> { Summary };
            foreach (var log in Logs) parts.Add($"=== {log.Name} ==={Environment.NewLine}{log.Text}");
            if (Logs.Count == 0) parts.Add("=== Logs ===" + Environment.NewLine + "No log was available.");
            return string.Join(Environment.NewLine + Environment.NewLine, parts);
        }
    }

    public static string DateText(DateTime date) => date.ToString("yyyy-MM-dd HH:mm:ss zzz", System.Globalization.CultureInfo.InvariantCulture);
}

/// The reports kept in the data folder, the "a game is running" record that finds unexpected closes, and the restart a
/// frozen game needs. Safe from any thread.
public static class CrashReports
{
    /// Reports kept; the oldest go first.
    public const int Limit = 30;
    /// Log lines kept in a report.
    public const int LogLines = 300;

    public static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Crash Reports"));
    private static string RunningFile => Path.Combine(AppPaths.Logs, "running.json");
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// A report was added (on the thread that added it).
    public static event Action<CrashReport>? Added;

    /// Newest first.
    public static List<CrashReport> All()
    {
        lock (Gate)
        {
            var reports = new List<CrashReport>();
            foreach (var file in Directory.GetFiles(Folder, "*.json"))
            {
                try { if (JsonSerializer.Deserialize<CrashReport>(File.ReadAllText(file), Json) is { } report) reports.Add(report); }
                catch (Exception error) { Log.Write($"crash reports: {Path.GetFileName(file)}: {error.Message}"); }
            }
            return reports.OrderByDescending(report => report.Date).ToList();
        }
    }

    public static CrashReport? Find(Guid id) => All().FirstOrDefault(report => report.Id == id);

    private static string FileOf(CrashReport report) => Path.Combine(Folder, $"{report.Date:yyyyMMdd-HHmmss}-{report.Id.ToString()[..8]}.json");

    public static void Save(CrashReport report)
    {
        lock (Gate)
        {
            foreach (var old in Directory.GetFiles(Folder, $"*-{report.Id.ToString()[..8]}.json")) File.Delete(old);
            AtomicFile.Write(FileOf(report), Encoding.UTF8.GetBytes(JsonSerializer.Serialize(report, Json)));
            // An old iPhone game's report carries touchHLE's own log, cleaned like the rest.
            Directory.CreateDirectory(Path.GetDirectoryName(TouchHleLogFile)!);
            File.WriteAllText(TouchHleLogFile, "touchHLE self-check line from " + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + @"\Games" + Environment.NewLine);
            var iphone = new Game { Id = Guid.NewGuid(), Title = "Self-check App", System = GameSystem.iphoneOS, Path = game.Path };
            var hosted = HostedStopped(iphone, "touchHLE", "the app stopped", DateTime.Now.AddMinutes(-1));
            Expect(hosted.Logs.Any(part => part.Name.StartsWith("touchHLE", StringComparison.Ordinal) && part.Text.Contains("self-check line")
                && !part.Text.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase)),
                "an old iPhone game's report has touchHLE's log, without personal paths");
            Expect(Pending(iphone.Id).Count == 1, "a hosted game's report is kept and offered");
            MarkOffered(hosted.Id);
            File.Delete(TouchHleLogFile);

            // Only the newest Limit are kept.
            foreach (var extra in Directory.GetFiles(Folder, "*.json").OrderByDescending(name => name, StringComparer.Ordinal).Skip(Limit))
                try { File.Delete(extra); } catch (IOException) { }
        }
    }

    private static void Add(CrashReport report)
    {
        try
        {
            Save(report);
            Log.Write($"crash report {report.Id}: {report.Headline} ({report.GameTitle}, {report.Console})");
            Added?.Invoke(report);
        }
        catch (Exception error) { Log.Write("crash reports: couldn't keep a report: " + error.Message); }
    }

    public static void Delete(Guid id)
    {
        lock (Gate) foreach (var file in Directory.GetFiles(Folder, $"*-{id.ToString()[..8]}.json")) File.Delete(file);
    }

    public static void DeleteAll()
    {
        lock (Gate) foreach (var file in Directory.GetFiles(Folder, "*.json")) File.Delete(file);
    }

    /// The report has been offered (or looked at): it isn't offered again.
    public static void MarkOffered(Guid id)
    {
        if (Find(id) is { OfferPending: true } report) { report.OfferPending = false; Save(report); }
    }

    /// Reports still to offer, newest first (for a game: pass its id).
    public static List<CrashReport> Pending(Guid? game = null) => All().Where(report => report.OfferPending && (game == null || report.GameId == game)).ToList();

    // MARK: The running record

    /// What a running game leaves behind if the app never gets to close it.
    public sealed class Running
    {
        public Guid GameId { get; set; }
        public string Title { get; set; } = "";
        public GameSystem System { get; set; }
        public string Path { get; set; } = "";
        public long SizeBytes { get; set; }
        public string? MediaId { get; set; }
        public string Core { get; set; } = "";
        public string CoreVersion { get; set; } = "";
        public DateTime Started { get; set; }
        public int ProcessId { get; set; }
        /// The watchdog saw it frozen (what it saw).
        public string? Frozen { get; set; }
        public bool Online { get; set; }
        public int CheatsOn { get; set; }
    }

    /// A game started: the record is written (EmulatorSession).
    public static void GameStarted(Game game, string core, string coreVersion, bool online)
    {
        var running = new Running
        {
            GameId = game.Id, Title = game.DisplayTitle, System = game.System, Path = game.Path, SizeBytes = SizeOf(game),
            MediaId = game.MediaId, Core = core, CoreVersion = coreVersion, Started = DateTime.Now, ProcessId = Environment.ProcessId,
            Online = online, CheatsOn = SafeCheats(game.Id),
        };
        WriteRunning(running);
    }

    /// The watchdog saw the game frozen (null: it moves again): noted in the record, so an app ended in Task Manager
    /// says so next time.
    public static void GameFroze(string? what)
    {
        lock (Gate)
        {
            if (ReadRunning() is not { } running) return;
            running.Frozen = what;
            WriteRunning(running);
        }
    }

    /// The game closed (normally, on an error, or ended while frozen): the record goes.
    public static void GameClosed()
    {
        lock (Gate) try { File.Delete(RunningFile); } catch (IOException) { }
    }

    private static Running? ReadRunning()
    {
        try { return File.Exists(RunningFile) ? JsonSerializer.Deserialize<Running>(File.ReadAllText(RunningFile), Json) : null; }
        catch (Exception) { return null; }
    }

    private static void WriteRunning(Running running)
    {
        lock (Gate)
            try { AtomicFile.Write(RunningFile, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(running, Json))); }
            catch (Exception error) { Log.Write("crash reports: " + error.Message); }
    }

    /// At start-up: a record left by a game in a Kestrel Lab that's no longer running becomes an unexpected-close
    /// report. `until`: where its log stops (this Kestrel Lab's start). Returns it, or null.
    public static CrashReport? CheckLastRun(DateTime? until = null)
    {
        Running? left;
        lock (Gate)
        {
            left = ReadRunning();
            if (left == null) return null;
            if (left.ProcessId == Environment.ProcessId) return null;
            // Another Kestrel Lab is still playing it.
            try
            {
                using var other = Process.GetProcessById(left.ProcessId);
                if (!other.HasExited && other.ProcessName.Equals(Process.GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase)) return null;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            try { File.Delete(RunningFile); } catch (IOException) { }
        }
        var game = new Game { Id = left.GameId, Title = left.Title, System = left.System, Path = left.Path, SizeBytes = left.SizeBytes, MediaId = left.MediaId };
        var windows = WindowsCrashEvents(left.Started);
        var message = left.Frozen != null
            ? "The game had frozen (" + left.Frozen + ") and Kestrel Lab was then closed or ended."
            : windows.Count > 0 ? "Kestrel Lab stopped during the game; Windows recorded a crash (below)."
            : "Kestrel Lab closed while the game was running, without closing the game first.";
        var report = Make(CrashReport.Kind.unexpectedClose, game, left.Core, left.CoreVersion, message, null, left.Started,
            online: left.Online, cheatsOn: left.CheatsOn, until: until ?? Process.GetCurrentProcess().StartTime);
        if (windows.Count > 0) report.Logs.Insert(0, new CrashReport.LogPart("Windows' record of the crash (Event Viewer, Application)", Clean(string.Join(Environment.NewLine + Environment.NewLine, windows), game)));
        Add(report);
        return report;
    }

    // MARK: Making reports

    /// The game's thread stopped on an error (EmulatorSession).
    public static void GameStopped(Game game, string core, string coreVersion, Exception error, DateTime started, bool online)
    {
        GameClosed();
        Add(Make(CrashReport.Kind.gameStopped, game, core, coreVersion, error.Message, error.ToString(), started, online, SafeCheats(game.Id)));
    }

    /// The game froze and the player ended it (EmulatorSession.EndFrozen).
    public static CrashReport GameFrozen(Game game, string core, string coreVersion, string what, DateTime started, bool online)
    {
        GameClosed();
        var report = Make(CrashReport.Kind.frozen, game, core, coreVersion, "The game stopped making frames: the emulation thread was " + what + ".",
            null, started, online, SafeCheats(game.Id));
        Add(report);
        return report;
    }

    public static CrashReport Make(CrashReport.Kind kind, Game game, string core, string coreVersion, string message, string? details,
        DateTime? started, bool online, int cheatsOn, DateTime? until = null)
    {
        var name = Path.GetFileName(game.Path);
        var ext = Path.GetExtension(game.Path);
        var report = new CrashReport
        {
            What = kind, GameId = game.Id, GameTitle = game.DisplayTitle, Console = game.System.Name(), PlayStarted = started,
            Message = Clean(message, game), Details = details != null ? Clean(details, game) : null,
        };
        report.Game.Add(new("File", Clean(name, game)));
        report.Game.Add(new("Extension", ext.Length > 0 ? ext.ToLowerInvariant() : "none"));
        var size = SizeOf(game);
        report.Game.Add(new("Size", $"{size / 1048576.0:0.#} MB ({size} bytes)"));
        if (!string.IsNullOrEmpty(game.MediaId)) report.Game.Add(new("Disc or title ID", game.MediaId));
        report.Engine.Add(new("Core", string.IsNullOrEmpty(coreVersion) ? core : $"{core} ({coreVersion})"));
        report.Engine.Add(new("Kestrel Lab", AppVersion.Display + (AppVersion.Commit is string commit ? $", {commit}" : "")));
        report.Device.AddRange(DeviceFields());
        try
        {
            foreach (var (key, value) in GamePreferences.For(game.Id).CoreOptions(game).OrderBy(item => item.Key, StringComparer.Ordinal))
                report.Settings.Add(new(key, Clean(value, game)));
        }
        catch (Exception error) { report.Settings.Add(new("Core options", "couldn't be read: " + error.Message)); }
        report.Settings.Add(new("Cheats on", cheatsOn.ToString()));
        report.Settings.Add(new("Online play", online ? "on" : "off"));
        try { report.Settings.Add(new("RetroAchievements hardcore", Achievements.BlocksAssists ? "on" : "off")); } catch (Exception) { }
        foreach (var file in SystemFile.All.Where(file => file.System == game.System))
        {
            var installed = false;
            try { installed = file.Installed.Count > 0; } catch (Exception) { }
            report.SystemFiles.Add(new(file.Title, installed ? "installed" : "not installed"));
        }
        if (LogSince(started, until) is { Length: > 0 } log)
            report.Logs.Add(new($"Kestrel Lab's log while the game ran (last {LogLines} lines at most)", Clean(log, game)));
        // An old iPhone game: touchHLE's own log says what the game asked for that it couldn't do.
        if (game.System == GameSystem.iphoneOS && TouchHleLog(started) is { Length: > 0 } touch)
            report.Logs.Add(new($"touchHLE's log (last {LogLines} lines at most)", Clean(touch, game)));
        return report;
    }

    /// touchHLE's Log.txt, in its working folder (ExternalEmulator: Emulators\touchHLE).
    public static string TouchHleLogFile => Path.Combine(AppPaths.Root, "Emulators", ExternalEmulator.TouchHle.Name, "Log.txt");

    /// The end of touchHLE's log when it was written since `since` (it starts again each run), else null.
    private static string? TouchHleLog(DateTime? since)
    {
        try
        {
            var file = new FileInfo(TouchHleLogFile);
            if (!file.Exists || since is { } start && file.LastWriteTime < start.AddSeconds(-2)) return null;
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 1 << 20) stream.Seek(-(1 << 20), SeekOrigin.End);
            using var reader = new StreamReader(stream);
            var lines = new List<string>();
            string? line;
            while ((line = reader.ReadLine()) != null) lines.Add(line);
            return string.Join(Environment.NewLine, lines.TakeLast(LogLines));
        }
        catch (Exception error) { return "touchHLE's log couldn't be read: " + error.Message; }
    }

    /// A game in another emulator's window (touchHLE, Xenia, RPCS3 and the rest) ended with an error
    /// (HostedPlayerWindow): kept as a report, with the emulator's own log where Kestrel Lab knows it.
    public static CrashReport HostedStopped(Game game, string emulator, string why, DateTime started)
    {
        var report = Make(CrashReport.Kind.gameStopped, game, emulator, "", why, null, started, online: false, cheatsOn: 0);
        Add(report);
        return report;
    }

    /// The library's size, or the file's own (a game opened straight from a file has none).
    private static long SizeOf(Game game)
    {
        if (game.SizeBytes > 0) return game.SizeBytes;
        try { return File.Exists(game.Path) ? new FileInfo(game.Path).Length : 0; } catch (Exception) { return 0; }
    }

    private static int SafeCheats(Guid game)
    {
        try { return GameCheats.For(game).Count(cheat => cheat.Enabled); } catch (Exception) { return 0; }
    }

    public static IEnumerable<CrashReport.Field> DeviceFields()
    {
        var fields = new List<CrashReport.Field> { new("Windows", RuntimeInformation.OSDescription + " " + RuntimeInformation.OSArchitecture) };
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var cpu = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                if (cpu?.GetValue("ProcessorNameString") is string processor) fields.Add(new("Processor", processor.Trim() + $" ({Environment.ProcessorCount} threads)"));
            }
            catch (Exception) { }
            try
            {
                using var adapters = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                foreach (var key in adapters?.GetSubKeyNames().Where(name => name.Length == 4 && name.All(char.IsAsciiDigit)) ?? Enumerable.Empty<string>())
                {
                    using var adapter = adapters!.OpenSubKey(key);
                    if (adapter?.GetValue("DriverDesc") is string gpu)
                        fields.Add(new("Graphics", gpu + (adapter.GetValue("DriverVersion") is string version ? $" (driver {version})" : "")));
                }
            }
            catch (Exception) { }
        }
        fields.Add(new("Memory", $"{GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024):0.#} GB"));
        return fields;
    }

    /// The log lines from `since` (to `until`), the last LogLines of them.
    private static string LogSince(DateTime? since, DateTime? until)
    {
        try
        {
            var lines = new List<string>();
            foreach (var name in new[] { "kestrel.old.log", "kestrel.log" })
            {
                var file = Path.Combine(AppPaths.Logs, name);
                if (!File.Exists(file)) continue;
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                // The last 2 MB is plenty for one game.
                if (stream.Length > 2 << 20) stream.Seek(-(2 << 20), SeekOrigin.End);
                using var reader = new StreamReader(stream);
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length >= 23 && DateTime.TryParseExact(line[..23], "yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.None, out var when))
                    {
                        if (since is { } start && when < start.AddSeconds(-2)) continue;
                        if (until is { } end && when > end) continue;
                    }
                    else if (lines.Count == 0) continue;
                    lines.Add(line);
                }
            }
            return string.Join(Environment.NewLine, lines.TakeLast(LogLines));
        }
        catch (Exception error) { return "The log couldn't be read: " + error.Message; }
    }

    /// Windows' own records of Kestrel Lab ending (Application Error, .NET Runtime) since `since`: which module failed and how.
    private static List<string> WindowsCrashEvents(DateTime since)
    {
        var found = new List<string>();
        if (!OperatingSystem.IsWindows()) return found;
        try
        {
            var exe = Path.GetFileName(Environment.ProcessPath ?? "KestrelLab.exe");
            var info = new ProcessStartInfo("wevtutil.exe")
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var argument in new[] { "qe", "Application", "/q:*[System[Provider[@Name='Application Error' or @Name='.NET Runtime' or @Name='Windows Error Reporting']]]", "/c:30", "/rd:true", "/f:text" })
                info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            if (process == null) return found;
            var text = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(8000)) { try { process.Kill(); } catch (Exception) { } return found; }
            foreach (var block in Regex.Split(text.Result, @"(?=^Event\[\d+\]:)", RegexOptions.Multiline))
            {
                if (!block.Contains(exe, StringComparison.OrdinalIgnoreCase)) continue;
                var date = Regex.Match(block, @"Date:\s*(\S+)");
                if (date.Success && DateTime.TryParse(date.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var when) && when.ToLocalTime() < since.AddSeconds(-2)) continue;
                var lines = block.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).Take(40);
                found.Add(string.Join(Environment.NewLine, lines));
                if (found.Count == 3) break;
            }
        }
        catch (Exception error) { found.Add("Windows' crash records couldn't be read: " + error.Message); }
        return found;
    }

    /// Takes the player's own details out of text for a report: the data folder, the game's folder, the app's folder
    /// and the user's profile become placeholders, and anything like an e-mail address is removed.
    public static string Clean(string text, Game? game = null)
    {
        var replacements = new List<(string from, string to)>();
        void Add(string? path, string to)
        {
            if (string.IsNullOrEmpty(path)) return;
            var trimmed = path.TrimEnd('\\', '/');
            if (trimmed.Length >= 3) replacements.Add((trimmed, to));
        }
        Add(AppPaths.Root, "<data folder>");
        if (game != null) Add(Path.GetDirectoryName(game.Path), "<game folder>");
        Add(AppContext.BaseDirectory, "<app folder>");
        Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "<user folder>");
        foreach (var (from, to) in replacements.OrderByDescending(item => item.from.Length))
        {
            text = text.Replace(from, to, StringComparison.OrdinalIgnoreCase);
            text = text.Replace(from.Replace('\\', '/'), to, StringComparison.OrdinalIgnoreCase);
        }
        // Any other user's folder, and e-mail addresses.
        text = Regex.Replace(text, @"([A-Za-z]:[\\/]Users[\\/])[^\\/\r\n""]+", "$1<user>", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", "<e-mail address>");
        return text;
    }

    // MARK: Restart

    /// Ends a frozen Kestrel Lab and opens it again: a core that froze can't be unloaded, and its thread can't be
    /// stopped, so a fresh copy of the app is the only way to play on. The library, settings and saves are already
    /// written as they change; call this only after EmulatorSession.EndFrozen kept the game's save.
    public static void RestartApp()
    {
        try
        {
            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "KestrelLab.exe");
            SingleInstance.Release();
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
            Log.Write("restart: a new Kestrel Lab was started; this one ends");
        }
        catch (Exception error) { Log.Write("restart: couldn't start Kestrel Lab again: " + error.Message); }
        // Ended outright: a normal exit would wait on the frozen core (its DLL can't be let go of).
        Process.GetCurrentProcess().Kill();
    }

    // MARK: Self-check

    /// `KestrelLab.exe --crash-check <report.txt>`: the watchdog catches a frozen loop and sees it move again; a game
    /// left running becomes an unexpected-close report; reports keep no personal paths; the store keeps the newest.
    public static int SelfCheck(string reportPath)
    {
        var output = new StringBuilder();
        var failed = 0;
        void Expect(bool ok, string what)
        {
            output.AppendLine((ok ? "ok   " : "FAIL ") + what);
            if (!ok) failed++;
        }
        try
        {
            // How does it run? (FrameRateLog): the first seconds left out, too short makes no record, median and 5th percentile.
            Expect(FrameRateLog.Summarize(Enumerable.Repeat(60.0, 25).ToList()) == null, "a 25-second session makes no frame-rate record");
            var readings = Enumerable.Repeat(5.0, 10).Concat(Enumerable.Range(0, 100).Select(i => i < 10 ? 30.0 : 60.0)).ToList();
            Expect(FrameRateLog.Summarize(readings) is { Typical: 60, Lowest: 30, Seconds: 100 }, "frame rate: usually 60, lowest 30, loading seconds left out");
            // N64 texture packs go under the cartridge's header name, read in any byte order.
            var rom = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, "kestrel-selfcheck-" + Guid.NewGuid().ToString("N") + ".v64");
            var header = new byte[0x40];
            header[0] = 0x80; header[1] = 0x37; header[2] = 0x12; header[3] = 0x40;
            Encoding.ASCII.GetBytes("SUPER MARIO 64      ").CopyTo(header, 0x20);
            for (var i = 0; i < header.Length; i += 2) (header[i], header[i + 1]) = (header[i + 1], header[i]);
            File.WriteAllBytes(rom, header);
            Expect(TexturePacks.N64HeaderName(rom) == "SUPER MARIO 64", "an N64 pack name is read from a byte-swapped cartridge");
            File.Delete(rom);

            // The watchdog: a loop that turns, then stops, then turns again.
            var stalls = new List<EmulationWatchdog.Stall>();
            var recovered = 0;
            using (var watchdog = new EmulationWatchdog(() => "self-check", null) { StallSeconds = 2, FirstFrameSeconds = 2 })
            {
                watchdog.Stalled += stall => { lock (stalls) stalls.Add(stall); };
                watchdog.Recovered += seconds => recovered = seconds;
                var stop = DateTime.UtcNow.AddSeconds(2.5);
                while (DateTime.UtcNow < stop) { watchdog.Mark(EmulationWatchdog.Stage.core, newLoop: true, frame: true); Thread.Sleep(16); }
                Expect(stalls.Count == 0 && !watchdog.Frozen, "a game making frames isn't frozen");
                watchdog.Mark(EmulationWatchdog.Stage.core);
                Thread.Sleep(4500);
                Expect(stalls.Count == 1 && stalls[0] == EmulationWatchdog.Stall.noFrames && watchdog.Frozen, "a game stuck in its core is caught (once)");
                Expect(watchdog.Snapshot.StartsWith("inside the core", StringComparison.Ordinal), "the report says where it was stuck: " + watchdog.Snapshot);
                var moving = DateTime.UtcNow.AddSeconds(2.2);
                while (DateTime.UtcNow < moving) { watchdog.Mark(EmulationWatchdog.Stage.core, newLoop: true, frame: true); Thread.Sleep(16); }
                Expect(!watchdog.Frozen && recovered >= 2, $"it moving again is noticed (after {recovered} s)");
                watchdog.Mark(EmulationWatchdog.Stage.paused, newLoop: true);
                for (var i = 0; i < 300; i++) { watchdog.Mark(EmulationWatchdog.Stage.paused, newLoop: true); Thread.Sleep(10); }
                Expect(stalls.Count == 1, "a paused game isn't frozen");
            }

            // A game left running by a Kestrel Lab that's gone: an unexpected-close report at the next start.
            var game = new Game
            {
                Id = Guid.NewGuid(), Title = "Self-check Game", System = GameSystem.nes, SizeBytes = 40976, MediaId = "TEST-01",
                Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "NES", "Self-check Game.nes"),
            };
            Log.Write($"self-check: a line in the game's log from {Path.GetDirectoryName(game.Path)} for player@example.com");
            GameStarted(game, "mesen_libretro", "0.9.9", online: false);
            var running = ReadRunning()!;
            Expect(running.GameId == game.Id && running.ProcessId == Environment.ProcessId, "a running game is recorded");
            Expect(CheckLastRun() == null && File.Exists(RunningFile), "the game this Kestrel Lab is playing isn't a crash");
            running.ProcessId = FreeProcessId();
            running.Started = DateTime.Now.AddSeconds(-1);
            WriteRunning(running);
            GameFroze("inside the core, running a frame for 12 s");
            var report = CheckLastRun(DateTime.Now.AddSeconds(5));
            Expect(report is { What: CrashReport.Kind.unexpectedClose } && report.GameId == game.Id && !File.Exists(RunningFile),
                "a game left running by an app that's gone becomes a report: " + report?.Message);
            Expect(report?.Message.Contains("frozen", StringComparison.Ordinal) == true, "the report says the game had frozen");
            var text = report?.Text ?? "";
            Expect(text.Contains("Self-check Game.nes") && text.Contains(".nes") && text.Contains("TEST-01") && text.Contains("mesen_libretro (0.9.9)"),
                "the report names the file, its ID and the core");
            Expect(text.Contains("<game folder>") && !text.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase)
                && !text.Contains("player@example.com"), "no personal paths or e-mail addresses in the report");
            Expect(text.Contains("— PC —") && text.Contains("Windows:"), "the PC is described");
            Expect(All().Any(saved => saved.Id == report!.Id) && Pending(game.Id).Count == 1, "the report is kept and offered once");
            MarkOffered(report!.Id);
            Expect(Pending(game.Id).Count == 0, "an offered report isn't offered again");
            Expect(CheckLastRun() == null, "the same record isn't reported twice");

            // The game stopped on an error; a frozen game the player ended.
            GameStarted(game, "mesen_libretro", "0.9.9", online: true);
            GameStopped(game, "mesen_libretro", "0.9.9", new InvalidOperationException("the core said no"), DateTime.Now, online: true);
            Expect(!File.Exists(RunningFile) && All().Any(saved => saved.What == CrashReport.Kind.gameStopped && saved.Message == "the core said no"
                && saved.Settings.Any(field => field.Label == "Online play" && field.Value == "on")), "a game stopped on an error is reported");
            var frozen = GameFrozen(game, "mesen_libretro", "0.9.9", "inside the core, running a frame for 10 s", DateTime.Now, online: false);
            Expect(frozen.What == CrashReport.Kind.frozen && frozen.Headline.Contains("froze"), "an ended frozen game is reported");

            // Only the newest Limit are kept.
            for (var i = 0; i < Limit + 3; i++)
                Save(new CrashReport { What = CrashReport.Kind.gameStopped, GameTitle = "Filler", Date = DateTime.Now.AddMinutes(-100 + i) });
            Expect(Directory.GetFiles(Folder, "*.json").Length == Limit, $"the newest {Limit} reports are kept");
            Delete(frozen.Id);
            Expect(Find(frozen.Id) == null, "a report can be deleted");
            DeleteAll();
            Expect(All().Count == 0, "and all of them");
        }
        catch (Exception error)
        {
            output.AppendLine("FAIL threw: " + error);
            failed++;
        }
        output.AppendLine(failed == 0 ? "PASS" : $"{failed} failed");
        File.WriteAllText(reportPath, output.ToString());
        return failed == 0 ? 0 : 1;
    }

    /// A process ID no program is using now.
    private static int FreeProcessId()
    {
        for (var id = 999_999; id > 900_000; id -= 4)
        {
            try { using var process = Process.GetProcessById(id); }
            catch (ArgumentException) { return id; }
        }
        return 999_999;
    }
}
