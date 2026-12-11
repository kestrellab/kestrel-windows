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
        (Icons.Controller, "Many more consoles",
            "Neo Geo, arcade (MAME), Atari 5200 and 7800, ColecoVision, Intellivision, PC-FX, Vectrex, PICO-8, TIC-80 and other fantasy consoles. Computers such as the C64, Amiga and DOS are listed but don't play yet."),
        (Icons.Controller, "Wii U and PS Vita",
            "Wii U games play through Cemu and PS Vita games through Vita3K, inside Kestrel Lab's window. Settings › System files takes the Wii U disc keys (for .wud and .wux images) and the PS Vita system software."),
        (Icons.Key, "System files for the new consoles",
            "Settings › System files lists what each new console can use, marks which are needed or recommended, and lets you add several files at once where a console has several."),
        (Icons.Tray, "Their BIOS syncs too",
            "Cloud Sync now carries the new consoles' BIOS files and NAOMI disc images between your PCs."),
        (Icons.Photo, "Box art for more consoles",
            "Arcade, Neo Geo, Neo Geo CD, Neo Geo Pocket, Jaguar, Virtual Boy and SG-1000 games now find box art, and WonderSwan Color games find theirs."),
        (Icons.Plus, "PICO-8 carts",
            "Add files now offers PICO-8's .p8.png carts."),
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
