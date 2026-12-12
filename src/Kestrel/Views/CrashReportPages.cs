using Kestrel.Design;
using Kestrel.Emulation;

namespace Kestrel.Views;

/// Settings › About › Crash reports (iOS CrashReportViews.swift): the reports kept on this PC, each with an email to the
/// developer that the player sends themselves. The page of a new one opens by itself once, after the game.
public sealed partial class SettingsView
{
    private const string CrashReportsPage = "Crash reports";
    private const string CrashReportPrefix = "CrashReport:";

    public static string CrashReportPage(CrashReport report) => CrashReportPrefix + report.Id;
    private CrashReport? ShownReport => After(_detail, CrashReportPrefix) is string id && Guid.TryParse(id, out var found) ? CrashReports.Find(found) : null;

    private void BuildCrashReports(StackPanel form)
    {
        var reports = CrashReports.All();
        form.Children.Add(Section(null,
            "When a game freezes, stops or takes Kestrel Lab down with it, a report is kept here. It has the game, console, settings, this PC's parts and the latest log lines. Nothing is sent unless you send it. The newest 30 are kept.",
            reports.Count == 0 ? new[] { Labeled("No crash reports", "") } : reports.Select(report =>
                Row(report.GameTitle, Chevron($"{report.Console} · {report.Date:g}"), () => { _detail = CrashReportPage(report); _focus = 0; Build(); _scroll.Offset = default; }, Icons.Info)).ToArray()));
        if (reports.Count > 0)
            form.Children.Add(Section(null, null, Row("Delete all reports", null, async () =>
            {
                if (!await TextPrompt.ConfirmAsync(_app.Window, "Delete all crash reports?", "Games and saves aren't touched.", "Delete", "Cancel")) return;
                CrashReports.DeleteAll();
                Build();
            }, Icons.Trash)));
    }

    private void BuildCrashReport(StackPanel form)
    {
        if (ShownReport is not { } report) { form.Children.Add(Section(null, null, Labeled("This report was deleted", ""))); return; }
        var message = report.What switch
        {
            CrashReport.Kind.frozen => "The game froze and you ended it. Its save was kept as far as the game allowed.",
            CrashReport.Kind.gameStopped => "The game stopped because of an error.",
            _ => "Kestrel Lab closed while you were playing this game.",
        };
        form.Children.Add(Section($"{report.GameTitle} · {report.Console}",
            message + " Sending opens an email in your mail app with the main details; nothing is sent until you send it. To add the logs, copy the whole report and paste it into the email.",
            Row("Send report", Chevron(""), () =>
            {
                try { Open(DeveloperContact.MailTo(report)); }
                catch (Exception error) { Models.Log.Write("crash reports: " + error.Message); _app.Window.ShowToast("No mail app opened. Copy the whole report instead."); }
            }, Icons.Sparkle),
            Row("Copy the whole report", Chevron(""), () => { _ = _app.Window.Clipboard?.SetTextAsync(report.Subject + "\n\n" + report.Text); ShowCopied(); }, Icons.Document),
            Row("Open the reports folder", KTheme.Icon(Icons.Folder, 14), () => OpenFolder(CrashReports.Folder)),
            Row("Delete this report", null, () => { CrashReports.Delete(report.Id); if (_detail == _openedOn) _app.Window.CloseSheet(); else GoBack(); }, Icons.Trash)));

        Control Lines(string title, IEnumerable<CrashReport.Field> fields) => Section(title, null, fields.Select(f => Labeled(f.Label, f.Value)).ToArray());
        form.Children.Add(Lines("What happened", new[] { new CrashReport.Field("When", report.Date.ToString("f")), new("Message", report.Message) }.Concat(report.Game).Concat(report.Engine)));
        if (report.Settings.Count > 0) form.Children.Add(Lines("Game settings", report.Settings));
        if (report.Device.Count > 0) form.Children.Add(Lines("This PC", report.Device));
        if (report.SystemFiles.Count > 0) form.Children.Add(Lines("System files", report.SystemFiles));
    }
}

public sealed partial class AppModel
{
    /// Opens a new crash report's page, once, when the library is in front: at the start, or after the game closed.
    public void OfferCrashReport() => DispatcherTimer.RunOnce(() =>
    {
        if (_playing != null || Locked || !Window.IsVisible || Window.HasSheet) return;
        if (CrashReports.Pending() is not { Count: > 0 } pending) return;
        foreach (var report in pending) CrashReports.MarkOffered(report.Id);
        Window.ShowSheet(new SettingsView(this, SettingsView.CrashReportPage(pending[0])));
        Window.ShowToast(pending[0].Headline);
    }, TimeSpan.FromSeconds(1.5));
}
