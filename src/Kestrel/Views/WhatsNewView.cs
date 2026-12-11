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
        (Icons.Clock, "Newly added",
            "The library has a Newly added tab after Recent, and a Newly added bubble on the home page: the games you added last, newest first."),
        (Icons.Photo, "Fetch box art now",
            "Settings › Library › Box art has Fetch box art now, which looks again for every game without a picture. Games you add get box art by themselves, but only art named for that very same game: a near match is never taken. Pick any other picture from a game's page."),
        (Icons.Sliders, "Settings in groups",
            "Settings opens on a row of bubbles, Display, Playing, Library, Controls, Data and About, so each group is a short page instead of one long scroll. LB and RB (or [ and ]) move between them."),
        (Icons.Sparkle, "Screen effect previews",
            "Settings › Display shows a sample picture for handhelds and one for TV consoles, with the screen effect you choose drawn over it."),
        (Icons.Search, "Search the cloud library",
            "Settings › Cloud Sync has a search box over the cloud's games, by name or console, so every game can be found, not only the first 200."),
        (Icons.Check, "Check boxes tick on the first click",
            "Ticking a game in the cloud library, or any check box in Settings, works with one click."),
        (Icons.Tray, "Save backup",
            "Settings › Data › Save backup puts the saves of every game and console in one ZIP file, save states too if you like, and restores from one. Game saves restore on your iPhone as well. Games, BIOS, firmware and keys are never in it."),
        (Icons.Controller, "Rumble settings",
            "Settings › Controls › Rumble turns controller rumble off, or makes it gentler."),
        (Icons.Clock, "The time while playing",
            "Settings › Playing › Show the time while playing puts the clock in the corner of the game."),
        (Icons.Sparkle, "Ambient glow",
            "NES, SNES, Game Boy and Game Boy Advance games light the bars beside the picture with their own colours, softly, as on iPhone. Settings › Playing turns it off."),
        (Icons.Sparkle, "A soft glow around popups",
            "Settings, a game's page, the pause card and other popups have a faint glow of Kestrel Lab's colours around them."),
        (Icons.Photo, "Landscape pictures in Choose box art",
            "With landscape tiles on, a game's Choose box art shows landscape pictures first; picking one sets the game's tile. Games named with a copy number, like Mario Kart 8 Deluxe 2, find their landscape picture again."),
        (Icons.Photo, "Landscape tiles, a size between",
            "With landscape tiles on, the controller layout shows three to five across with more room between them, the mouse layout's library uses the same wide pictures, and a chosen tile no longer grows over its neighbours."),
        (Icons.Sliders, "Sort your library",
            "The library sorts by title, recently played, most played or recently added."),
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
