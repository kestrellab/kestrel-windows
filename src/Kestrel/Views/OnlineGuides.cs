using Avalonia.VisualTree;
using Kestrel.Design;
using Kestrel.Emulation;

namespace Kestrel.Views;

/// One line of a drawn screen. Kind: header, button, switch, value, text (a game's own menu line).
public sealed record GuideRow(string Kind, string Text, string Value = "");

/// A step: what to do, the screen to do it on (drawn), and which row to choose (-1: just look). `After` is that row's
/// value once it's chosen.
public sealed record GuideStep(string Caption, string Screen, GuideRow[] Rows, int Target = -1, string? After = null);

/// "How to play online" (iOS OnlineTutorial.swift), with this app's own screens and labels.
public sealed record OnlineGuide(string Id, string Title, string Note, GuideStep[] Steps)
{
    private static GuideRow Header(string text) => new("header", text);
    private static GuideRow Button(string text, string value = "") => new("button", text, value);
    private static GuideRow Switch(string text, bool on) => new("switch", text, on ? "on" : "off");
    private static GuideRow Value(string text, string value) => new("value", text, value);
    private static GuideRow[] Game(params string[] lines) => lines.Select(l => new GuideRow("text", l)).ToArray();

    private const string Servers = "Community servers", Entry = "DS, Wii, Dreamcast, GameCube and Switch";
    private static readonly GuideStep Open = new("Open Settings › Playing. Under Online, choose “" + Entry + "”.", "Settings",
        new[] { Header("Online"), Button("Join a friend's game…"), Button(Entry, "Off"), Value("PSP ad hoc", "Off") }, 2);
    private static GuideStep TurnOn(OnlinePlay.Console console) => new(
        $"Under {OnlinePlay.Title(console)}, turn on {OnlinePlay.FeatureName(console)}. The first time, read the note about community servers and choose Turn on.", Servers,
        new[] { Header(OnlinePlay.Title(console)), Switch(OnlinePlay.FeatureName(console), false) }, 1, "on");
    private static GuideStep Server(string pick) => new($"Under Nintendo Wi-Fi, pick a server. {pick}", Servers,
        new[] { Header("Nintendo Wi-Fi (DS and Wii)"), Value("Server", "WiiLink WFC"), Button("Update the server list") }, 1);

    public static readonly OnlineGuide[] All =
    {
        new("friend", "With a friend",
            "For the older consoles, such as NES, SNES, Mega Drive, Game Boy, GBA and PlayStation. Everyone needs their own copy of exactly the same game. A friend on an iPhone can join too, if the phone plays the game on the same core.", new GuideStep[]
            {
                new("Start the game, pause it and choose Play online.", "Paused", new[] { Button("Resume"), Button("Game settings"), Button("Play online · friends join with a code") }, 2),
                new("A room opens and its code is copied. Send it to your friends; it stays in the pause menu.", "Paused", new[] { Button("Resume"), Button("Online · room LJ32LB · 1 playing") }),
                new("Your friend opens Settings › Playing and chooses Join a friend's game…", "Your friend's Settings", new[] { Header("Online"), Button("Join a friend's game…"), Button(Entry, "Off") }, 1),
                new("They type the room code.", "Join a friend's game", new[] { Value("Room code", ""), Button("OK") }, 0, "LJ32LB"),
                new("The game starts on both PCs, with your game's progress and settings. Their own saves aren't touched.", "The game", Game("PLAYER 2 JOINED", "", "▶ 1 PLAYER GAME", "   2 PLAYER GAME")),
            }),
        new("psp", "PSP", "For games with an ad hoc mode, such as Monster Hunter Freedom Unite, Tekken 6 and Dissidia. Everyone has to pick the same server.", new GuideStep[]
            {
                new("Open Settings › Playing. Under Online, set PSP ad hoc to Community server.", "Settings", new[] { Header("Online"), Button(Entry, "Off"), Value("PSP ad hoc", "Off") }, 2, "Community server"),
                new("Pick a server. Everyone you play with must pick the same one.", "Settings", new[] { Header("Online"), Value("PSP ad hoc", "Community server"), Value("Server", "Choose") }, 2),
                new("Start the game and choose its ad hoc or multiplayer mode, then make or join a room.", "The game", Game("MULTIPLAYER", "", "▶ CREATE ROOM", "   JOIN ROOM")),
            }),
        new("nds", "DS", "For games that used Nintendo Wi-Fi Connection, such as Mario Kart DS, the Pokémon games, Animal Crossing: Wild World and Tetris DS.", new[]
            {
                Open, TurnOn(OnlinePlay.Console.nds), Server("Everyone you play with must use the same one."),
                new("Start the game and choose its Nintendo WFC option. The first time, it makes a new login and friend code.", "The game", Game("▶ NINTENDO WFC", "   FRIEND ROSTER", "", "Connecting…")),
            }),
        new("wii", "Wii", "For discs that used Nintendo Wi-Fi Connection. With WiiLink WFC, Mario Kart Wii and about 300 others work.", new[]
            {
                Open, TurnOn(OnlinePlay.Console.wii), Server("WiiLink WFC suits most Wii discs."),
                new("Start the game and choose its Nintendo WFC option. The first time, it makes a new login and friend code.", "The game", Game("▶ NINTENDO WFC (1P)", "   NINTENDO WFC (2P)", "", "Connecting…")),
            }),
        new("dreamcast", "Dreamcast", "Works with Phantasy Star Online, Quake III Arena, ChuChu Rocket!, Alien Front Online, Daytona USA and about 60 more.", new[]
            {
                Open, TurnOn(OnlinePlay.Console.dreamcast),
                new("Start the game and open its network or online menu. Any dial-up login works; DCNet suggests flycast1 and password.", "The game", Game("NETWORK SETTINGS", "User: flycast1", "Password: ********", "", "▶ CONNECT")),
                new("The game dials, and DCNet connects it to the community servers.", "The game", Game("DIALING…", "", "CONNECTED", "Welcome to the lobby")),
            }),
        new("gamecube", "GameCube", "Built in is for Phantasy Star Online and Homeland. XLink Kai is for the LAN games: Mario Kart: Double Dash!!, Kirby Air Ride and 1080° Avalanche.", new[]
            {
                Open, TurnOn(OnlinePlay.Console.gamecube),
                new("For Phantasy Star Online or Homeland, leave Adapter on Built in and the DNS server as it is.", Servers, new[] { Header("GameCube"), Value("Adapter", "Built in"), Value("DNS server", "Schtserv") }, 1),
                new("Start the game and choose its online option.", "The game", Game("▶ ONLINE", "", "Connecting…")),
                new("For a LAN game, run XLink Kai on a computer in your home, set Adapter to XLink Kai and enter that computer's address.", Servers, new[] { Header("GameCube"), Value("Adapter", "XLink Kai"), Value("XLink Kai address", "Not set") }, 2, "192.168.1.20"),
                new("Then start the game's LAN mode.", "The game", Game("LAN MODE", "", "▶ START", "Players: 2")),
            }),
        new("nintendoSwitch", "Switch", "For games' local wireless mode, such as Mario Kart 8 Deluxe, Super Smash Bros. Ultimate and Animal Crossing. Everyone needs the same game version. This is never Nintendo Switch Online.", new[]
            {
                Open, TurnOn(OnlinePlay.Console.nintendoSwitch),
                new("To play only with friends, choose Make a private room and send them the passphrase. Without one you join the public rooms.", Servers,
                    new[] { Header("Nintendo Switch"), Value("Room passphrase", "Public rooms"), Button("Make a private room") }, 2),
                new("Start the game and choose its local wireless mode. Friends with the same passphrase and game version appear there.", "The game", Game("LOCAL PLAY", "", "▶ CREATE ROOM", "   JOIN ROOM")),
            }),
    };
}

public sealed partial class SettingsView
{
    private const string OnlineGuidePage = "How to play online";
    private string _guide = "friend";
    private string? _guideFrom;
    private int _guideStep, _guideRun;
    private bool _guidePlaying;

    private void OpenGuide(string id)
    {
        _guideFrom = _detail;
        (_guide, _guideStep, _guidePlaying) = (id, 0, true);
        _detail = OnlineGuidePage;
        _focus = 1;
        Build();
        _scroll.Offset = default;
    }

    /// Plays like a short video: each step's screen appears, the ring moves to what to choose, it's chosen, then the next.
    private void BuildOnlineGuide(StackPanel form)
    {
        var guide = OnlineGuide.All.First(g => g.Id == _guide);
        var stage = new Border { Height = 250, CornerRadius = new CornerRadius(14), Background = KTheme.Black(0.45), BorderBrush = KTheme.Tint(0.15), BorderThickness = new Thickness(1), Padding = new Thickness(40, 14) };
        var caption = KTheme.Body("", 15, FontWeight.SemiBold).With(t => { t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; t.MinHeight = 42; });
        var play = KTheme.Body("", 14, opacity: 0.55);
        var written = new List<TextBlock>();

        void Draw(int phase)
        {
            var step = guide.Steps[_guideStep];
            stage.Child = GuideScreen(step, phase);
            caption.Text = step.Caption;
            play.Text = $"Step {_guideStep + 1} of {guide.Steps.Length}";
            for (var i = 0; i < written.Count; i++) written[i].Opacity = i == _guideStep ? 1 : 0.55;
        }

        void Play()
        {
            var run = ++_guideRun;
            void Later(double seconds, Action then) => DispatcherTimer.RunOnce(() =>
            {
                // Another step was picked, it was paused, or the page was left.
                if (run == _guideRun && _guidePlaying && _detail == OnlineGuidePage && stage.GetVisualRoot() != null) then();
            }, TimeSpan.FromSeconds(seconds));
            if (!_guidePlaying) { Draw(2); return; }
            Draw(0);
            var reads = 1.8 + guide.Steps[_guideStep].Caption.Length / 28.0;
            Later(0.9, () => Draw(1));
            Later(2.0, () => Draw(2));
            Later(2.0 + reads, () =>
            {
                if (_guideStep == guide.Steps.Length - 1) { _guidePlaying = false; Build(); return; }
                _guideStep++;
                Play();
            });
        }

        var names = OnlineGuide.All.Select(g => g.Title).ToArray();
        var box = new ComboBox { ItemsSource = names, MinWidth = 190, SelectedIndex = Array.FindIndex(OnlineGuide.All, g => g.Id == _guide) };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex < 0) return;
            (_guide, _guideStep, _guidePlaying) = (OnlineGuide.All[box.SelectedIndex].Id, 0, true);
            Build();
        };
        form.Children.Add(Section(null, guide.Note, Row("Guide for", box, () => box.SelectedIndex = (box.SelectedIndex + 1) % names.Length, Icons.Wifi)));
        form.Children.Add(UI.VStack(12, stage, caption));
        form.Children.Add(Section(null, null, Row(_guidePlaying ? "Pause" : "Play", play, () =>
        {
            if (!_guidePlaying && _guideStep == guide.Steps.Length - 1) _guideStep = 0;
            _guidePlaying = !_guidePlaying;
            Build();
        }, Icons.Play)));
        form.Children.Add(Section("Steps", null, guide.Steps.Select((step, index) =>
        {
            var text = KTheme.Body($"{index + 1}.  {step.Caption}", 14).With(t => { t.TextWrapping = TextWrapping.Wrap; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 10); });
            written.Add(text);
            return Row(step.Caption, null, () => { _guideStep = index; Play(); }, content: text);
        }).ToArray()));
        Play();
    }

    /// Phase 0: the screen; 1: the ring is on the row to choose; 2: it has been chosen.
    private static Control GuideScreen(GuideStep step, int phase)
    {
        var rows = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 440 };
        rows.Children.Add(KTheme.Body(step.Screen, 13, FontWeight.SemiBold, 0.6).With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        for (var i = 0; i < step.Rows.Length; i++)
        {
            var row = step.Rows[i];
            if (row.Kind == "header") { rows.Children.Add(KTheme.Body(row.Text.ToUpperInvariant(), 11, FontWeight.SemiBold, 0.55).Pad(12, 2, 0, 0)); continue; }
            if (row.Kind == "text") { rows.Children.Add(KTheme.Mono(row.Text, 15).Pad(12, 0, 0, 0)); continue; }
            var chosen = i == step.Target && phase == 2;
            var value = chosen && step.After != null ? step.After : row.Value;
            var line = new DockPanel { MinHeight = 26 };
            Control right = row.Kind == "switch" ? GuideSwitch(value == "on")
                : KTheme.Body(value, 13, opacity: 0.65).With(t => { t.TextWrapping = TextWrapping.NoWrap; t.VerticalAlignment = VerticalAlignment.Center; });
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
            line.Children.Add(KTheme.Body(row.Text, 14).With(t => { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; }));
            rows.Children.Add(new Border
            {
                Child = line,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 4),
                Background = KTheme.Tint(chosen ? 0.2 : 0.08),
                BorderThickness = new Thickness(2),
                BorderBrush = i == step.Target && phase > 0 ? KTheme.Brand : Brushes.Transparent,
            });
        }
        return rows;
    }

    private static Control GuideSwitch(bool on) => new Border
    {
        Width = 36, Height = 20, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center,
        Background = on ? KTheme.Solid(KTheme.V) : KTheme.Tint(0.2),
        Child = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Brushes.White, Margin = new Thickness(3, 0),
            HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        },
    };
}
