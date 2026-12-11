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
        (Icons.Sync, "Update check",
            "Settings › About can look for a newer build on GitHub once a day (off until you turn it on), and offers the download when there is one. Releases now come with an installer too."),
        (Icons.Document, "Manuals for new games",
            "Settings › Manuals › Download manuals automatically looks up a manual online for each game you add, as on iPhone."),
        (Icons.Photo, "Game page artwork",
            "Settings › Display › Game page artwork shows a game's wide art on its page instead of the box cover, as the iPhone's Cover style does."),
        (Icons.Music, "Menu music tracks",
            "Settings › Display › Menu music has all seven of the iPhone's tracks: Glass, Deep, Warm, Arcade, Lo-fi, Ambient and Synthwave."),
        (Icons.Clock, "Old iPhone save states",
            "Save states from older iPhone builds (packed with LZFSE) now load on PC too."),
        (Icons.Sparkle, "Rounded headings",
            "Titles and headings use a rounded font, like the iPhone app's."),
        (Icons.Gear, "Wii U game settings",
            "Wii U games have Game settings: the GamePad screen in its own window, Vulkan or OpenGL, VSync, scaling, and the game language."),
        (Icons.Music, "Sound delay",
            "Settings › Playing › Sound delay: raise it if a game's sound crackles, as on iPhone."),
        (Icons.StarFill, "RetroAchievements",
            "Sign in with your own account in Settings › Playing › RetroAchievements and earn achievements in 51 consoles' games: unlock pop-ups, the list and leaderboards on each game page and in the pause menu, and hardcore mode."),
        (Icons.Speed, "Performance profile",
            "Settings › Playing › Performance profile: Quality renders 3D games one step sharper, Performance at the console's own resolution, as on iPhone."),
        (Icons.FastForward, "Run-ahead",
            "Settings › Playing › Run-ahead (and per game in Game settings) shows the game a frame or two ahead, so buttons feel quicker, as on iPhone."),
        (Icons.Controller, "Wii controllers",
            "Each Wii game starts with the controller it suits: Remote and Nunchuk, sideways Remote or Classic Controller, or play with a real Wii Remote. MotionPlus and swinging with the right stick too, in Game settings."),
        (Icons.List, "Collections",
            "Make your own lists of games (right-click a game › Collections) and pick them beside the consoles, plus Favorites, genre and release year, filled in from the libretro database or by you on the game page."),
        (Icons.Controller, "Phones as controllers",
            "Settings › Controls › Phones as controllers: scan the code and your phone becomes a controller in its browser, up to four phones, with rumble where the phone can."),
        (Icons.Sync, "Updates in one click",
            "Kestrel Lab looks for a newer build when it opens. Update now downloads it, closes, puts it in place of this version and opens again; your games, saves and settings stay."),
        (Icons.StarFill, "Colour themes and app icons",
            "Settings › Display has the iPhone's seven colour themes (Neon, Dusk, Crimson, Sakura, Emerald, Arctic, Onyx) and its app icons; the icon follows the theme unless you pick one."),
        (Icons.StarFill, "Glass and glow",
            "Boxes have the iPhone's glass look, a light edge and a soft shine, and the chosen tab, Play and the highlighted tile glow in Kestrel's colours."),
        (Icons.Controller, "See and change controls while playing",
            "Game settings › Controller layout draws the console's own controller with the button on yours that presses each one, and changes buttons and keys at once. Settings › Controls has the same drawing, a search box and the console you're playing first. Drag the pause menu by its top to see the game under it."),
        (Icons.Tray, "Xbox 360 updates and install discs",
            "Title updates, DLC and install discs (like GTA V's Disc 1) dropped or added now install into Xenia for their game instead of showing up as games."),
        (Icons.Wifi, "Play online",
            "Pause a game and choose Play online for a room code; a friend joins it from Settings › Playing › Online. No port forwarding. PSP ad hoc is there too."),
        (Icons.Key, "Your Wii's system storage",
            "Settings › System files › Wii imports a BootMii backup of your own Wii (Miis, saves, channels), and opens its Mii Channel."),
        (Icons.Tray, "PS3 packages",
            "Add a PS3 .pkg (and its .rap licence) and Kestrel Lab installs it with RPCS3, then lists the game. Updates and DLC go in beside their game."),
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
