using Avalonia.Media.Imaging;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// The "Jump back in" layouts (the iPhone's SpotlightDeck and its spotlight row).
public enum DeckStyle { spotlight, stacks, cinema, spines }

public static class DeckStyles
{
    public static DeckStyle Parse(string? value) => Enum.TryParse<DeckStyle>(value, out var style) ? style : DeckStyle.spotlight;

    public static string Title(this DeckStyle style) => style switch
    {
        DeckStyle.stacks => "Book stacks",
        DeckStyle.cinema => "Cinema",
        DeckStyle.spines => "Spines",
        _ => "Spotlight row",
    };
}

/// Recent games laid out in one of four ways, all from one continuous position in games (1.4 is 40% of the way from the
/// second game to the third). Dragging, the mouse wheel or the arrow keys move it, and a spring settles it on a game. It
/// turns like a wheel (the iPhone's DeckWheel): let go while moving, it runs on, further the faster it went; a click stops it.
/// every card's place, size, angle and order is worked out from the position on each frame, so it moves continuously.
public sealed class JumpBackDeck : Canvas
{
    private readonly AppModel _app;
    private IReadOnlyList<Game> _games = Array.Empty<Game>();
    private readonly List<Card> _cards = new();
    private DeckStyle _style;
    private double _position, _target, _velocity;
    private readonly DispatcherTimer _spring;
    // Cinema's stage (two pictures blended) and the details shared by stacks and cinema.
    private readonly Image _heroA = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly Image _heroB = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly Border _hero, _heroShade;
    // Not clipped to its own box, as controls with a template are: that cut the Play button's glow off square.
    private readonly ContentControl _info = new() { ClipToBounds = false };
    private readonly TextBlock _upNext = KTheme.Body("UP NEXT ›", 10.5, FontWeight.Heavy, 0.55);
    private int _infoFor = -1;
    private double _k = 1;

    /// The position moved (the backdrop follows it).
    public event Action<double>? Moved;
    /// The game the deck rests on changed.
    public event Action<int>? Settled;

    public double Position => _position;
    public int Current => _games.Count == 0 ? 0 : Math.Clamp((int)Math.Round(_position), 0, _games.Count - 1);
    public IReadOnlyList<Game> Games => _games;

    public JumpBackDeck(AppModel app)
    {
        _app = app;
        ClipToBounds = false;
        Background = Brushes.Transparent;
        _spring = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => Step());
        var stage = new Grid { Children = { _heroA, _heroB }, IsHitTestVisible = false };
        // The art fades into the page at its left and its bottom.
        var bottomFade = new Border
        {
            Child = stage, IsHitTestVisible = false,
            OpacityMask = KTheme.Vertical((Colors.Black, 0.6), (Colors.Transparent, 1)),
        };
        _hero = new Border
        {
            Child = bottomFade, IsHitTestVisible = false,
            OpacityMask = KTheme.Linear(new RelativePoint(0, 0.5, RelativeUnit.Relative), new RelativePoint(1, 0.5, RelativeUnit.Relative),
                (Colors.Transparent, 0), (Colors.Black, 0.3)),
        };
        _heroShade = new Border
        {
            IsHitTestVisible = false,
            Background = KTheme.Linear(new RelativePoint(0, 0.5, RelativeUnit.Relative), new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                (Colors.Black.Opacity(0.55), 0), (Colors.Transparent, 1)),
        };
        _upNext.Cursor = new Cursor(StandardCursorType.Hand);
        _upNext.Tap(() => SettleTo(Current + 1));
        SizeChanged += (_, _) => LayoutCards();
        PointerWheelChanged += (_, e) =>
        {
            var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
            if (delta == 0 || _games.Count < 2) return;
            SettleTo((int)Math.Round(_target) + (delta < 0 ? 1 : -1));
            e.Handled = true;
        };
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) =>
        {
            if (_pressAt == null) return;
            _pressAt = null;
            _dragging = false;
            SettleTo((int)Math.Round(_position));
        };
    }

    public DeckStyle Style
    {
        get => _style;
        set
        {
            if (_style == value && _cards.Count > 0) return;
            _style = value;
            Rebuild();
        }
    }

    /// How tall the deck wants to be at a width.
    public double HeightFor(double width)
    {
        var k = Math.Clamp(width / 1000, 1.0, 1.5);
        if (_style == DeckStyle.spotlight) return SpotWidth(width) / ArtKind.wide.AspectRatio() + 30;
        // Cinema is the top of the home: its art is the backdrop, so the deck is the room for the words and the strip.
        if (_style == DeckStyle.cinema) return Math.Clamp(width * 0.24, 250 * k, 480);
        return 236 * k;
    }

    private string _pictures = "";
    private static string Stamp(string? picture) => picture != null && File.Exists(picture) ? $"+{File.GetLastWriteTimeUtc(picture).Ticks}" : "-";

    public void SetGames(IReadOnlyList<Game> games, int? select = null)
    {
        // A cover found or chosen since is shown too.
        var pictures = string.Join("|", games.Select(g => $"{g.Id}{Stamp(CoverArt.PathFor(g))}{Stamp(CoverArt.WidePath(g))}"));
        var same = pictures == _pictures;
        _pictures = pictures;
        _games = games;
        if (!same) _heroes.Clear();
        if (!same) Rebuild();
        var at = Math.Clamp(select ?? Current, 0, Math.Max(0, games.Count - 1));
        _position = _target = at;
        _velocity = 0;
        LayoutCards();
    }

    /// Moves to another game, by a spring.
    public void SettleTo(int index)
    {
        if (_games.Count == 0) return;
        _target = Math.Clamp(index, 0, _games.Count - 1);
        // SwiftUI's spring(response: 0.5, dampingFraction: 0.84).
        _omega = 2 * Math.PI / 0.5;
        _damping = 0.84;
        _spring.Start();
    }

    /// Lets go of the wheel at `speed` games a second, taken hold of at `from`: it slows evenly to a stop on a game, and
    /// a gentle swipe still moves one.
    private void Spin(double from, double speed)
    {
        if (_games.Count == 0) return;
        var v = Math.Clamp(speed, -16, 16);
        double start = Math.Round(from), moved = _position - from, end = Math.Round(_position + v * (0.2 + 0.02 * Math.Abs(v)));
        if (end == start)
        {
            if ((moved > 0.02 && speed > 1) || (moved > 0.2 && speed > -0.5)) end = start + 1;
            else if ((moved < -0.02 && speed < -1) || (moved < -0.2 && speed < 0.5)) end = start - 1;
        }
        _target = Math.Clamp(end, 0, _games.Count - 1);
        var way = _target - _position;
        _damping = 1;
        _omega = 9;
        _velocity = 0;
        if (way * v > 0)
        {
            _omega = Math.Clamp(v / way, Math.Abs(way) < 1.5 ? 5 : 2, 12.5);
            _velocity = v;
        }
        _spring.Start();
    }

    /// 1 when the deck rests on a game, 0 between two. Games that fly past on the way to another keep their details.
    private double Resting(double quickness) =>
        Math.Abs(_target - _position) > 1.5 ? 0 : Math.Max(0, 1 - Math.Abs(_position - Math.Round(_position)) * quickness);

    public void StepBy(int delta) => SettleTo((int)Math.Round(_target) + delta);

    // MARK: Motion

    private double _omega = 2 * Math.PI / 0.5, _damping = 0.84;

    private void Step()
    {
        const double dt = 0.015;
        var before = Current;
        // Windows' Animation effects off: the deck goes straight to the game.
        if (Access.ReduceMotion) { _position = _target; _velocity = 0; }
        _velocity += (-_omega * _omega * (_position - _target) - 2 * _damping * _omega * _velocity) * dt;
        _position += _velocity * dt;
        if (Math.Abs(_position - _target) < 0.001 && Math.Abs(_velocity) < 0.01)
        {
            _position = _target;
            _velocity = 0;
            _spring.Stop();
            Settled?.Invoke(Current);
        }
        LayoutCards();
        if (Current != before && Math.Abs(_target - _position) <= 1.5) Settled?.Invoke(Current);
    }

    private Point? _pressAt;
    private double _pressPosition;
    private bool _dragging;
    /// The press stopped a turning wheel, so it isn't also a click on a card.
    private bool _held;
    private readonly List<(long at, double x)> _trail = new();

    private double StepLength => (_style switch { DeckStyle.stacks => 190, DeckStyle.cinema => 178, DeckStyle.spines => 130, _ => 400 }) * _k;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressAt = e.GetPosition(this);
        _pressPosition = _position;
        _dragging = false;
        _trail.Clear();
        _held = _spring.IsEnabled && Math.Abs(_position - _target) > 0.1;
        if (!_held) return;
        _spring.Stop();
        _velocity = 0;
        _target = _position;
        LayoutCards();
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressAt is not Point start || _games.Count < 2) return;
        var dx = e.GetPosition(this).X - start.X;
        var now = System.Environment.TickCount64;
        _trail.Add((now, dx));
        _trail.RemoveAll(t => now - t.at > 100);
        if (!_dragging && Math.Abs(dx) < 10) return;
        if (!_dragging) { _dragging = true; e.Pointer.Capture(this); }
        _spring.Stop();
        _velocity = 0;
        _position = Math.Clamp(_pressPosition - dx / StepLength, -0.35, _games.Count - 1 + 0.35);
        _target = _position;
        LayoutCards();
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        var dragged = _dragging;
        _pressAt = null;
        _dragging = false;
        if (!dragged)
        {
            if (_held) SettleTo((int)Math.Round(_position));
            return;
        }
        e.Pointer.Capture(null);
        e.Handled = true;
        // How fast it was moving over the last tenth of a second; nothing when it was held still before letting go.
        double speed = 0;
        if (_trail.Count > 1 && System.Environment.TickCount64 - _trail[^1].at < 60 && _trail[^1].at - _trail[0].at >= 8)
            speed = -(_trail[^1].x - _trail[0].x) / StepLength * 1000 / (_trail[^1].at - _trail[0].at);
        Spin(_pressPosition, speed);
    }

    /// A card was clicked: the front one opens its page, another comes to the front. Not at the end of a drag.
    private void Clicked(int index)
    {
        if (_held) return;
        if (index == Current && Math.Abs(_position - index) < 0.05) _app.OpenGame(_games[index]);
        else SettleTo(index);
    }

    // MARK: Cards

    private sealed class Card
    {
        public Border Host = null!, Face = null!, Dim = null!, Ring = null!;
        public Control? Overlay, Buttons, SpineTitle;
        public GameArtwork Art = null!;
        public Border? SpineShade;
        /// The spine's picture, width over height; 0 without one.
        public double Shape;
        public double BookWidth;
        public ContentControl SpineInfo = null!;
        public Game Game = null!;
    }

    private void Rebuild()
    {
        Children.Clear();
        _cards.Clear();
        _infoFor = -1;
        for (var i = 0; i < _games.Count; i++)
        {
            var index = i;
            var game = _games[i];
            var card = new Card { Game = game };
            var grid = new Grid();
            card.Art = new GameArtwork(game, showsTitle: false, wide: true, standsLeft: _style == DeckStyle.spines);
            if (_style == DeckStyle.spines)
            {
                // The picture is always as large as the open book, seen through a book as wide as it is now.
                card.Art.IsHitTestVisible = false;
                grid.Children.Add(new Canvas { Children = { card.Art } });
                if (CoverArt.LoadFor(game, 2, wide: true) is { } cover) card.Shape = cover.PixelSize.Width / (double)Math.Max(1, cover.PixelSize.Height);
            }
            else grid.Children.Add(card.Art);
            card.Dim = new Border { Background = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
            if (_style == DeckStyle.spotlight)
            {
                // The console, title and facts over the card's lower edge; the buttons only on the front card.
                var shade = new Border
                {
                    IsHitTestVisible = false,
                    Background = KTheme.Vertical((Colors.Transparent, 0.42), (Colors.Black.Opacity(0.5), 0.7), (Colors.Black.Opacity(0.8), 1)),
                };
                var text = Details(game, 21, buttons: false);
                var buttons = Buttons(game);
                var row = new DockPanel { Margin = new Thickness(16), VerticalAlignment = VerticalAlignment.Bottom };
                DockPanel.SetDock(buttons, Dock.Right);
                buttons.VerticalAlignment = VerticalAlignment.Bottom;
                row.Children.Add(buttons);
                row.Children.Add(text);
                // Darker only where the words are, and only on the card in front, which is the one that shows them.
                card.Overlay = new Grid { Children = { shade, row } };
                grid.Children.Add(card.Overlay);
                card.Buttons = buttons;
            }
            if (_style == DeckStyle.spines)
            {
                card.SpineShade = new Border { IsHitTestVisible = false };
                grid.Children.Add(new Canvas { Children = { card.SpineShade } });
                // The title up the spine, read bottom to top as on a book's spine.
                var title = KTheme.Display(game.DisplayTitle, 13);
                title.TextWrapping = TextWrapping.NoWrap;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                var holder = new LayoutTransformControl { Child = title, LayoutTransform = new RotateTransform(-90), IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 0, 14) };
                card.SpineTitle = holder;
                grid.Children.Add(holder);
                card.SpineInfo = new ContentControl { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
                grid.Children.Add(card.SpineInfo);
            }
            grid.Children.Add(card.Dim);
            card.Ring = new Border { BorderBrush = KTheme.Brand, BorderThickness = new Thickness(2.5), Opacity = 0, IsHitTestVisible = false };
            grid.Children.Add(card.Ring);
            card.Face = new Border
            {
                Child = grid, ClipToBounds = true, Background = new SolidColorBrush(KTheme.Graphite),
                BorderBrush = KTheme.Vertical((Colors.White.Opacity(0.38), 0), (Colors.White.Opacity(0.06), 1)),
                BorderThickness = new Thickness(1),
            };
            card.Host = new Border
            {
                Child = card.Face,
                BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 10, Blur = 28, Color = Colors.Black.Opacity(0.5) }),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            card.Host.Tapped += (_, e) => { if (!e.Handled) Clicked(index); };
            _cards.Add(card);
            Children.Add(card.Host);
        }
        if (_style is DeckStyle.stacks or DeckStyle.cinema)
        {
            Children.Add(_info);
            if (_style == DeckStyle.stacks) Children.Add(_upNext);
        }
        LayoutCards();
    }

    /// The console, title and facts, and (for the layouts that show them beside the art) Play, info and favourite.
    private Control Details(Game game, double titleSize, bool buttons = true)
    {
        var console = KTheme.Body(game.System.Name().ToUpperInvariant(), 11.5, FontWeight.Heavy);
        console.Foreground = new SolidColorBrush(KTheme.V);
        var title = KTheme.Display(game.DisplayTitle, titleSize);
        title.MaxLines = 2;
        title.TextWrapping = TextWrapping.Wrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var facts = KTheme.Body(Facts(game), 12.5, FontWeight.SemiBold, 0.66);
        facts.TextTrimming = TextTrimming.CharacterEllipsis;
        var stack = UI.VStack(5, console, title, facts);
        if (buttons) stack.Children.Add(Buttons(game).With(b => b.Margin = new Thickness(0, 10, 0, 0)));
        return stack;
    }

    /// One quiet line: when it was last played, then year, genre and play time where known.
    private static string Facts(Game game)
    {
        var parts = new List<string> { game.LastPlayedAt is DateTime played ? Ago(played) : "Not played yet" };
        if (game.FactsText is string facts) parts.Add(facts);
        if (game.TotalPlaySeconds >= 3600) parts.Add($"{game.TotalPlaySeconds / 3600:0} h");
        return string.Join("  ·  ", parts);
    }

    private static string Ago(DateTime when)
    {
        var span = DateTime.UtcNow - when.ToUniversalTime();
        if (span.TotalMinutes < 1) return "Just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} hr ago";
        if (span.TotalDays < 2) return "Yesterday";
        return $"{(int)span.TotalDays} days ago";
    }

    /// Play starts the game straight away (its page opens only when something must be explained first); info opens
    /// the page; the star favourites it.
    private Control Buttons(Game game)
    {
        var play = KTheme.Capsule(UI.HStack(7, KTheme.Icon(Icons.Play, 13), KTheme.Display("Play", 16).With(t => t.VerticalAlignment = VerticalAlignment.Center)),
            KTheme.Brand, 44, 18).Glowing();
        play.Cursor = new Cursor(StandardCursorType.Hand);
        play.Tapped += (_, e) => { e.Handled = true; _ = _app.PlayAsync(game); };
        var info = UI.GlassIconButton(Icons.Info, () => { }, 42, 15);
        info.Tapped += (_, e) => { e.Handled = true; _app.OpenGame(game); };
        ToolTip.SetTip(info, "Game page");
        var star = UI.GlassIconButton(game.IsFavorite ? Icons.StarFill : Icons.Star, () => { }, 42, 15);
        star.Tapped += (_, e) =>
        {
            e.Handled = true;
            _app.Library.ToggleFavorite(game);
            star.Child = KTheme.Icon(game.IsFavorite ? Icons.StarFill : Icons.Star, 15);
        };
        ToolTip.SetTip(star, "Favorite");
        return UI.HStack(10, play, info, star);
    }

    // MARK: Layout, every frame

    private static double SpotWidth(double width) => Math.Clamp(width * 0.5, 340, 620);

    private void Place(Control c, double x, double y, double w, double h)
    {
        SetLeft(c, x);
        SetTop(c, y);
        c.Width = Math.Max(1, w);
        c.Height = Math.Max(1, h);
    }

    private static ITransform Turn(double scale, double angle, double depth = 900) =>
        new TransformGroup { Children = { new ScaleTransform(scale, scale), new Rotate3DTransform(0, angle, 0, 0, 0, 0, depth) } };

    private void LayoutCards()
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0 || _cards.Count == 0) { Moved?.Invoke(_position); return; }
        _k = Math.Clamp(w / 1000, 1.0, 1.5);
        switch (_style)
        {
            case DeckStyle.stacks: LayoutStacks(w, h); break;
            case DeckStyle.cinema: LayoutCinema(w, h); break;
            case DeckStyle.spines: LayoutSpines(w, h); break;
            default: LayoutSpotlight(w, h); break;
        }
        Moved?.Invoke(_position);
    }

    /// The front card centred; its neighbours either side turned away in depth, smaller and dimmed, tucked partly
    /// behind it so the front game is always seen whole and on top.
    private void LayoutSpotlight(double width, double height)
    {
        // As tall as wide art half the row across, but narrower, so a cover fills more of the card.
        var full = SpotWidth(width);
        var ch = full / ArtKind.wide.AspectRatio();
        var cw = Math.Max(ch * 1.88, Math.Min(full, 380));
        const double gap = 26;
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            var d = i - _position;
            var v = Math.Clamp(d, -1, 1);
            var a = Math.Abs(v);
            var x = (width - cw) / 2 + d * (cw + gap) - v * (gap + cw * 0.3);
            Place(card.Host, x, (height - ch) / 2, cw, ch);
            card.Host.RenderTransformOrigin = RelativePoint.Center;
            card.Host.RenderTransform = Turn(1 - a * 0.2, -v * 36);
            card.Host.ZIndex = 100 - (int)Math.Round(Math.Abs(d) * 10);
            card.Host.IsVisible = Math.Abs(d) < 3.2;
            card.Face.CornerRadius = card.Host.CornerRadius = new CornerRadius(22);
            card.Dim.Opacity = a * 0.35;
            if (card.Buttons != null)
            {
                var front = Math.Max(0, 1 - Math.Abs(d) * 3);
                card.Overlay!.Opacity = front;
                card.Buttons.IsHitTestVisible = front > 0.9;
            }
        }
    }

    private readonly record struct Spot(double X, double Y, double Scale, double Angle, double Dim, double Opacity, int Z);

    /// The front game heads a stack on the left, earlier games' edges showing up and to the left behind it; its
    /// details sit in the open space beside it. The games to come lean away in an "Up next" stack on the right, and the
    /// nearest comes across onto the front of the left stack as the deck moves on.
    private void LayoutStacks(double width, double height)
    {
        var k = _k;
        var cw = Math.Min(width * 0.34, 330 * k);
        var ch = cw * 9 / 16;
        double x0 = 20 + 3 * 14 * k, y0 = 44 * k, small = 0.58;
        var rx = width - cw * small - 3 * 22 * k - 28;
        var infoX = x0 + cw + 26;
        Spot Left(double s) => new(x0 - s * 14 * k, y0 - s * 10 * k, 1 - s * 0.03, 0, Math.Min(s, 4) * 0.13, s <= 3 ? 1 : Math.Max(0, 4 - s), (int)(100 - s * 10));
        Spot Right(double j) => new(rx + j * 22 * k, y0 + 22 * k - j * 12 * k, small * (1 - j * 0.05), -28, 0.05 + Math.Min(j, 4) * 0.15,
            j <= 3 ? 1 : Math.Max(0, 4 - j), (int)(50 - j * 10));
        double Lerp(double a, double b, double t) => a + (b - a) * t;
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            var d = i - _position;
            Spot t;
            if (d <= 0) t = Left(-d);
            else if (d >= 1) t = Right(d - 1);
            else
            {
                // On its way onto the front of the left stack: above everything while it travels.
                Spot a = Left(0), b = Right(0);
                t = new(Lerp(a.X, b.X, d), Lerp(a.Y, b.Y, d), Lerp(a.Scale, b.Scale, d), b.Angle * d, b.Dim * d, 1, 110);
            }
            Place(card.Host, t.X, t.Y, cw, ch);
            card.Host.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
            card.Host.RenderTransform = Turn(t.Scale, t.Angle, 700);
            card.Host.ZIndex = t.Z;
            card.Host.Opacity = t.Opacity;
            card.Host.IsVisible = t.Opacity > 0.01;
            card.Face.CornerRadius = card.Host.CornerRadius = new CornerRadius(16);
            card.Dim.Opacity = t.Dim;
        }
        // The words are gone before the crossing card reaches them, and under it (110) if they aren't.
        ShowInfo(26 * Math.Min(k, 1.2), Math.Max(180, rx - infoX - 18), infoX, y0 + 8, Resting(5), 105);
        _upNext.IsVisible = Current < _games.Count - 1;
        SetLeft(_upNext, rx + 4);
        // Clear of the leaning card above it, whose near edge hangs lower than its far one.
        SetTop(_upNext, Math.Min(y0 + ch * small + 54 * k, height - 16));
        _upNext.Opacity = Resting(5);
        _upNext.ZIndex = 40;
    }

    /// The game's art fills the stage, fading into the page at its left and bottom, its details over it on the left;
    /// the others run along a filmstrip on the right, the chosen one ringed and a little larger.
    private void LayoutCinema(double width, double height)
    {
        var k = _k;
        // The art is the home's backdrop (SpotlightBackdrop.Cinema); here only the words and the filmstrip.
        double tw = Math.Clamp(width * 0.13, 160, 300), th = tw * 9 / 16, gap = 14; // the chosen tile is 4% larger than the rest
        var stripX = width * 0.5;
        var stripY = height - th - 18;
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            var d = i - _position;
            var near = Math.Max(0, 1 - Math.Abs(d));
            // The chosen tile grows to the right, so the ones after it move over by as much and keep their gap.
            var x = stripX + d * (tw + gap) + Math.Clamp(d, 0, 1) * 0.04 * tw;
            Place(card.Host, x, stripY, tw, th);
            card.Host.RenderTransformOrigin = new RelativePoint(0, 1, RelativeUnit.Relative);
            card.Host.RenderTransform = new ScaleTransform(1 + 0.04 * near, 1 + 0.04 * near);
            card.Host.ZIndex = 10 + (int)(near * 10);
            // Games already passed are gone before the next game's details are back.
            card.Host.Opacity = d < -0.3 ? Math.Max(0, 1 + (d + 0.3) * 3.3) : 1;
            card.Host.IsVisible = card.Host.Opacity > 0.01 && x < width + 20;
            card.Face.CornerRadius = card.Host.CornerRadius = new CornerRadius(12);
            card.Ring.Opacity = near;
            card.Ring.CornerRadius = new CornerRadius(12);
            card.Dim.Opacity = (1 - near) * 0.12;
        }
        ShowInfo(28 * Math.Min(k, 1.2), width * 0.44, 20, height * 0.2, Resting(2.4), 200);
    }

    private readonly Dictionary<Guid, Bitmap?> _heroes = new();

    private Bitmap? Hero(Game game)
    {
        if (!_heroes.TryGetValue(game.Id, out var picture)) _heroes[game.Id] = picture = CoverArt.LoadWide(game, 1280) ?? CoverArt.Load(game, 960);
        return picture;
    }

    /// The others stand as slim spines with their titles up them; the chosen one opens out wide, its cover
    /// whole at the left and its details beside it. Moving on closes it back to a spine as the next one opens; the others
    /// stand still, but for the shelf's own slow slide when it is longer than the window.
    private void LayoutSpines(double width, double height)
    {
        var k = _k;
        double spine = 44 * k, gap = 8;
        var open = Math.Min(width * 0.54, 470 * k);
        var h = height - 10;
        double last = _cards.Count - 1, at = Math.Clamp(_position, 0, last);
        // One book's worth of opening is shared by two neighbours, so the widths always add up to the same.
        var widths = Enumerable.Range(0, _cards.Count).Select(i => spine + (open - spine) * Math.Max(0, 1 - Math.Abs(i - at))).ToArray();
        var xs = new double[widths.Length];
        double x = 0;
        for (var i = 0; i < widths.Length; i++) { xs[i] = x; x += widths[i] + gap; }
        var beyond = Math.Max(0, x - gap - (width - 40));
        // Pulled past either end, the whole shelf gives a little.
        var shift = 20 - beyond * (at / Math.Max(last, 1)) - (_position - at) * 60;
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            var e = (widths[i] - spine) / (open - spine);
            Place(card.Host, xs[i] + shift, 4, widths[i], h);
            card.Host.RenderTransform = null;
            card.Host.ZIndex = (int)(e * 100);
            card.Face.CornerRadius = card.Host.CornerRadius = new CornerRadius(16);
            card.Host.IsVisible = xs[i] + shift < width + 40 && xs[i] + shift + widths[i] > -40;
            card.Dim.Opacity = (1 - e) * 0.35;
            // The whole width for a game whose picture fills the book, or that has none.
            var ratio = card.Shape / (open / h);
            var cover = card.Shape <= 0 || ratio is > 0.85 and < 1.15 ? open : Math.Min(open, h * card.Shape);
            // Never too narrow for Play and the two buttons beside it.
            var words = Math.Min(Math.Max(open - cover - 28, Math.Min(220, open * 0.6)), open * 0.66);
            card.Art.Width = open;
            card.Art.Height = h;
            // A closed book shows the middle of its cover.
            SetLeft(card.Art, -Math.Min(Math.Max(cover / 2 - widths[i] / 2, 0), Math.Max(open - widths[i], 0)));
            if (card.SpineShade != null)
            {
                if (card.BookWidth != open)
                {
                    // Darker only under the words: the cover keeps its own colours.
                    card.BookWidth = open;
                    // Beside a whole cover the shade starts at its edge; over a picture that fills the book it comes in softly.
                    var soft = cover < open ? 18 : 130;
                    var from = Math.Max(0, Math.Min(cover, open - words - 14 - soft));
                    card.SpineShade.Background = KTheme.Linear(new RelativePoint(0, 0.5, RelativeUnit.Relative), new RelativePoint(1, 0.5, RelativeUnit.Relative),
                        (Colors.Transparent, from / open), (Colors.Black.Opacity(0.55), Math.Min(1, (from + soft) / open)));
                }
                card.SpineShade.Width = open;
                card.SpineShade.Height = h;
                SetLeft(card.SpineShade, widths[i] - open);
                card.SpineShade.Opacity = e;
            }
            if (card.SpineTitle != null) card.SpineTitle.Opacity = Math.Max(0, 1 - e * 2.5);
            if (e > 0.6 && Math.Abs(_target - _position) <= 1.5)
            {
                card.SpineInfo.Content ??= Details(card.Game, 21 * Math.Min(k, 1.2));
                card.SpineInfo.Width = words;
                card.SpineInfo.Opacity = Math.Pow((e - 0.6) / 0.4, 2);
                card.SpineInfo.IsVisible = true;
            }
            else card.SpineInfo.IsVisible = false;
        }
    }

    /// The shared details (stacks and cinema): rebuilt when the deck rests on another game, faded while it moves.
    private void ShowInfo(double titleSize, double width, double x, double y, double opacity, int z)
    {
        _info.Opacity = opacity;
        _info.IsHitTestVisible = opacity > 0.5;
        var current = Current;
        if (current != _infoFor && (opacity > 0 || _infoFor < 0))
        {
            _infoFor = current;
            _info.Content = Details(_games[current], titleSize);
        }
        _info.Width = width;
        SetLeft(_info, x);
        SetTop(_info, y);
        _info.ZIndex = z;
    }
}
