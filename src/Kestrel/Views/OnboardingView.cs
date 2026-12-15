using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The welcome tour (iOS OnboardingView): shown once to people who start Kestrel Lab for the first time with an empty
/// library, and again from Settings › Welcome tour. Six pages, the same as the iPhone's, with what's different on a PC
/// (folders instead of the Files app, recompilers instead of interpreters, keyboard and mouse). Arrow keys, the d-pad
/// or the mouse move between pages.
public sealed class OnboardingView : IPage
{
    private enum Page { welcome, yourGames, addGames, play, speed, extras }

    private static readonly Page[] Pages = Enum.GetValues<Page>();

    private readonly AppModel _app;
    private readonly Grid _root = new() { ClipToBounds = true };
    private readonly ContentControl _content = new();
    private readonly StackPanel _bar = new() { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border _skip;
    private readonly Drift _drift = new();
    private int _page;

    public Control View => _root;

    public OnboardingView(AppModel app)
    {
        _app = app;
        _root.Children.Add(new Border { Background = KTheme.Solid(KTheme.Graphite.Opacity(0.82)) });
        _root.Children.Add(new AuroraBackground { Opacity = 0.9 });
        _root.Children.Add(_drift);
        var scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 150) };
        _root.Children.Add(scroll);
        // Behind the buttons: the page fades into graphite.
        _root.Children.Add(new Border
        {
            Height = 190, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Background = KTheme.Vertical((KTheme.Graphite.Opacity(0), 0), (KTheme.Graphite, 0.4)),
        });
        _bar.VerticalAlignment = VerticalAlignment.Bottom;
        _bar.Margin = new Thickness(24, 0, 24, 28);
        _root.Children.Add(_bar);
        _skip = KTheme.Capsule(KTheme.Body("Skip", 15, FontWeight.SemiBold, 0.8), KTheme.Tint(0.1), 40, 18).Tap(() => Close(addGames: false));
        _skip.HorizontalAlignment = HorizontalAlignment.Right;
        _skip.VerticalAlignment = VerticalAlignment.Top;
        _skip.Margin = new Thickness(0, 18, 22, 0);
        _root.Children.Add(_skip);
        Show();
    }

    /// True on a first start with an empty library. Someone with games already (an earlier version, before the tour)
    /// never sees it.
    public static bool ShouldShow(AppModel app)
    {
        if (Program.OpenOnStart != null || Program.PlayOnStart != null || TestScripts.Script != null) return false;
        if (app.Settings.OnboardingDone) return false;
        if (app.Library.Games.Count > 0)
        {
            MarkDone(app);
            return false;
        }
        return true;
    }

    private static void MarkDone(AppModel app)
    {
        app.Settings.OnboardingDone = true;
        app.Settings.Save();
    }

    public void Activate() => _app.Pad.Push("onboarding", Handle, capturesMenu: true);

    public void Deactivate() => _app.Pad.Pop("onboarding");

    public void Refresh() { }

    private void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.right or PadCommand.nextTab when _page < Pages.Length - 1: Go(_page + 1); break;
            case PadCommand.left or PadCommand.previousTab or PadCommand.back when _page > 0: Go(_page - 1); break;
            case PadCommand.confirm:
                if (_page < Pages.Length - 1) Go(_page + 1);
                else Close(addGames: true);
                break;
            case PadCommand.secondary when _page == Pages.Length - 1: Close(addGames: false); break;
            case PadCommand.menu: Close(addGames: false); break;
        }
    }

    private void Go(int page)
    {
        _page = page;
        Show();
    }

    private void Close(bool addGames)
    {
        MarkDone(_app);
        _app.Window.CloseSheet();
        if (addGames) _app.Window.ShowSheet(new SettingsView(_app, SettingsView.AddGamesPage));
    }

    private bool IsLast => _page == Pages.Length - 1;

    private void Show()
    {
        var page = Pages[_page];
        _drift.IsVisible = page == Page.welcome;
        _skip.IsVisible = !IsLast;
        var column = new StackPanel { Spacing = 20, MaxWidth = 640, Margin = new Thickness(28, 64, 28, 24), HorizontalAlignment = HorizontalAlignment.Center };
        column.Children.Add(Lead(page));
        column.Children.Add(Detail(page));
        _content.Content = column;
        RiseIn(column, 0);

        _bar.Children.Clear();
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center };
        for (var i = 0; i < Pages.Length; i++)
        {
            var index = i;
            dots.Children.Add(new Border
            {
                Width = i == _page ? 22 : 7, Height = 7, CornerRadius = new CornerRadius(3.5),
                Background = i == _page ? KTheme.Brand : KTheme.Tint(0.25), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            }.Tap(() => Go(index)));
        }
        _bar.Children.Add(dots);
        if (IsLast)
        {
            _bar.Children.Add(Primary("Add files", () => Close(addGames: true)));
            _bar.Children.Add(KTheme.Body("Start playing", 16, FontWeight.SemiBold, 0.85)
                .With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Padding = new Thickness(12, 8); t.Background = Brushes.Transparent; })
                .Tap(() => Close(addGames: false)));
        }
        else _bar.Children.Add(Primary(_page == 0 ? "Get started" : "Continue", () => Go(_page + 1)));
    }

    // MARK: Pages

    /// How many consoles this copy plays (the iPhone says 18; a PC copy has more, and fewer when cores are missing).
    private static int ConsoleCount => Enum.GetValues<GameSystem>().Count(CoreCatalog.CanPlay);

    /// The newest consoles this copy plays, for the welcome sentence ("the Switch, Xbox 360 and PS3").
    private static string Newest
    {
        get
        {
            var names = new[] { (GameSystem.nintendoSwitch, "Switch"), (GameSystem.xbox360, "Xbox 360"), (GameSystem.ps3, "PS3") }
                .Where(n => CoreCatalog.CanPlay(n.Item1)).Select(n => n.Item2).ToList();
            if (names.Count == 0) return CoreCatalog.CanPlay(GameSystem.ps2) ? "the Wii and PS2" : "the Wii";
            return "the " + (names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1]);
        }
    }

    private Control Lead(Page page) => page switch
    {
        Page.welcome => UI.VStack(18, new WelcomeLogo(190), Heading("Welcome to Kestrel Lab",
            $"Play the games you own from {ConsoleCount} consoles, from the Atari 2600 to {Newest}, with a controller, the keyboard or the mouse.")
            .With(h => RiseIn(h, 0.75))),
        Page.yourGames => LeadStack(Icons.Disc, "Your games, your copies",
            "Kestrel Lab doesn't include or download games. Make copies of the discs and cartridges you own, and Kestrel Lab plays them."),
        Page.addGames => LeadStack(Icons.Plus, "How to add games", "It takes a minute the first time."),
        Page.play => LeadStack(Icons.Controller, "Play your way", "Every console comes with its own controls."),
        Page.speed => LeadStack(Icons.Speed, "What to expect",
            "On a PC, Kestrel Lab translates each console's code into your processor's own as it runs, so games run at full speed and at higher resolutions than the consoles drew."),
        _ => LeadStack(Icons.Sparkle, "Easy to miss", "A few things Kestrel Lab does that you might not find on your own."),
    };

    private Control Detail(Page page)
    {
        switch (page)
        {
            case Page.welcome:
                var marquee = new ConsoleMarquee();
                RiseIn(marquee, 1.0);
                return marquee;
            case Page.yourGames:
                return Card(
                    Row(Icons.Check, "Most consoles need nothing else", "Copy the game, add it, play."),
                    Row(Icons.Key, "A few need files from your console",
                        "Saturn and PC Engine CD games need your console's BIOS, and PS2 games play best with it. Settings › System files shows what each console needs."));
            case Page.addGames:
                return UI.VStack(18,
                    Card(
                        Step(1, "Keep your games in a folder", "On this PC or a drive plugged into it. ZIP and 7z archives work too."),
                        Step(2, "Add the folder", "Settings › Add files › Add a folder, or drop the folder on the window. Kestrel Lab looks in it and its subfolders, and again each time it opens."),
                        Step(3, "Kestrel Lab does the rest", "Each game goes under its console, with its cover art. BIOS files and manuals in the folder are picked up too.")),
                    Note("Kestrel Lab plays games where they are and never copies them. It can also look for games on a whole drive."));
            case Page.play:
                return Card(
                    Row(Icons.Controller, "Controllers", "Xbox, PlayStation, Switch and other controllers, by cable or Bluetooth. Kestrel Lab switches to them on its own."),
                    Row(Icons.Keyboard, "Keyboard and mouse", "Player 1 can play on the keyboard. The mouse is the DS stylus and the Wii Remote's pointer."),
                    Row(Icons.Menu, "Pausing", "Escape, or holding the controller's Menu button, pauses the game: saves, the game's settings and more."));
            case Page.speed:
                return UI.VStack(18,
                    Card(
                        Row(Icons.Check, "Most consoles run at full speed", "From the NES to the GameCube, Wii, PSP and 3DS, on most PCs from the last few years."),
                        Row(Icons.Flame, "PS2 is the hardest", "Most games play well on a recent PC. Some take a while to start: the console loads a lot before its first picture.")),
                    Note("A faster graphics card lets you raise each game's resolution in its settings."));
            default:
                return Card(
                    Row(Icons.History, "Rewind and fast-forward", "Hold Backspace to go back a few seconds, and Tab to speed up."),
                    Row(Icons.SaveState, "Saves as you play", "Kestrel Lab saves the game every minute while you play, so you can carry on from where you stopped."),
                    Row(Icons.Photo, "Screenshots", "F12 saves the game's picture to Pictures › Kestrel Lab."),
                    Row(Icons.Cloud, "Cloud Sync", "See your iPhone's saves and play history from its sync folder."));
        }
    }

    // MARK: Pieces

    private static Control LeadStack(string glyph, string title, string text)
    {
        var symbol = new Border
        {
            Width = 64, Height = 64, CornerRadius = new CornerRadius(18), Background = KTheme.Tint(0.08), HorizontalAlignment = HorizontalAlignment.Left,
            Child = KTheme.Icon(glyph, 28, KTheme.Brand).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
        };
        return UI.VStack(18, symbol, Heading(title, text));
    }

    private static StackPanel Heading(string title, string detail)
    {
        var heading = KTheme.Display(title, 34).With(t => t.TextWrapping = TextWrapping.Wrap);
        var text = KTheme.Body(detail, 17, opacity: 0.78).With(t => t.TextWrapping = TextWrapping.Wrap);
        return UI.VStack(8, heading, text);
    }

    private static Control Note(string text) => KTheme.Body(text, 15, opacity: 0.7).With(t => t.TextWrapping = TextWrapping.Wrap);

    internal static Border Card(params Control[] rows)
    {
        var card = KTheme.GlassCard(UI.VStack(16, rows), 22);
        card.Padding = new Thickness(18);
        return card;
    }

    internal static Control Row(string glyph, string title, string detail)
    {
        var icon = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = KTheme.Solid(KTheme.V.Opacity(0.14)), VerticalAlignment = VerticalAlignment.Top,
            Child = KTheme.Icon(glyph, 17, KTheme.Solid(KTheme.V)).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
        };
        return Line(icon, title, detail);
    }

    private static Control Step(int number, string title, string detail)
    {
        var badge = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = KTheme.Brand, VerticalAlignment = VerticalAlignment.Top,
            Child = KTheme.Display(number.ToString(), 17).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
        };
        return Line(badge, title, detail);
    }

    private static Control Line(Control lead, string title, string detail)
    {
        var text = UI.VStack(3,
            KTheme.Display(title, 17, FontWeight.SemiBold).With(t => t.TextWrapping = TextWrapping.Wrap),
            KTheme.Body(detail, 15, opacity: 0.72).With(t => t.TextWrapping = TextWrapping.Wrap));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        lead.Margin = new Thickness(0, 0, 14, 0);
        Grid.SetColumn(text, 1);
        grid.Children.Add(lead);
        grid.Children.Add(text);
        return grid;
    }

    internal static Control Primary(string title, Action action)
    {
        var button = KTheme.Capsule(KTheme.Display(title, 17, FontWeight.SemiBold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
            KTheme.Brand, 52, 24);
        button.Width = 420;
        button.MaxWidth = 420;
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        return button.Tap(action);
    }

    /// Fades a view in and lifts it into place, once, after `delay` seconds (iOS RiseIn).
    private static void RiseIn(Control view, double delay)
    {
        // Windows' Animation effects off: everything is in place at once.
        if (Access.ReduceMotion) return;
        var lift = new TranslateTransform(0, 18);
        view.RenderTransform = lift;
        view.Opacity = 0;
        view.Transitions = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromSeconds(0.6), Easing = new CubicEaseOut() } };
        lift.Transitions = new Transitions { new DoubleTransition { Property = TranslateTransform.YProperty, Duration = TimeSpan.FromSeconds(0.6), Easing = new CubicEaseOut() } };
        DispatcherTimer.RunOnce(() => { view.Opacity = 1; lift.Y = 0; }, TimeSpan.FromSeconds(Math.Max(0.02, delay)));
    }
}

/// The Kestrel Lab mark: it springs up into place, then keeps floating, over a breathing glow (iOS WelcomeLogo).
public sealed class WelcomeLogo : Grid
{
    private readonly DateTime _start = DateTime.UtcNow;
    private readonly TransformGroup _transform = new();
    private readonly ScaleTransform _scale = new(0.4, 0.4);
    private readonly RotateTransform _rotate = new(-14);
    private readonly TranslateTransform _move = new();
    private readonly Ellipse _glow;
    private readonly Image _mark;
    private readonly double _size;

    public WelcomeLogo(double size)
    {
        _size = size;
        Width = size;
        Height = size;
        HorizontalAlignment = HorizontalAlignment.Center;
        _glow = new Ellipse
        {
            Width = size * 0.72, Height = size * 0.72, Opacity = 0, Effect = new BlurEffect { Radius = size * 0.2 },
            Fill = new ConicGradientBrush
            {
                GradientStops = { new GradientStop(KTheme.Violet, 0), new GradientStop(KTheme.U, 0.33), new GradientStop(KTheme.V, 0.66), new GradientStop(KTheme.Violet, 1) },
            },
            RenderTransform = new ScaleTransform(0.9, 0.9),
        };
        _transform.Children.Add(_scale);
        _transform.Children.Add(_rotate);
        _transform.Children.Add(_move);
        _mark = new Image { Source = MainWindow.Mark, Width = size * 0.78, Height = size * 0.78, Opacity = 0, RenderTransform = _transform };
        Children.Add(_glow);
        Children.Add(_mark);
        AttachedToVisualTree += (_, _) => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Animate);
    }

    private void Animate(TimeSpan _)
    {
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        // Windows' Animation effects off: the mark stands in place, without the float.
        var still = Access.ReduceMotion;
        var t = still ? 1.2 : (DateTime.UtcNow - _start).TotalSeconds;
        // A damped spring into place over the first second (response 0.62, damping 0.62), then a slow float.
        var spring = 1 - Math.Exp(-6.3 * t) * Math.Cos(8.1 * t);
        var shown = Math.Clamp(spring, 0, 1.2);
        _scale.ScaleX = _scale.ScaleY = 0.4 + 0.6 * shown;
        _rotate.Angle = -14 * (1 - shown);
        var floating = t < 1.2 ? 0 : (1 - Math.Cos((t - 1.2) / 2.2 * Math.PI)) / 2;
        _move.Y = _size * 0.3 * (1 - shown) + (t < 1.2 ? _size * 0.01 : _size * (0.01 - 0.04 * floating));
        _mark.Opacity = Math.Clamp(t / 0.3, 0, 1);
        _glow.Opacity = 0.5 * Math.Clamp(t / 0.6, 0, 1);
        if (_glow.RenderTransform is ScaleTransform glow) glow.ScaleX = glow.ScaleY = 0.9 + 0.22 * floating;
        if (still) { _mark.Opacity = 1; _glow.Opacity = 0.5; return; }
        top.RequestAnimationFrame(Animate);
    }
}

/// The consoles in two rows sliding opposite ways, each chip with its console's colours (iOS ConsoleMarquee).
public sealed class ConsoleMarquee : StackPanel
{
    private readonly DateTime _start = DateTime.UtcNow;
    private readonly (StackPanel row, double speed, bool reversed)[] _rows;

    public ConsoleMarquee()
    {
        Spacing = 10;
        ClipToBounds = true;
        OpacityMask = KTheme.Linear(new RelativePoint(0, 0.5, RelativeUnit.Relative), new RelativePoint(1, 0.5, RelativeUnit.Relative),
            (Colors.Transparent, 0), (Colors.Black, 0.08), (Colors.Black, 0.92), (Colors.Transparent, 1));
        var systems = Enum.GetValues<GameSystem>().Where(CoreCatalog.CanPlay).ToArray();
        if (systems.Length == 0) systems = Enum.GetValues<GameSystem>();
        var half = systems.Length / 2;
        _rows = new[] { (Row(systems[..half]), 26.0, false), (Row(systems[half..]), 22.0, true) };
        foreach (var (row, _, _) in _rows)
            Children.Add(new Canvas { Height = 32, ClipToBounds = true, Children = { row } });
        AttachedToVisualTree += (_, _) => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Animate);
    }

    /// One row: the chips twice over, so it can wrap around without a gap.
    private static StackPanel Row(GameSystem[] systems)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        for (var copy = 0; copy < 2; copy++)
            foreach (var system in systems)
            {
                var (top, bottom) = system.Colors();
                var dot = new Ellipse
                {
                    Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center,
                    Fill = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative), (top, 0), (bottom, 1)),
                };
                var tag = KTheme.Body(system.Tag(), 12, FontWeight.Black, 0.92).With(t => { t.LetterSpacing = 0.8; t.VerticalAlignment = VerticalAlignment.Center; });
                row.Children.Add(new Border
                {
                    Height = 30, Padding = new Thickness(10, 0), CornerRadius = new CornerRadius(15), Background = KTheme.Tint(0.1),
                    BorderBrush = KTheme.Tint(0.08), BorderThickness = new Thickness(1),
                    Child = UI.HStack(7, dot, tag),
                });
            }
        return row;
    }

    private void Animate(TimeSpan _)
    {
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        var t = (DateTime.UtcNow - _start).TotalSeconds;
        foreach (var (row, speed, reversed) in _rows)
        {
            // Half the row is one full set of chips (with its trailing gap).
            var width = (row.Bounds.Width + row.Spacing) / 2;
            if (width <= 0) continue;
            var travel = Access.ReduceMotion ? 0 : t * speed % width;
            Canvas.SetLeft(row, reversed ? travel - width : -travel);
        }
        // Still with Animation effects off, once the rows have their width.
        if (Access.ReduceMotion && _rows.All(r => r.row.Bounds.Width > 0)) return;
        top.RequestAnimationFrame(Animate);
    }
}

/// Faint isometric tiles rising slowly behind the welcome page, in the brand's colours (iOS TexelDrift).
public sealed class Drift : Control
{
    private readonly DateTime _start = DateTime.UtcNow;

    private readonly record struct Mote(double X, double Speed, double Size, double Phase, Color Colour, double Sway);

    private static readonly Mote[] Motes = Enumerable.Range(0, 16).Select(i =>
    {
        var seed = (double)i;
        var colours = new[] { KTheme.Violet, KTheme.U, KTheme.V, KTheme.Hex(0x8EF5DF) };
        return new Mote((seed * 0.137 + 0.05) % 1, 0.018 + seed * 0.0071 % 0.03, 10 + seed * 7 % 22, seed * 0.293 % 1, colours[i % colours.Length], 6 + seed * 3 % 14);
    }).ToArray();

    public Drift()
    {
        IsHitTestVisible = false;
        AttachedToVisualTree += (_, _) => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Tick);
    }

    private void Tick(TimeSpan _)
    {
        if (TopLevel.GetTopLevel(this) is not { } top || this.GetVisualRoot() == null) return;
        if (IsEffectivelyVisible) InvalidateVisual();
        // Animation effects off: drawn once, standing still.
        if (Access.ReduceMotion) return;
        top.RequestAnimationFrame(Tick);
    }

    public override void Render(DrawingContext context)
    {
        var t = Access.ReduceMotion ? 0 : (DateTime.UtcNow - _start).TotalSeconds;
        var size = Bounds.Size;
        foreach (var mote in Motes)
        {
            var progress = (mote.Phase + t * mote.Speed) % 1;
            var y = size.Height * (1.08 - progress * 1.16);
            var x = size.Width * mote.X + Math.Sin(t * 0.6 + mote.Phase * 6) * mote.Sway;
            // Brightest mid-screen, fading at the top and bottom.
            var alpha = 0.22 * Math.Sin(progress * Math.PI);
            double w = mote.Size, h = mote.Size * 0.58;
            var diamond = new StreamGeometry();
            using (var g = diamond.Open())
            {
                g.BeginFigure(new Point(x, y - h / 2), true);
                g.LineTo(new Point(x + w / 2, y));
                g.LineTo(new Point(x, y + h / 2));
                g.LineTo(new Point(x - w / 2, y));
                g.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(mote.Colour.Opacity(alpha)), null, diamond);
        }
    }
}
