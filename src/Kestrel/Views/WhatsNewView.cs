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
        (Icons.Controller, "Up to four controllers, each with its own badge",
            "The home bar and the pause menu show every connected controller in player order. One shows its name and charge; with more, each badge shrinks to its player number and charge so four fit. Pads with player lights light up their number."),
        (Icons.Controller, "Choose Player 1 without unplugging",
            "Click the controller badges and make any controller Player 1; it swaps places with the old one and drives the menus. In a game, the pause menu's Player 1 row passes Player 1 to the next controller."),
        (Icons.Photo, "Covers without coloured bands",
            "A cover close to its tile's shape now fills the tile, so Switch covers no longer show red bands above and below. Others sit over a dark blurred copy instead of the console's colour."),
        (Icons.Controller, "Switch games play inside Kestrel Lab",
            "Ryujinx now runs inside Kestrel Lab, as MeloNX does on iPhone: the same loading screen, your controller settings and player order, and the pause card (hold Plus, or press Guide or Esc)."),
        (Icons.Play, "Xbox 360, PS3 and Switch 2 in the game window",
            "Xenia, RPCS3 and Lichii open inside Kestrel Lab's game window, without their own menus, and Kestrel Lab's pause card opens over them (Guide, Esc, or hold Start and Back)."),
        (Icons.Close, "No more stuck emulator windows",
            "Missing keys or firmware are said before a game starts. If an emulator shows an error, hangs or stops answering, Kestrel Lab closes it, says what went wrong and takes you back to the library."),
        (Icons.Cloud, "Download several cloud games at once",
            "Settings › Cloud Sync: tick one game or several in the cloud library (or Select all) and click Download ticked games. They download one after another, with which game of how many."),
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
        card.BoxShadow = KTheme.Shadow(Colors.Black.Opacity(0.45), 30, 14);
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
