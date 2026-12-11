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
        (Icons.Sliders, "Emulator settings for Switch, Xbox 360, PS3 and Switch 2 games",
            "Pause one of these games and open Game settings: that emulator's own options for the game, such as resolution, docked or handheld, aspect ratio, VSync, graphics API and texture filtering. Language, volume and controllers keep following Kestrel Lab's settings."),
        (Icons.Tray, "Switch updates and DLC",
            "Updates and DLC you add with a Switch game load with it again: Kestrel Lab picks the newest update and every DLC that belongs to the game."),
        (Icons.Cloud, "Games from Google Drive",
            "Settings › Cloud Sync › Google Drive: connect your account, tick folders, and Kestrel Lab finds the games in them. Tick the ones you want and they download into your library, no Google Drive app needed."),
        (Icons.SaveState, "Export and import saves",
            "A game's page can export its in-game save, or a PlayStation memory card, and import one from another emulator. The save it replaces is kept beside it."),
        (Icons.Ethernet, "Game language",
            "Settings › Playing › Game language tells DS, GameCube, Wii, 3DS, PSP, Dreamcast, Saturn and other games which language to use; Automatic follows Windows. Each game can choose its own."),
        (Icons.Speed, "Frame rate counter",
            "Settings › Playing › Show the frame rate while playing puts a small fps counter in the corner of the game."),
        (Icons.Sparkle, "Screen effects",
            "An LCD grid, a CRT or scanlines for older consoles, as on the iPhone. Settings › Screen effects sets one for handhelds and one for TV consoles; a game can choose its own in Game settings."),
        (Icons.Sliders, "Core options",
            "Pause a game, open Game settings › Core options: every option the emulator offers, grouped as it groups them, with what each does. Changes are kept for that game; Reset puts them back."),
        (Icons.Grid, "Landscape tiles",
            "Settings › Layout › Tile shape: choose Landscape to show each game's wide art from SteamGridDB in the controller grid, or keep Portrait box covers."),
        (Icons.Photo, "Switch covers fit their tiles",
            "The Switch tab's tiles now have the shape of Switch covers, so a cover fills its tile with nothing around it."),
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
