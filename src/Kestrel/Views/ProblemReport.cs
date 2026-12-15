using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// What a problem report starts from (the iPhone's ProblemReportContext): nothing yet (Settings, Help), a game's page,
/// or a saved crash report (a game's problem card, a crash report's page).
public sealed record ProblemContext(GameSystem? System, string Game, string Message, CrashReport? Crash)
{
    public static ProblemContext General(GameSystem? system = null, string game = "") => new(system, game, "", null);

    public static ProblemContext From(CrashReport report)
    {
        var system = Enum.GetValues<GameSystem>().Cast<GameSystem?>().FirstOrDefault(s => s!.Value.Name() == report.Console);
        var message = report.What == CrashReport.Kind.unexpectedClose ? "Kestrel Lab closed unexpectedly during the game" : report.Message;
        return new(system, report.GameTitle, message, report);
    }
}

/// A finished report and how it leaves the PC (the iPhone's ProblemReportMessage, MailComposer and its fallbacks). The
/// email is written in the player's own mail program, with the files attached where Windows lets a program do that
/// (Simple MAPI: Outlook, Thunderbird and others). Otherwise it opens as a mail link and File Explorer shows the files
/// to attach by hand. Nothing is sent by Kestrel Lab itself.
public static class ProblemReportMail
{
    /// Lines kept from Kestrel Lab's own log (iOS ProblemReportMessage.logLines).
    public const int LogLines = 200;

    public sealed record Message(string Subject, string Body, IReadOnlyList<string> Attachments);

    /// Where the files to attach are written; the newest few reports' files are kept.
    public static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Problem Reports"));

    /// Kestrel Lab's recent log lines, with paths and e-mail addresses taken out (CrashReports.Clean).
    public static string RecentLog() => CrashReports.Clean(Tail(Path.Combine(AppPaths.Logs, "kestrel.log"), LogLines));

    /// touchHLE's own log (Log.txt in its folder), cleaned, or null when it has none yet.
    public static string? TouchHleLog() => File.Exists(CrashReports.TouchHleLogFile) ? CrashReports.Clean(Tail(CrashReports.TouchHleLogFile, LogLines)) : null;

    /// The last `lines` lines of a text file that may be open for writing.
    public static string Tail(string path, int lines)
    {
        try
        {
            if (!File.Exists(path)) return "";
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 1 << 20) stream.Seek(-(1 << 20), SeekOrigin.End);
            using var reader = new StreamReader(stream);
            var all = new List<string>();
            string? line;
            while ((line = reader.ReadLine()) != null) all.Add(line);
            return string.Join(Environment.NewLine, all.TakeLast(lines));
        }
        catch (Exception error) { return "The log couldn't be read: " + error.Message; }
    }

    public static Message Compose(ProblemContext context, GameSystem? system, string game, string error, string note, bool attachLog, string details, string log)
    {
        var trimmedNote = note.Trim();
        var trimmedGame = game.Trim();
        var trimmedError = error.Trim();
        var lines = new List<string> { "What happened:", trimmedNote.Length == 0 ? "(not filled in)" : trimmedNote, "", "— Problem report —" };
        lines.Add("Console: " + (system?.Name() ?? context.Crash?.Console ?? "Other"));
        lines.Add("Game: " + (trimmedGame.Length == 0 ? "not given" : trimmedGame));
        if (trimmedError.Length > 0) lines.Add("Error: " + trimmedError);
        lines.Add("Log attached: " + (attachLog ? "yes" : "no"));
        lines.Add("");
        lines.Add("— Details, to help with the reply —");
        lines.Add(details);
        var files = new List<string>();
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string Write(string name, string text)
        {
            var path = Path.Combine(Folder, $"{stamp} {name}");
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return path;
        }
        string subject;
        if (context.Crash is { } crash)
        {
            subject = crash.Subject;
            lines.Add("");
            lines.Add("— Crash report —");
            lines.Add(crash.Summary);
            if (attachLog) files.Add(Write("kestrel-lab-crash-report.txt", crash.Subject + Environment.NewLine + Environment.NewLine + crash.Text));
        }
        else
        {
            subject = $"Kestrel Lab for Windows problem report ({AppVersion.Full})";
            if (attachLog)
            {
                if (log.Length > 0) files.Add(Write("kestrel-lab-log.txt", log));
                if (system == GameSystem.iphoneOS && TouchHleLog() is { Length: > 0 } touch) files.Add(Write("touchhle-log.txt", touch));
            }
        }
        // Only the newest reports' files are kept.
        try
        {
            foreach (var old in Directory.GetFiles(Folder).OrderByDescending(name => name, StringComparer.Ordinal).Skip(12))
                try { File.Delete(old); } catch (IOException) { }
        }
        catch (Exception) { }
        return new Message(subject, string.Join("\n", lines), files);
    }

    /// The report as one text, to paste anywhere.
    public static string AsText(Message message) => DeveloperContact.Email + "\n\n" + message.Subject + "\n\n" + message.Body;

    /// Opens the email in the player's mail program. Returns a sentence for a toast when the files have to be attached by
    /// hand, or null.
    public static async Task<string?> SendAsync(Message message)
    {
        if (message.Attachments.Count > 0 && SimpleMapi.HasClient())
        {
            var result = await SimpleMapi.SendAsync(DeveloperContact.Email, message.Subject, message.Body, message.Attachments);
            // Written in the mail program (sent or not), or closed there by the player.
            if (result is 0 or 1) return null;
            Log.Write($"problem report: the mail program refused the email ({result}); opening a mail link instead");
        }
        var body = message.Body.Length > 1800 ? message.Body[..1800] + "\n…" : message.Body;
        if (message.Attachments.Count > 0)
            body = "(Please attach the file" + (message.Attachments.Count > 1 ? "s" : "") + " shown in File Explorer: "
                + string.Join(", ", message.Attachments.Select(Path.GetFileName)) + ")\n\n" + body;
        Process.Start(new ProcessStartInfo($"mailto:{DeveloperContact.Email}?subject={Uri.EscapeDataString(message.Subject)}&body={Uri.EscapeDataString(body)}") { UseShellExecute = true });
        if (message.Attachments.Count == 0) return null;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{message.Attachments[0]}\"") { UseShellExecute = true }); }
        catch (Exception error) { Log.Write("problem report: " + error.Message); }
        return message.Attachments.Count > 1 ? "Attach the files File Explorer shows to the email" : "Attach the file File Explorer shows to the email";
    }
}

/// Windows' Simple MAPI: an email with attachments, opened in the default mail program for the player to send.
internal static class SimpleMapi
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiMessageW
    {
        public uint Reserved;
        public string? Subject;
        public string? NoteText;
        public string? MessageType;
        public string? DateReceived;
        public string? ConversationId;
        public uint Flags;
        public IntPtr Originator;
        public uint RecipCount;
        public IntPtr Recips;
        public uint FileCount;
        public IntPtr Files;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiRecipDescW
    {
        public uint Reserved;
        public uint RecipClass;
        public string? Name;
        public string? Address;
        public uint EntryIdSize;
        public IntPtr EntryId;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiFileDescW
    {
        public uint Reserved;
        public uint Flags;
        public uint Position;
        public string? PathName;
        public string? FileName;
        public IntPtr FileType;
    }

    [DllImport("mapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "MAPISendMailW")]
    private static extern uint MAPISendMailW(IntPtr session, IntPtr uiParam, ref MapiMessageW message, uint flags, uint reserved);

    private const uint LogonUi = 0x1, Dialog = 0x8, To = 1;

    /// True when Windows names a default mail program for Simple MAPI.
    public static bool HasClient()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
            {
                using var key = root.OpenSubKey(@"Software\Clients\Mail");
                if (key?.GetValue("") is string name && name.Trim().Length > 0) return true;
            }
        }
        catch (Exception) { }
        return false;
    }

    /// The mail program's answer: 0 written (and maybe sent), 1 closed by the player, anything else a failure.
    public static Task<uint> SendAsync(string address, string subject, string body, IReadOnlyList<string> files)
    {
        var done = new TaskCompletionSource<uint>();
        // On a thread of its own: the mail program's window can hold the call until it closes.
        var thread = new Thread(() =>
        {
            var recipient = IntPtr.Zero;
            var attachments = IntPtr.Zero;
            var fileSize = Marshal.SizeOf<MapiFileDescW>();
            try
            {
                recipient = Marshal.AllocHGlobal(Marshal.SizeOf<MapiRecipDescW>());
                Marshal.StructureToPtr(new MapiRecipDescW { RecipClass = To, Name = address, Address = "SMTP:" + address }, recipient, false);
                attachments = Marshal.AllocHGlobal(fileSize * files.Count);
                for (var i = 0; i < files.Count; i++)
                    Marshal.StructureToPtr(new MapiFileDescW { Position = uint.MaxValue, PathName = files[i], FileName = Path.GetFileName(files[i]) }, attachments + i * fileSize, false);
                var message = new MapiMessageW
                {
                    Subject = subject, NoteText = body, RecipCount = 1, Recips = recipient, FileCount = (uint)files.Count, Files = attachments,
                };
                done.TrySetResult(MAPISendMailW(IntPtr.Zero, IntPtr.Zero, ref message, LogonUi | Dialog, 0));
            }
            catch (Exception error)
            {
                Log.Write("problem report: Simple MAPI: " + error.Message);
                done.TrySetResult(uint.MaxValue);
            }
            finally
            {
                if (recipient != IntPtr.Zero) { Marshal.DestroyStructure<MapiRecipDescW>(recipient); Marshal.FreeHGlobal(recipient); }
                if (attachments != IntPtr.Zero)
                {
                    for (var i = 0; i < files.Count; i++) Marshal.DestroyStructure<MapiFileDescW>(attachments + i * fileSize);
                    Marshal.FreeHGlobal(attachments);
                }
            }
        }) { IsBackground = true, Name = "Kestrel problem report" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}

/// Settings › About › Report a problem (the iPhone's ProblemReportForm): the console, the game, the error, what
/// happened and whether to attach the recent log, then an email to the developer that the player sends themselves.
public sealed partial class SettingsView
{
    public const string ReportProblemPage = "Report a problem";

    private static ProblemContext? s_nextReport;
    private ProblemContext? _report;
    private ComboBox? _reportConsole;
    private TextBox? _reportGame, _reportError, _reportNote;
    private bool _reportAttach = true, _reportShowsLog;
    /// Taken once when the form opens, so what See the log shows and what is attached match.
    private string _reportLog = "";

    /// Settings opened on Report a problem, filled in from `context` (a game's page, a problem card, a crash report).
    public static SettingsView ForReport(AppModel app, ProblemContext context)
    {
        s_nextReport = context;
        return new SettingsView(app, ReportProblemPage);
    }

    private static readonly GameSystem[] ReportConsoles = Enum.GetValues<GameSystem>().OrderBy(s => s.Name(), StringComparer.CurrentCultureIgnoreCase).ToArray();

    private void OpenReportProblem() => OpenReportProblem(null);

    private void OpenReportProblem(ProblemContext? context)
    {
        StartReport(context ?? ProblemContext.General());
        _detail = ReportProblemPage;
        _focus = 0;
        Build();
        _scroll.Offset = default;
    }

    private void StartReport(ProblemContext context)
    {
        _report = context;
        _reportAttach = true;
        _reportShowsLog = false;
        _reportLog = context.Crash == null ? ProblemReportMail.RecentLog() : "";
        _reportConsole = new ComboBox
        {
            ItemsSource = new[] { "Other or not sure" }.Concat(ReportConsoles.Select(s => s.Name())).ToArray(), MinWidth = 200, MaxWidth = 300,
            SelectedIndex = context.System is GameSystem system ? Array.IndexOf(ReportConsoles, system) + 1 : 0,
        }.Named("Console");
        _reportGame = new TextBox { Text = context.Game, Watermark = "Which game? (optional)", MinWidth = 300, MaxWidth = 380, MaxLength = 200 }.Named("Game");
        _reportError = new TextBox { Text = context.Message, Watermark = "The exact error message, if there was one", MinWidth = 300, MaxWidth = 380, MaxLength = 4000, TextWrapping = TextWrapping.Wrap }.Named("Error message");
        _reportNote = new TextBox
        {
            Watermark = "What were you doing, and does it happen every time?", MaxLength = 4000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 110, Margin = new Thickness(0, 10),
        }.Named("What happened?");
    }

    private GameSystem? ReportSystem => _reportConsole is { SelectedIndex: > 0 } box ? ReportConsoles[box.SelectedIndex - 1] : _report?.System;

    private bool ReportCanSend => _report?.Crash != null || (_reportNote?.Text?.Trim().Length ?? 0) > 0 || (_reportError?.Text?.Trim().Length ?? 0) > 0;

    private ProblemReportMail.Message ReportMessage() => ProblemReportMail.Compose(_report!, ReportSystem, _reportGame?.Text ?? "", _reportError?.Text ?? "",
        _reportNote?.Text ?? "", _reportAttach, DeveloperContact.Details(_app), _reportLog);

    private void BuildReportProblem(StackPanel form)
    {
        if (_report == null || _reportNote == null) StartReport(s_nextReport ?? ProblemContext.General());
        s_nextReport = null;
        var report = _report!;
        void Detach(Control control) => (control.Parent as Panel)?.Children.Remove(control);
        void Type(TextBox box) { box.Focus(); PadKeyboard.Open(box); }
        if (report.Crash is { } crash)
        {
            form.Children.Add(Section("Crash report", null,
                Labeled("Game", crash.GameTitle), Labeled("Console", crash.Console), Labeled("Error", report.Message)));
        }
        else
        {
            Detach(_reportConsole!); Detach(_reportGame!); Detach(_reportError!);
            var console = _reportConsole!;
            form.Children.Add(Section("About the problem", null,
                Row("Console", console, () => console.SelectedIndex = (console.SelectedIndex + 1) % console.ItemCount, Icons.Controller),
                Row("Game", _reportGame!, () => Type(_reportGame!), Icons.Disc),
                Row("Error message", _reportError!, () => Type(_reportError!), Icons.Info)));
        }
        Detach(_reportNote!);
        form.Children.Add(Section("What happened?", "Leave out personal details.",
            Row("What happened?", null, () => Type(_reportNote!), null, _reportNote)));

        var attach = new ToggleSwitch { IsChecked = _reportAttach, OnContent = null, OffContent = null };
        attach.IsCheckedChanged += (_, _) => { _reportAttach = attach.IsChecked == true; Build(); };
        var logRows = new List<Control> { Row("Attach the recent log", attach, () => attach.IsChecked = !(attach.IsChecked == true), Icons.Document) };
        var preview = report.Crash is { } kept
            ? kept.Logs.Count == 0 ? "" : string.Join("\n\n", kept.Logs.Select(part => $"=== {part.Name} ===\n{part.Text}"))
            : _reportLog + (ReportSystem == GameSystem.iphoneOS && ProblemReportMail.TouchHleLog() is { Length: > 0 } touch ? "\n\n=== touchHLE's log ===\n" + touch : "");
        if (preview.Length > 12_000) preview = "…\n" + preview[^12_000..];
        if (_reportAttach)
        {
            if (preview.Length == 0) logRows.Add(KTheme.Body("No log yet: start a game first and it fills up.", 13, opacity: 0.6).Pad(16, 8, 16, 10));
            else
            {
                logRows.Add(Row(_reportShowsLog ? "Hide the log" : "See the log", Chevron(""), () => { _reportShowsLog = !_reportShowsLog; Build(); }, Icons.Search));
                if (_reportShowsLog)
                {
                    var text = new SelectableTextBlock
                    {
                        Text = preview, FontSize = Access.Text(11), FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"), Foreground = KTheme.Tint(0.7),
                        TextWrapping = TextWrapping.Wrap,
                    };
                    logRows.Add(new ScrollViewer { Content = text, MaxHeight = 240, Margin = new Thickness(16, 6, 16, 10) });
                }
            }
        }
        form.Children.Add(Section(null,
            "The log is what Kestrel Lab and the emulator reported recently, with file paths and anything that looks like an e-mail address removed. It never holds your keys, BIOS, game files or account details. The email always adds your Kestrel Lab and Windows versions, your PC's processor and memory, your controllers and how many games each console has.",
            logRows.ToArray()));

        form.Children.Add(Section(null,
            (ReportCanSend ? "" : "Write what happened, or the error message. ") + $"Opens an email to {DeveloperContact.Email} in your mail program with this report and the log attached. Nothing is sent until you send it there. If your mail program can't take attachments from Kestrel Lab, File Explorer shows the file to attach.",
            Row("Write the email", Chevron(""), () => _ = SendReportAsync(), Icons.Sparkle),
            Row("Copy the report", Chevron(""), () =>
            {
                if (!ReportCanSend) { _app.Window.ShowToast("Write what happened, or the error message"); return; }
                _ = _app.Window.Clipboard?.SetTextAsync(ProblemReportMail.AsText(ReportMessage()));
                ShowCopied();
            }, Icons.Document)));
    }

    private async Task SendReportAsync()
    {
        if (!ReportCanSend) { _app.Window.ShowToast("Write what happened, or the error message"); _reportNote?.Focus(); return; }
        try
        {
            if (_report?.Crash is { } crash) CrashReports.MarkOffered(crash.Id);
            if (await ProblemReportMail.SendAsync(ReportMessage()) is string note) _app.Window.ShowToast(note);
        }
        catch (Exception error)
        {
            Log.Write("problem report: " + error.Message);
            _app.Window.ShowToast("No mail program opened. Copy the report instead and paste it into an email.");
        }
    }
}
