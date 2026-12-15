using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The one card for a game that couldn't start or stopped (the iPhone's GameProblemView): the game's cover, a short
/// eyebrow, the message in plain words, a button for what to do next, Send report and Copy (the crash report pages'
/// own), and the technical cause folded away under Details.
public sealed class GameProblemView : IPage
{
    private readonly AppModel _app;
    private readonly Game _game;
    private readonly string _eyebrow, _message;
    private readonly string? _details;
    private readonly (string title, Action action)? _next;
    private readonly CrashReport? _report;
    private readonly Grid _root = new();
    private readonly List<(FocusRing ring, Action action)> _buttons = new();
    private bool _showsDetails, _copied;
    private int _focus;

    public Control View => _root;

    public GameProblemView(AppModel app, Game game, string eyebrow, string message, string? details, CrashReport? report, (string title, Action action)? next)
    {
        _app = app;
        _game = game;
        _eyebrow = eyebrow;
        _message = message;
        _details = details;
        _report = report;
        _next = next;
        Build();
    }

    private void Build()
    {
        _buttons.Clear();
        _root.Children.Clear();
        var art = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(15), ClipToBounds = true, Child = new GameArtwork(_game, showsTitle: false, showsSystemTag: false) };
        var badge = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = KTheme.Solid(KTheme.V), BorderBrush = KTheme.Solid(KTheme.Graphite),
            BorderThickness = new Thickness(2.5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -7, -7), Child = KTheme.Icon(Icons.Info, 12, KTheme.Solid(KTheme.Graphite)),
        };
        var artwork = new Grid { Width = 64, Height = 64, Children = { art, badge } };
        var eyebrow = KTheme.Body(_eyebrow.ToUpperInvariant(), 12, FontWeight.Bold).With(t => { t.Foreground = KTheme.Solid(KTheme.V); t.LetterSpacing = 1.6; });
        var title = KTheme.Display(_game.DisplayTitle, 22).With(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxLines = 2; });
        var heading = UI.HStack(14, artwork, UI.VStack(5, eyebrow, title).With(s => s.VerticalAlignment = VerticalAlignment.Center));
        var message = KTheme.Body(_message, 15, opacity: 0.82);

        var actions = new StackPanel { Spacing = 10 };
        if (_next is { } next) actions.Children.Add(Button(next.title, Icons.Restart, next.action, primary: true));
        if (_report != null)
        {
            actions.Children.Add(Button("Send report", Icons.Sparkle, SendReport));
            actions.Children.Add(Button(_copied ? "Copied" : "Copy", _copied ? Icons.Check : Icons.Document, CopyReport));
            actions.Children.Add(KTheme.Body("Send report lets you add what you were doing, then opens an email in your mail program with the report attached. Nothing is sent until you send it. The report has the game, console, settings, this PC's parts and the recent log, never your keys, BIOS or game files.", 12, opacity: 0.55));
        }
        actions.Children.Add(Button("Close", Icons.Close, Close));

        var column = UI.VStack(18, heading, message, actions);
        if (!string.IsNullOrWhiteSpace(_details))
        {
            column.Children.Add(Button(_showsDetails ? "Hide details" : "Details", Icons.Info, () => { _showsDetails = !_showsDetails; Rebuild(); }, plain: true));
            if (_showsDetails)
                column.Children.Add(new Border
                {
                    Background = KTheme.Black(0.3), CornerRadius = new CornerRadius(12), Padding = new Thickness(10),
                    Child = new ScrollViewer
                    {
                        MaxHeight = 160,
                        Content = new SelectableTextBlock
                        {
                            Text = _details, FontSize = Access.Text(11), Foreground = KTheme.Tint(0.7), TextWrapping = TextWrapping.Wrap,
                            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
                        },
                    },
                });
        }
        var card = KTheme.GlassCard(new ScrollViewer { Content = column, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 28);
        card.Background = KTheme.Solid(KTheme.Substrate.Opacity(0.96));
        card.Padding = new Thickness(22);
        card.Width = 480;
        card.MaxHeight = 640;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.BoxShadow = KTheme.SheetShadow;
        _root.Children.Add(card);
        _focus = Math.Clamp(_focus, 0, Math.Max(0, _buttons.Count - 1));
        UpdateFocus();
    }

    private void Rebuild()
    {
        var focus = _focus;
        Build();
        _focus = Math.Clamp(focus, 0, Math.Max(0, _buttons.Count - 1));
        UpdateFocus();
    }

    private FocusRing Button(string title, string glyph, Action action, bool primary = false, bool plain = false)
    {
        var label = UI.HStack(8, KTheme.Icon(glyph, 15), KTheme.Display(title, 16, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        label.HorizontalAlignment = plain ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        var face = new Border
        {
            Child = label, MinHeight = primary ? 50 : 44, CornerRadius = new CornerRadius(15), Padding = new Thickness(plain ? 4 : 14, 6),
            Background = primary ? KTheme.Brand : plain ? Brushes.Transparent : KTheme.Tint(0.07),
            BorderBrush = plain ? null : KTheme.Tint(primary ? 0 : 0.14), BorderThickness = new Thickness(plain ? 0 : 1),
        };
        var ring = new FocusRing(face, 15, 1.02, 2) { Tag = title, Invoke = action };
        var index = _buttons.Count;
        ring.Tap(() => { _focus = index; action(); });
        _buttons.Add((ring, action));
        return ring;
    }

    private void UpdateFocus()
    {
        for (var i = 0; i < _buttons.Count; i++) _buttons[i].ring.Focused = i == _focus && _app.Pad.IsConnected;
    }

    /// The report is kept (Settings › About › Crash reports) once it's sent or copied.
    private void Keep()
    {
        if (_report == null) return;
        try
        {
            if (CrashReports.Find(_report.Id) == null) { _report.OfferPending = false; CrashReports.Save(_report); }
            else CrashReports.MarkOffered(_report.Id);
        }
        catch (Exception error) { Log.Write("problem card: " + error.Message); }
    }

    private void SendReport()
    {
        if (_report == null) return;
        Keep();
        _app.Window.ShowSheet(SettingsView.ForReport(_app, ProblemContext.From(_report)));
    }

    private void CopyReport()
    {
        if (_report == null) return;
        Keep();
        _ = _app.Window.Clipboard?.SetTextAsync(_report.Subject + "\n\n" + _report.Text);
        _copied = true;
        Rebuild();
        _app.Window.ShowToast("Copied: paste it into your message");
    }

    private void Close() => _app.Window.CloseSheet();

    public void Activate()
    {
        _app.Pad.Push("gameProblem", command =>
        {
            switch (command)
            {
                case PadCommand.up: _focus = Math.Max(0, _focus - 1); UpdateFocus(); break;
                case PadCommand.down: _focus = Math.Min(_buttons.Count - 1, _focus + 1); UpdateFocus(); break;
                case PadCommand.confirm: if (_focus < _buttons.Count) _buttons[_focus].action(); break;
                case PadCommand.back or PadCommand.menu: Close(); break;
            }
        }, capturesMenu: true);
        UpdateFocus();
    }

    public void Deactivate() => _app.Pad.Pop("gameProblem");

    public void Refresh() { }
}

public sealed partial class AppModel
{
    /// A game couldn't start (`error` from EmulatorSession.StartAsync): the problem card instead of a toast, with a
    /// report ready to send. A message about missing system files leads to System files; anything else offers Try again.
    public void ShowStartProblem(Game game, Exception error)
    {
        CrashReport? report = null;
        try
        {
            report = CrashReports.Make(CrashReport.Kind.gameStopped, game, CoreChoice.For(game) ?? "", "", error.Message, error.ToString(),
                DateTime.Now.AddMinutes(-1), online: false, cheatsOn: 0);
            report.OfferPending = false;
        }
        catch (Exception failed) { Log.Write("problem card: " + failed.Message); }
        var text = error.Message;
        Action systemFiles = () => Window.ShowSheet(new SettingsView(this, SettingsView.SystemFilesPage));
        Action again = () => { Window.CloseSheet(); _ = PlayAsync(game); };
        (string, Action) next = NeedsSystemFiles(text) ? ("Open System files", systemFiles) : ("Try again", again);
        Window.ShowSheet(new GameProblemView(this, game, "Couldn't start", text, report?.Details, report, next));
    }

    /// A game stopped with an error while it played (PlayerWindow): its crash report (kept by EmulatorSession) on the
    /// problem card, once the library is back.
    public void ShowStoppedProblem(Game game, string? message) => DispatcherTimer.RunOnce(() =>
    {
        var report = CrashReports.Pending(game.Id).FirstOrDefault();
        if (report != null) CrashReports.MarkOffered(report.Id);
        var shown = "The game stopped because of an error." + (string.IsNullOrWhiteSpace(message) ? "" : " " + message);
        Action again = () => { Window.CloseSheet(); _ = PlayAsync(game); };
        Window.ShowSheet(new GameProblemView(this, game, "Game stopped", shown, report?.Details ?? message, report, ("Play again", again)));
    }, TimeSpan.FromSeconds(0.4));

    private static bool NeedsSystemFiles(string message) =>
        new[] { "BIOS", "bios", "keys", "firmware", "Firmware", "System files", "aes_keys", "seeddb", "keys.txt" }.Any(message.Contains);
}
