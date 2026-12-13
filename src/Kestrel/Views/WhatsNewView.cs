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
        (Icons.Sliders, "Game settings on a game's page",
            "Set the picture, language, speed and cheats for a game before you start it. PS2 games also have Widescreen and Sharper picture, now for thousands of games."),
        (Icons.Play, "Jump back in turns like a wheel",
            "Drag it faster to pass more games, and click to stop it. Covers are bigger and brighter, and the other Spines stay still while one opens."),
        (Icons.Info, "What each console takes",
            "Add files has a guide to the file types each console's games come in, and which need a BIOS from your own console."),
        (Icons.Controller, "Phones point in Wii games",
            "Each phone used as a controller aims its own player's Wii Remote, not only Player 1's."),
        (Icons.Grid, "Number keypads",
            "Jaguar, Intellivision, ColecoVision and Atari 5200 games: the number keys press the controller's keypad, and the pause menu has it for a controller."),
        (Icons.Rewind, "Rewind on more consoles",
            "Arcade, Neo Geo CD and Jaguar games rewind too. It turns itself off in a game that can't keep up."),
        (Icons.Sliders, "Fill screen",
            "Game settings › Aspect ratio can stretch the picture over the whole window."),
        (Icons.Music, "Music from other apps",
            "Skip, play or pause your music from the quick menu with a controller."),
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
