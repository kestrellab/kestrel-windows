using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Kestrel.Controller;
using Kestrel.Design;

namespace Kestrel.Views;

/// What changed in this version (iOS WhatsNewSheet), shown once on the first start after an update, never on a fresh
/// install (the welcome tour is for that). Shown once per build; `Items` lists only that build's additions.
public sealed class WhatsNewView : IPage
{
    // Only this build's additions: each build replaces the list (the owner's rule).
    private static readonly (string glyph, string title, string detail)[] Items =
    {
        (Icons.Photo, "Jump back in",
            "The games you played last lead the Library, with the game's art behind them. Choose Spotlight, Stacks, Cinema or Spines from the arrow beside Jump back in."),
        (Icons.Controller, "Controllers in every layout",
            "The Library now works with a controller too: move through Jump back in, the consoles and your games. Settings › Display › Home layout picks the Library or the Console grid."),
        (Icons.StarFill, "Tile styles",
            "Settings › Display › Tile style: plain art, cards, a glow in each game's own colours, game cases or shelves."),
        (Icons.Photo, "Game page artwork: Automatic",
            "Shows a game's wide art when it has a full wide picture, and its box art when it doesn't."),
        (Icons.Check, "Verify games",
            "Checks your game files against the No-Intro and Redump lists, from a game's page or Settings › Library, and offers to move a game that's under the wrong console."),
        (Icons.Sparkle, "Discord",
            "Settings › Playing › Discord shows the game you're playing on your Discord profile. Off until you turn it on."),
        (Icons.Speed, "Smooth frame pacing",
            "Settings › Playing: frames at even intervals, for smoother scrolling on 120 Hz, 144 Hz and variable refresh rate monitors."),
        (Icons.Photo, "Screen effects and bezels",
            "CRT and LCD effects are now drawn by the graphics card, and a PNG in the Bezels folder (Settings › Display › Screen effects) frames a game's picture."),
        (Icons.FastForward, "Fast-forward speed",
            "Pick how fast fast-forward runs in Settings › Playing, or for one game in its Game settings."),
        (Icons.Tray, "Xbox 360",
            "Xenia's notice is now asked once in Kestrel Lab, so games load instead of stopping on it. The pause menu of Xbox 360, PS3, Wii U, Vita and Switch games has a Screenshot button."),
    };

    private static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
    /// Shown once per build, not per version number, so each update's list is seen.
    private static string Key => Models.AppVersion.Build is string build ? Version + "+" + build : Version;

    private readonly AppModel _app;
    private readonly Grid _root = new();

    public Control View => _root;

    public WhatsNewView(AppModel app)
    {
        _app = app;
        var heading = KTheme.Display($"What's new in Kestrel Lab {Models.AppVersion.Display}", 30).With(t => { t.Foreground = KTheme.Brand; t.TextWrapping = TextWrapping.Wrap; });
        var sub = KTheme.Body("Here's what changed in this update.", 15, opacity: 0.7);
        var list = OnboardingView.Card(Items.Select(item => OnboardingView.Row(item.glyph, item.title, item.detail)).ToArray());
        var column = UI.VStack(22, UI.VStack(6, heading, sub), list);
        column.MaxWidth = 620;
        column.Margin = new Thickness(22, 28, 22, 12);
        column.HorizontalAlignment = HorizontalAlignment.Center;

        var card = KTheme.GlassCard(null, 28);
        card.Background = KTheme.Solid(KTheme.Substrate.Opacity(0.96));
        card.MaxWidth = 700;
        card.Margin = new Thickness(24, 36);
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.BoxShadow = KTheme.SheetShadow;
        var button = OnboardingView.Primary("Continue", Close);
        button.Margin = new Thickness(22, 14, 22, 22);
        var layout = new DockPanel();
        DockPanel.SetDock(button, Dock.Bottom);
        layout.Children.Add(button);
        layout.Children.Add(new ScrollViewer { Content = column });
        card.Child = layout;
        _root.Children.Add(card);
    }

    /// True once per version for players who used an earlier one. A fresh install records the version silently.
    public static bool ShouldShow(AppModel app)
    {
        if (Program.OpenOnStart != null || Program.PlayOnStart != null || TestScripts.Script != null) return false;
        if (Environment.GetCommandLineArgs().Contains("--whats-new")) return true;
        var shown = app.Settings.WhatsNewVersion;
        if (shown == Key) return false;
        if (shown == null && app.Library.Games.Count == 0)
        {
            MarkShown(app);
            return false;
        }
        return true;
    }

    private static void MarkShown(AppModel app)
    {
        app.Settings.WhatsNewVersion = Key;
        app.Settings.Save();
    }

    private void Close()
    {
        MarkShown(_app);
        _app.Window.CloseSheet();
    }

    public void Activate() => _app.Pad.Push("whatsNew", command =>
    {
        if (command is PadCommand.confirm or PadCommand.back or PadCommand.menu) Close();
    }, capturesMenu: true);

    public void Deactivate() => _app.Pad.Pop("whatsNew");

    public void Refresh() { }
}
