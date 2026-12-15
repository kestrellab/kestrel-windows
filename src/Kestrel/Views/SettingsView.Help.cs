using Avalonia.Controls;
using Kestrel.Design;

namespace Kestrel.Views;

/// Help (the iPhone's HelpGuideView and kestrel_help.json, written for the PC): short answers to what players ask most,
/// in groups, with a search over titles, keywords and answers, and a way from each to the page that fixes it.
/// Settings › About › Help.
public sealed partial class SettingsView
{
    private const string HelpPage = "Help";
    private const string HelpPrefix = "Help:";

    private sealed record HelpArticle(string Id, string Title, string[] Keywords, string Body, string? Action = null, string? Page = null);
    private sealed record HelpSection(string Title, HelpArticle[] Articles);

    private static readonly HelpSection[] HelpSections =
    {
        new("Getting started", new HelpArticle[]
        {
            new("add-games", "How do I add games?", new[] { "add games", "import", "zip", "7z", "rar", "folder", "drive", "library", "scan" },
                "Kestrel Lab doesn't come with any games. It plays files you made yourself from cartridges and discs you own.\n\n• Drag game files or folders onto the Kestrel Lab window, or use Add files in Settings › Library. Archives such as ZIP and 7z are opened for you.\n• Scan a drive on the same page finds the games already on a drive.\n\nKestrel Lab works out the console for each file and keeps the file where it is: nothing is copied or moved. Settings › Library › What each console takes lists the file types every console takes.",
                "Add files", AddGamesPage),
            new("system-files", "A game asks for a BIOS, keys or firmware", new[] { "bios", "keys", "firmware", "system files", "ps2 bios", "needs bios" },
                "A few consoles need files that come from your own console: a BIOS for some disc consoles, keys for 3DS and Wii U games, firmware for the PS3 and Vita. Most consoles need nothing.\n\nSettings › Data › System files shows which ones each console can use, whether they are installed and where each one goes. Add them there, or drop them onto the window with your games: Kestrel Lab sends BIOS files to System files on its own.\n\nKestrel Lab never includes or downloads these files. Use your own.",
                "System files", SystemFilesPage),
            new("own-files-only", "Can you send me games, a BIOS, keys or firmware?", new[] { "download games", "roms", "where to get", "send bios", "send keys", "firmware download" },
                "No. Kestrel Lab doesn't include, download or share games or system files, and the developer can't send them either. Use the files from your own consoles, cartridges and discs."),
            new("supported-pcs", "Which PCs can run Kestrel Lab?", new[] { "requirements", "windows 10", "windows 11", "which pc", "compatible", "older pc", "laptop", "graphics card" },
                "Kestrel Lab needs 64-bit Windows 10 or 11. Older consoles run well on almost any PC. The heaviest ones, such as PlayStation 2, GameCube, Wii, 3DS, Wii U and later consoles, want a recent processor and a graphics card with up-to-date drivers."),
        }),
        new("When something goes wrong", new HelpArticle[]
        {
            new("game-runs-slowly", "A game runs slowly", new[] { "slow", "lag", "fps", "frame rate", "stutter", "performance", "speed", "laptop", "battery" },
                "The newest consoles Kestrel Lab plays ask the most of your PC. Things that help:\n\n• Settings › Display › Show the frame rate while playing tells you how fast the game really runs.\n• Close other heavy programs, and plug a laptop in: on battery, Windows often slows the processor and graphics card.\n• In the game's settings (pause, then Game settings), lower the internal resolution if the console has one, and turn off run-ahead.\n• Laptops with two graphics cards should run Kestrel Lab on the faster one (Windows Settings › System › Display › Graphics).\n\nSome games are simply too heavy for some PCs."),
            new("closes-without-error", "Kestrel Lab closes during a game with no message", new[] { "memory", "out of memory", "ram", "closes", "no error", "quits", "disappears", "driver", "crash" },
                "When a PC runs out of memory, or the graphics driver stops, Windows can close Kestrel Lab without a message. This happens most with heavy consoles on PCs with less memory.\n\n• Close other programs before you play.\n• Update your graphics card's driver.\n• Lower the game's internal resolution in its Game settings.\n\nThe next time you open Kestrel Lab, it opens a report about it, with what Windows recorded. Sending it helps find the cause.",
                "Crash reports", CrashReportsPage),
            new("file-too-small", "A game file won't open and looks far too small", new[] { "onedrive", "cloud", "not downloaded", "file too small", "bytes", "empty file", "online only", "incomplete" },
                "A game that is only a few hundred bytes, or only a few KB, usually isn't really on the PC: it is an online-only file in OneDrive (or another cloud drive's folder), or a copy or download that stopped early.\n\nIn File Explorer, right-click the file or its folder and choose Always keep on this device, wait for it to finish downloading, then add it to Kestrel Lab again. A copy that stopped early has to be copied again from your own console or disc."),
            new("game-crashed", "A game crashed or doesn't look right", new[] { "crash", "crashed", "freeze", "black screen", "glitch", "bug", "send report", "crash reports" },
                "When a game can't start or stops with an error, its problem card has Send report and Copy. When Kestrel Lab closed during a game, the report opens the next time you open the app.\n\nEvery report is also kept in Settings › About › Crash reports, so you can send it later.\n\nFor anything else, such as wrong graphics or sound, try the game with another emulator core if its console has more than one (Game settings › Core), check the file with Verify game file on its page, then use Settings › About › Report a problem and say which game and console, and what you saw.",
                "Crash reports", CrashReportsPage),
            new("update-kestrel", "Update Kestrel Lab before reporting a problem", new[] { "update", "new version", "build", "check for updates" },
                "Many problems are already fixed in a newer build. Settings › About shows your version; Check now looks for a newer one, and Update now puts it in place. Your games, saves and settings stay."),
        }),
        new("Consoles", new HelpArticle[]
        {
            new("n3ds", "3DS: playing games and fixing start-up messages", new[] { "3ds", ".cia", "cia", "3dsx", "cci", "cxi", "aes_keys.txt", "seeddb", "encrypted", "update", "dlc", "virtual console" },
                "Kestrel Lab opens 3DS games as .3ds, .cci, .cxi, .cia and .3dsx files.\n\n• Encrypted games need the keys from your own 3DS (aes_keys.txt, and seeddb.bin for newer games) in Settings › System files. Kestrel Lab then decrypts a copy in its data folder the first time you play; your own file is never changed. A copy decrypted on your console works as well.\n• Updates and DLC (.cia) are added the same way as a game. Add the game itself first.\n• A message about the header, or about a damaged or incomplete file, means the copy is broken. Copy it again from your console.\n• Game Boy Advance titles packaged for the 3DS can't run in the 3DS emulator. Play the Game Boy Advance game itself instead.\n• A message with an error number: add the game again. If it still doesn't start, use Send report on the message.",
                "System files", SystemFilesPage),
            new("vita", "PlayStation Vita: playing games", new[] { "vita", "vpk", "eboot.bin", "sce_sys", "sce_pfs", "pkg", "license", "licence", "rif", "work.bin", "zrif", "encrypted" },
                "Add a Vita game from your own Vita as a .vpk, a .zip or .7z archive, or a complete game folder. Keep eboot.bin, sce_sys and all of the game's other files together.\n\n• A store package (.pkg) is installed for you when you add it with its licence from your own Vita: the work.bin or .rif, or the same licence as a zRIF.\n• The Vita's system software (PSVUPDAT.PUP) goes in Settings › System files.\n\nNothing is downloaded and nothing connects to Sony.",
                "System files", SystemFilesPage),
            new("wiiu", "Wii U: game formats and start-up messages", new[] { "wii u", "wua", "wud", "wux", "rpx", "title.tmd", "title.tik", "keys.txt", "game folder", "update", "dlc", "cemu" },
                "Kestrel Lab plays Wii U games as:\n\n• A .wua file. It needs no keys.\n• An installed game folder with code, content and meta inside. Add the whole folder.\n• A .wud or .wux disc image, which needs the disc keys file (keys.txt) from your own Wii U in Settings › System files.\n• A homebrew .rpx.\n\nIf a game doesn't start:\n\n• An update or DLC is not a game: add the base game first, then the update or DLC, which is installed for it.\n• \"Incomplete\" or \"couldn't open\" files: copy the whole game again, then add it again.\n• A missing ticket or key: an installed folder needs its title.tik and title.tmd files; a disc image needs keys.txt.\n• Missing meta files: the folder lacks meta\\meta.xml, code\\app.xml or code\\cos.xml. Copy the whole game folder again.\n• The graphics couldn't start: update your graphics card's driver, then try again.",
                "System files", SystemFilesPage),
            new("wii-motion", "Wii: how do I point and use motion?", new[] { "wii", "pointer", "motion", "gyro", "dsu", "recenter", "wiimote", "tilt" },
                "Point with the mouse over the picture, or with motion: pause the game and turn on Motion controls in Game settings, from a controller's gyro (DualSense, DualShock 4, Switch Pro, Joy-Con) or from a phone or app that sends DSU motion. Settings › Controls › Wii motion has the recenter button and the DSU server. The same choice in a 3DS game's settings tilts the console in games that use it."),
        }),
        new("Saves", new HelpArticle[]
        {
            new("saves-location", "Where are my saves, and how do I keep them safe?", new[] { "saves", "save files", "where", "backup", "cloud sync", "lost saves", "data folder" },
                "In Kestrel Lab's data folder: Saves for the games' own saves, States for save states. Settings › Data shows the folder and can move it to another drive; your games stay where they are.\n\n• Save backup makes one ZIP of every game's saves, which restores on another PC or on your phone.\n• Cloud Sync keeps them in step with your other devices.",
                "Show data folder", "data"),
            new("import-saves", "Can I bring saves from my console or another emulator?", new[] { "import saves", "export saves", "transfer", "other emulator", "sav", "srm", "memory card" },
                "Usually, yes. Drop the save file onto the Kestrel Lab window, or add it with Add files: it goes to the game whose file has the same name (\"Game (USA).srm\" to \"Game (USA).gba\"). Battery saves (.srm, .sav and the like), PlayStation memory cards and GameCube .gci saves all work this way.\n\nSaves from other emulators of the same console normally work; save states usually don't, as each emulator writes its own.",
                "Add files", AddGamesPage),
        }),
        new("Controllers and online play", new HelpArticle[]
        {
            new("controllers", "How do I set up a controller?", new[] { "controller", "gamepad", "xbox", "dualsense", "bluetooth", "buttons", "keyboard", "mapping" },
                "Connect it by USB or Bluetooth before or while Kestrel Lab is open; Xbox, PlayStation, Switch Pro and most other controllers work without setup. Settings › Controls shows what each button does for each console and lets you change it.\n\nA phone can be a controller too: Phones as controllers on the same page.",
                "Controls", ControlsPage),
            new("online", "How do I play with friends online?", new[] { "online", "netplay", "friend", "room", "code", "multiplayer" },
                "Pause a game that has online play and choose Play online to open a room, then send your friend the room's code. They join from Play online on their PC or phone with the same game. Settings › Playing › Online explains it step by step, with a short guide for each kind of console."),
        }),
        new("Reports and feedback", new HelpArticle[]
        {
            new("report-problem", "How do I report a problem?", new[] { "report a problem", "bug report", "support", "error message", "email", "log" },
                "Open Settings › About › Report a problem. Pick the console, name the game, paste the exact error message if there was one, and say what happened.\n\nYou can attach Kestrel Lab's recent log, which shows what the emulator was doing. It never holds your keys, BIOS, game files or account details.\n\nSending opens an email to the developer with your answers and your PC's details. Nothing is sent until you send it.",
                "Report a problem", ReportProblemPage),
            new("report-game", "How do I say how well a game runs?", new[] { "how does it run", "compatibility", "rating", "works", "playable", "fps" },
                "Open the game's page and choose \"How does it run for you?\". Kestrel Lab writes an email with the game, console, your PC, the app version and the frame rate it recorded filled in, and you add what you saw: speed, sound, graphics or controls. One line is enough."),
            new("contact", "How do I contact the developer?", new[] { "email", "contact", "feedback", "idea", "suggestion", "write" },
                "Settings › About › Send feedback opens an email for ideas and suggestions. For a game or an error, Report a problem is better: it adds the details needed to look into it.\n\nYou can also write to " + DeveloperContact.Email + " directly."),
        }),
    };

    private static IEnumerable<HelpArticle> HelpArticles => HelpSections.SelectMany(section => section.Articles);

    private HelpArticle? ShownArticle => After(_detail, HelpPrefix) is string id ? HelpArticles.FirstOrDefault(a => a.Id == id) : null;

    private string _helpQuery = "";
    private TextBox? _helpSearch;

    private void OpenHelp(string? articleId = null)
    {
        _detail = articleId == null ? HelpPage : HelpPrefix + articleId;
        _focus = 0;
        Build();
        _scroll.Offset = default;
    }

    /// Every word of the search is in the article's title, keywords or answer.
    private static bool HelpMatches(HelpArticle article, string[] words)
    {
        var text = Plain(article.Title + " " + string.Join(" ", article.Keywords) + " " + article.Body);
        return words.All(text.Contains);
    }

    private Control HelpSearchBox()
    {
        if (_helpSearch == null)
        {
            _helpSearch = new TextBox { Watermark = "Search help", Margin = new Thickness(4, 0) }.Named("Search help");
            _helpSearch.TextChanged += (_, _) =>
            {
                var text = _helpSearch.Text ?? "";
                if (text == _helpQuery) return;
                _helpQuery = text;
                // As Settings' own search: the page is built again around the box, which keeps the cursor.
                Dispatcher.UIThread.Post(() =>
                {
                    if (_detail != HelpPage) return;
                    var caret = _helpSearch.CaretIndex;
                    _focus = 0;
                    Build();
                    _scroll.Offset = default;
                    _helpSearch.Focus();
                    _helpSearch.CaretIndex = caret;
                });
            };
        }
        (_helpSearch.Parent as Panel)?.Children.Remove(_helpSearch);
        return _helpSearch;
    }

    private void BuildHelp(StackPanel form)
    {
        form.Children.Add(HelpSearchBox());
        var words = Plain(_helpQuery).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Control ArticleRow(HelpArticle article) => Row(article.Title, Chevron(""), () => OpenHelp(article.Id), Icons.Info);
        if (words.Length > 0)
        {
            var found = HelpArticles.Where(article => HelpMatches(article, words)).ToList();
            form.Children.Add(found.Count == 0
                ? Section(null, $"No answers for \"{_helpQuery.Trim()}\". Try other words, or use Report a problem in Settings › About.", Row("Report a problem", Chevron(""), OpenReportProblem, Icons.Info))
                : Section(found.Count == 1 ? "1 answer" : $"{found.Count} answers", null, found.Select(ArticleRow).ToArray()));
            return;
        }
        var first = true;
        foreach (var section in HelpSections)
        {
            form.Children.Add(Section(section.Title,
                first ? "Answers to what players ask most. For anything else, Report a problem and Send feedback in Settings › About reach the developer." : null,
                section.Articles.Select(ArticleRow).ToArray()));
            first = false;
        }
    }

    private void BuildHelpArticle(StackPanel form)
    {
        if (ShownArticle is not { } article) { OpenHelp(); return; }
        var rows = new List<Control>();
        if (article.Action is string action)
            rows.Add(Row(action, Chevron(""), () =>
            {
                if (article.Page == "data") OpenFolder(Models.AppPaths.Root);
                else if (article.Page == ReportProblemPage) OpenReportProblem();
                else { _detail = article.Page; _focus = 0; Build(); }
            }, Icons.Sparkle));
        form.Children.Add(Section(article.Title, article.Body, rows.ToArray()));
        // The others in its group, as the iPhone's article page lists them under it.
        if (HelpSections.FirstOrDefault(section => section.Articles.Contains(article)) is { } group && group.Articles.Length > 1)
            form.Children.Add(Section("More in " + group.Title, null,
                group.Articles.Where(other => other != article).Select(other => (Control)Row(other.Title, Chevron(""), () => OpenHelp(other.Id), Icons.Info)).ToArray()));
    }
}
