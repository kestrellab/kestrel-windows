using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Kestrel.Controller;
using Kestrel.Design;

namespace Kestrel.Views;

/// What changed in this version (iOS WhatsNewSheet), shown once on the first start after an update, never on a fresh
/// install (the welcome tour is for that). Edit `Items` for each version; the version is the app's own.
public sealed class WhatsNewView : IPage
{
    private static readonly (string glyph, string title, string detail)[] Items =
    {
        (Icons.Controller, "Wii motion and aiming",
            "Tilt, shake and swing in Wii games with a controller's gyro (DualSense, DualShock 4, Switch Pro, Joy-Con) or a DSU server, and aim the pointer by pointing. Turn it on in a Wii game's pause card: Game settings › Motion controls. Recenter with L3 + R3 or Home."),
        (Icons.Controller, "Every controller reads right",
            "Buttons go by what's printed on them, so a console's own controller works as standard: a GameCube controller's big A is A. Wii Remotes pair over Bluetooth, and the button hints look like your controller's buttons."),
        (Icons.Photo, "HD texture packs",
            "GameCube, Wii, PSP, 3DS and Switch games load HD texture packs. Add one on the game's page or drop it on the window."),
        (Icons.Folder, "Add files",
            "Drop anything on the window or in Settings › Add files: games, BIOS and keys, manuals, saves, save states, GameCube memory-card saves and texture packs each go where they belong."),
        (Icons.Controller, "Switch, Xbox 360 and PS3",
            "Switch games play on Ryujinx, Xbox 360 games on Xenia and PS3 games on RPCS3, full screen from your library. Hold Start and Back to come back. Switch needs your prod.keys and PS3 your PS3UPDAT.PUP (Settings › System files)."),
        (Icons.Key, "Encrypted 3DS games",
            "Add your 3DS's aes_keys.txt in Settings › System files: encrypted games are decrypted once into a copy in the data folder, and your own file stays as it is."),
        (Icons.Speed, "Faster 3D games",
            "GameCube, Wii, N64 and PS2 pictures go straight from the graphics card to the window. Wii games that ran at 50 fps now run at 60."),
        (Icons.Disc, "PS2 on PCSX2",
            "Add your PS2's BIOS in Settings › System files and PS2 games run on PCSX2, which plays more of them, faster. Without it they still run on Play!."),
        (Icons.Controller, "Eleven more consoles",
            "Master System, Game Gear, SG-1000, PC Engine and PC Engine CD, Saturn, Atari 2600, Lynx, Jaguar, Virtual Boy, Neo Geo Pocket and WonderSwan."),
        (Icons.SaveState, "Smaller save states",
            "Large states are packed the way the iPhone packs them: a Wii state is about 12 MB instead of 90. Automatic saves stop at 1 GB a game."),
        (Icons.Photo, "A loading screen",
            "Games show their cover and console while they start, instead of a black window."),
    };

    private static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";

    private readonly AppModel _app;
    private readonly Grid _root = new();

    public Control View => _root;

    public WhatsNewView(AppModel app)
    {
        _app = app;
        var heading = KTheme.Display($"What's new in Kestrel Lab {Version}", 30).With(t => { t.Foreground = KTheme.Brand; t.TextWrapping = TextWrapping.Wrap; });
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
        if (shown == Version) return false;
        if (shown == null && app.Library.Games.Count == 0)
        {
            MarkShown(app);
            return false;
        }
        return true;
    }

    private static void MarkShown(AppModel app)
    {
        app.Settings.WhatsNewVersion = Version;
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
