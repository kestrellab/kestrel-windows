using Avalonia.Controls;
using Kestrel.Design;

namespace Kestrel.Views;

/// Help articles (Texel 1.0.6's Help, written for the PC): short answers to what players ask most, each with a way to
/// the page that fixes it. Settings › About › Help.
public sealed partial class SettingsView
{
    private const string HelpPage = "Help";
    private const string HelpPrefix = "Help:";

    private sealed record HelpArticle(string Id, string Title, string Body, string? Action = null, string? Page = null);

    private static readonly HelpArticle[] HelpArticles =
    {
        new("add-games", "How do I add games?",
            "Drag game files or folders onto the Kestrel Lab window, or use Add files in Settings › Library. Kestrel Lab finds each game's console from the file and keeps the file where it is: nothing is copied or moved.\n\nTo find games already on a drive, use Scan a drive on the same page. Kestrel Lab never downloads games: add copies of games you own.",
            "Add files", AddGamesPage),
        new("system-files", "A game asks for a BIOS, keys or firmware",
            "Some consoles need files from your own console: a BIOS for some disc consoles, keys for 3DS and Wii U games, firmware for the PS3 and Vita. Most consoles need nothing.\n\nSettings › Data › System files lists what each console uses, which files you've added and where each one goes. Add them there from your own console's dumps.",
            "System files", SystemFilesPage),
        new("no-keys-bios-games", "Can you send me keys, a BIOS, firmware or games?",
            "No. Kestrel Lab never includes or downloads games, BIOS files, firmware or console keys, and nobody working on it can send them. Make them from consoles and games you own; System files explains what each console needs."),
        new("game-runs-slowly", "A game runs slowly",
            "Try these in order:\n• Close other heavy programs, and plug a laptop in: on battery, Windows often slows the processor and graphics card.\n• In the game's settings (pause, then Game settings), lower the internal resolution if the console has one.\n• Turn off run-ahead for that game (Game settings › Run-ahead): it runs the console more than once per frame.\n• For PlayStation 2, GameCube, Wii, 3DS and later consoles, the graphics card matters most; laptops with two graphics cards should run Kestrel Lab on the faster one (Windows Settings › System › Display › Graphics).\n\nSome games are simply too heavy for some PCs."),
        new("game-crashed", "A game crashed or doesn't look right",
            "When a game closes, freezes or stops with an error, Kestrel Lab keeps a crash report: Settings › About › Crash reports. It shows what happened and lets you send it.\n\nFirst try the game with another emulator core if its console has more than one (Game settings › Core), and check the game file: Verify game file on its page compares it with known good copies.",
            "Crash reports", CrashReportsPage),
        new("update-kestrel", "Update Kestrel Lab before reporting a problem",
            "Many problems are already fixed in a newer build. Settings › About shows your version; Check now looks for a newer one, and Update now puts it in place. Your games, saves and settings stay."),
        new("report-problem", "How do I report a problem or ask for a feature?",
            "Settings › About › Help and feedback opens an email to the developer with your Kestrel Lab and Windows versions and your controllers: no game titles or file names. Nothing is sent until you send it.\n\nFor a problem, say which game and console, what you did and what happened, and attach the newest file from the Logs folder."),
        new("saves-location", "Where are my saves?",
            "In Kestrel Lab's data folder: Saves for the games' own saves, States for save states. Settings › Data shows the folder and can move it to another drive; your games stay where they are.\n\nSave backup makes one ZIP of every game's saves, which restores on another PC or on your phone. Cloud Sync keeps them in step with your other devices.",
            "Show data folder", "data"),
        new("import-saves", "Can I bring my saves from a console or another emulator?",
            "Usually, yes. Put the save file in the data folder's Saves folder, named like the game file (the same name with the save's own ending, such as .srm or .sav), then start the game. For the PlayStation, memory card files go in the same place.\n\nSaves from other emulators of the same console normally work; save states don't, as each emulator writes its own."),
        new("controllers", "How do I set up a controller?",
            "Connect it by USB or Bluetooth before or while Kestrel Lab is open; Xbox, PlayStation, Switch Pro and most other controllers work without setup. Settings › Controls shows what each button does for each console and lets you change it.\n\nA phone can be a controller too: Phones as controllers on the same page.",
            "Controls", ControlsPage),
        new("online", "How do I play with friends online?",
            "Pause a game that has online play and choose Play online to open a room, then send your friend the room's code. They join from Play online on their PC or phone with the same game. Settings › Playing › Online explains it step by step, with a short guide for each kind of console."),
        new("wii-motion", "Wii: how do I point and use motion?",
            "Point with the mouse over the picture, or with motion: pause the game and turn on Motion controls in Game settings, from a controller's gyro (DualSense, DualShock 4, Switch Pro, Joy-Con) or from a phone or app that sends DSU motion. Settings › Controls › Wii motion has the recenter button and the DSU server. The same choice in a 3DS game's settings tilts the console in games that use it."),
    };

    private HelpArticle? ShownArticle => After(_detail, HelpPrefix) is string id ? HelpArticles.FirstOrDefault(a => a.Id == id) : null;

    private void OpenHelp(string? articleId = null)
    {
        _detail = articleId == null ? HelpPage : HelpPrefix + articleId;
        _focus = 0;
        Build();
    }

    private void BuildHelp(StackPanel form)
    {
        form.Children.Add(Section(null, "Answers to what players ask most. For anything else, Help and feedback in Settings › About reaches the developer.",
            HelpArticles.Select(article => (Control)Row(article.Title, Chevron(""), () => OpenHelp(article.Id), Icons.Info)).ToArray()));
    }

    private void BuildHelpArticle(StackPanel form)
    {
        if (ShownArticle is not { } article) { OpenHelp(); return; }
        var rows = new List<Control>();
        if (article.Action is string action)
            rows.Add(Row(action, Chevron(""), () =>
            {
                if (article.Page == "data") OpenFolder(Models.AppPaths.Root);
                else { _detail = article.Page; _focus = 0; Build(); }
            }, Icons.Sparkle));
        form.Children.Add(Section(article.Title, article.Body, rows.ToArray()));
    }
}
