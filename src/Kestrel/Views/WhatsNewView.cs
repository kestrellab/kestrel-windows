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
        (Icons.Controller, "Controller profiles",
            "Make named button layouts for each console, press a button to assign it, and pick a profile or turn rumble off for one game."),
        (Icons.Sliders, "More per-game settings",
            "Each game can have its own performance profile, sound delay, DS and 3DS screen layout, cover style and controller profile. PS2 games get a memory card each."),
        (Icons.Cloud, "Cloud Sync for more consoles",
            "Saves from 3DS, Dreamcast, Saturn, Sega CD, Neo Geo, Lynx and more now sync with your phone, with a sync log, Stop sync and Forget a device."),
        (Icons.SaveState, "Saves in and out",
            "Import saves from other emulators, export a save state or a memory card, and look through every save on a timeline ending at Now."),
        (Icons.Folder, "Adding games",
            "Check new games in a list before they're added. RAR, tar, gzip and password-protected archives open too, and games take their proper names."),
        (Icons.Search, "Library tools",
            "Rename and change system from the right-click menu, filter by number of players, start a collection from the library, and search the console list."),
        (Icons.Play, "Light guns",
            "Arcade, NAOMI and Atomiswave gun games aim with the mouse: click to shoot, right-click to reload."),
        (Icons.Document, "Manuals in the app",
            "Read manuals inside Kestrel Lab, from the game page or the pause menu, turning pages with the controller."),
        (Icons.Photo, "More artwork",
            "Banner and tall art, a cover style for each game, and Fetch all artwork again that keeps the art you picked."),
        (Icons.StarFill, "Achievements",
            "Challenge badges on screen, Around you on leaderboards, and achievements for arcade and Neo Geo games."),
        (Icons.Info, "Help and reports",
            "Searchable help, a Report a problem form with the log attached, a How does it run? card with each game's frame rate, and a card that explains why a game stopped."),
        (Icons.Sparkle, "Easier to use",
            "Screen readers name the buttons, and the app follows Windows' animation and text size settings."),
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
