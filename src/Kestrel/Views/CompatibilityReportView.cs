using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// "How does it run?" from a game's page (the iPhone's CompatibilityCard and CompatibilityReportSheet): three answers,
/// how fast the game ran the last time it was played (FrameRateLog), an optional note, then an email to the developer
/// the player reviews and sends themselves, with the game, its ID, the console, this PC and the version filled in.
public sealed class CompatibilityReportView : IPage
{
    private enum Rating { great, playable, broken }

    private static string Title(Rating rating) => rating switch
    {
        Rating.great => "Runs great",
        Rating.playable => "Playable, with some problems",
        _ => "Doesn't work",
    };

    private readonly AppModel _app;
    private readonly Game _game;
    private readonly FrameRateLog.Record? _frameRate;
    private readonly Grid _root = new();
    private readonly TextBox _note = new TextBox
    {
        Watermark = "Speed, problems, settings you changed (optional)", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80, MaxLength = 2000,
    }.Named("Note");
    private readonly List<(FocusRing ring, Action action)> _buttons = new();
    private Rating _rating = Rating.great;
    private int _focus;

    public Control View => _root;

    /// The game page's cell: with the last session's frame rate when there is one.
    public static string CellTitle(Game game) =>
        FrameRateLog.For(game.Id) is { } record ? $"How does it run? · usually {Math.Round(record.Typical)} fps" : "How does it run for you?";

    public CompatibilityReportView(AppModel app, Game game)
    {
        _app = app;
        _game = game;
        _frameRate = FrameRateLog.For(game.Id);
        Build();
    }

    private void Build()
    {
        _buttons.Clear();
        _root.Children.Clear();
        (_note.Parent as Panel)?.Children.Remove(_note);
        var column = new StackPanel { Spacing = 14 };
        column.Children.Add(KTheme.Display("How does it run?", 22));
        column.Children.Add(KTheme.Body($"{_game.DisplayTitle} · {_game.System.Name()}", 14, opacity: 0.7));
        foreach (var rating in Enum.GetValues<Rating>())
        {
            var chosen = rating;
            column.Children.Add(Button(Title(rating), rating == _rating ? Icons.Check : rating == Rating.great ? Icons.StarFill : rating == Rating.playable ? Icons.Info : Icons.Close,
                () => { _rating = chosen; Rebuild(); }, selected: rating == _rating));
        }
        if (_frameRate is { } rate)
        {
            column.Children.Add(KTheme.Body("LAST TIME YOU PLAYED", 12, FontWeight.SemiBold, 0.55));
            column.Children.Add(KTheme.Body($"Usually {Math.Round(rate.Typical)} fps · lowest {Math.Round(rate.Lowest)} fps", 15));
            column.Children.Add(KTheme.Body("Kestrel Lab measured this while you played and adds it to the report.", 12, opacity: 0.55));
        }
        column.Children.Add(_note);
        column.Children.Add(KTheme.Body("Kestrel Lab adds the game's name and ID, the console, your PC's processor and graphics card, and the Kestrel Lab and Windows versions. You'll see the email before it's sent.", 12, opacity: 0.55));
        column.Children.Add(Button("Write the email", Icons.Sparkle, () => _ = SendAsync(), primary: true));
        column.Children.Add(Button("Copy details", Icons.Document, Copy));
        column.Children.Add(Button("Cancel", Icons.Close, () => _app.Window.CloseSheet()));
        var card = KTheme.GlassCard(new ScrollViewer { Content = column, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 28);
        card.Background = KTheme.Solid(KTheme.Substrate.Opacity(0.96));
        card.Padding = new Thickness(22);
        card.Width = 500;
        card.MaxHeight = 680;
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

    private FocusRing Button(string title, string glyph, Action action, bool primary = false, bool selected = false)
    {
        var icon = KTheme.Icon(glyph, 15, selected ? KTheme.Solid(KTheme.V) : null);
        var label = UI.HStack(10, icon, KTheme.Display(title, 15, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        label.HorizontalAlignment = primary ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        label.VerticalAlignment = VerticalAlignment.Center;
        var face = new Border
        {
            Child = label, MinHeight = primary ? 50 : 44, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 6),
            Background = primary ? KTheme.Brand : KTheme.Tint(selected ? 0.14 : 0.06),
            BorderBrush = selected ? KTheme.Solid(KTheme.V) : KTheme.Tint(0.12), BorderThickness = new Thickness(selected ? 1.5 : 1),
        };
        var ring = new FocusRing(face, 14, 1.02, 2) { Tag = selected ? title + ", chosen" : title, Invoke = action };
        var index = _buttons.Count;
        ring.Tap(() => { _focus = index; action(); });
        _buttons.Add((ring, action));
        return ring;
    }

    private void UpdateFocus()
    {
        for (var i = 0; i < _buttons.Count; i++) _buttons[i].ring.Focused = i == _focus && _app.Pad.IsConnected;
    }

    private string Subject => $"Kestrel Lab game report: {_game.DisplayTitle} ({_game.System.Name()})";

    /// The fields first, one per line, so reports can be read into the tested list (as the iPhone's); the note after.
    private string Body()
    {
        var device = CrashReports.DeviceFields().ToList();
        string Part(string label) => string.Join("; ", device.Where(f => f.Label == label).Select(f => f.Value));
        var lines = new List<string>
        {
            "Kestrel Lab game report",
            "Game: " + _game.DisplayTitle,
            "Console: " + _game.System,
            "ID: " + (string.IsNullOrEmpty(_game.MediaId) ? "-" : _game.MediaId),
            "Rating: " + _rating,
            "Core: " + (CoreChoice.For(_game) is string core ? CoreChoice.Name(core, _game.System) : ExternalEmulator.For(_game.System)?.Name ?? "-"),
            "Device: PC · " + Part("Processor") + " · " + Part("Graphics") + " · " + Part("Memory"),
            "Windows: " + RuntimeInformation.OSDescription,
            "Kestrel Lab: " + AppVersion.Full,
        };
        if (_frameRate is { } rate)
            lines.Add($"Frame rate: {Math.Round(rate.Typical)} fps usually, {Math.Round(rate.Lowest)} lowest ({rate.Seconds} s played, {rate.Date:yyyy-MM-dd})");
        lines.Add("");
        if (_note.Text?.Trim() is { Length: > 0 } note) lines.Add(note);
        return string.Join("\n", lines);
    }

    private async Task SendAsync()
    {
        try
        {
            var note = await ProblemReportMail.SendAsync(new ProblemReportMail.Message(Subject, Body(), Array.Empty<string>()));
            _app.Window.CloseSheet();
            if (note != null) _app.Window.ShowToast(note);
        }
        catch (Exception error)
        {
            Log.Write("game report: " + error.Message);
            _app.Window.ShowToast("No mail program opened. Copy the details instead and write to " + DeveloperContact.Email);
        }
    }

    private void Copy()
    {
        _ = _app.Window.Clipboard?.SetTextAsync(DeveloperContact.Email + "\n\n" + Subject + "\n\n" + Body());
        _app.Window.ShowToast("Copied: paste it into your message");
    }

    public void Activate()
    {
        _app.Pad.Push("compatibilityReport", command =>
        {
            switch (command)
            {
                case PadCommand.up: _focus = Math.Max(0, _focus - 1); UpdateFocus(); break;
                case PadCommand.down: _focus = Math.Min(_buttons.Count - 1, _focus + 1); UpdateFocus(); break;
                case PadCommand.confirm: if (_focus < _buttons.Count) _buttons[_focus].action(); break;
                case PadCommand.back or PadCommand.menu: _app.Window.CloseSheet(); break;
            }
        }, capturesMenu: true);
        UpdateFocus();
    }

    public void Deactivate() => _app.Pad.Pop("compatibilityReport");

    public void Refresh() { }
}
