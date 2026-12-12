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
/// second game to the third). Dragging, the mouse wheel or the arrow keys move it, and a spring settles it on a game;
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
    private readonly ContentControl _info = new();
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
        return (_style == DeckStyle.cinema ? 250 : 236) * k;
    }

    public void SetGames(IReadOnlyList<Game> games, int? select = null)
    {
        var same = games.Count == _games.Count && games.Select(g => g.Id).SequenceEqual(_games.Select(g => g.Id));
        _games = games;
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
        _spring.Start();
    }

    public void StepBy(int delta) => SettleTo((int)Math.Round(_target) + delta);

    // MARK: Motion

    private void Step()
    {
        // SwiftUI's spring(response: 0.5, dampingFraction: 0.84).
        const double omega = 2 * Math.PI / 0.5, damping = 0.84, dt = 0.015;
        var before = Current;
        _velocity += (-omega * omega * (_position - _target) - 2 * damping * omega * _velocity) * dt;
        _position += _velocity * dt;
        if (Math.Abs(_position - _target) < 0.001 && Math.Abs(_velocity) < 0.01)
        {
            _position = _target;
            _velocity = 0;
            _spring.Stop();
            Settled?.Invoke(Current);
        }
        LayoutCards();
        if (Current != before) Settled?.Invoke(Current);
    }

    private Point? _pressAt;
    private double _pressPosition;
    private bool _dragging;

    private double StepLength => (_style switch { DeckStyle.stacks => 190, DeckStyle.cinema => 150, DeckStyle.spines => 130, _ => 400 }) * _k;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressAt = e.GetPosition(this);
        _pressPosition = _position;
        _dragging = false;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressAt is not Point start || _games.Count < 2) return;
        var dx = e.GetPosition(this).X - start.X;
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
        if (!dragged) return;
        e.Pointer.Capture(null);
        e.Handled = true;
        SettleTo((int)Math.Round(_position));
    }

    /// A card was clicked: the front one opens its page, another comes to the front. Not at the end of a drag.
    private void Clicked(int index)
    {
        if (index == Current && Math.Abs(_position - index) < 0.05) _app.OpenGame(_games[index]);
        else SettleTo(index);
    }

    // MARK: Cards

    private sealed class Card
    {
        public Border Host = null!, Face = null!, Dim = null!, Ring = null!;
        public Control? Overlay, Buttons, SpineTitle, SpineShade;
        public ContentControl SpineInfo = null!;
        public Game Game = null!;
    }

    private void Rebuild()
    {
        Children.Clear();
        _cards.Clear();
        _infoFor = -1;
        if (_style == DeckStyle.cinema)
        {
            Children.Add(_hero);
            Children.Add(_heroShade);
        }
        for (var i = 0; i < _games.Count; i++)
        {
            var index = i;
            var game = _games[i];
            var card = new Card { Game = game };
            var grid = new Grid();
            grid.Children.Add(new GameArtwork(game, showsTitle: false, wide: true));
            card.Dim = new Border { Background = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
            if (_style == DeckStyle.spotlight)
            {
                // The console, title and facts over the card's lower edge; the buttons only on the front card.
                var shade = new Border
                {
                    IsHitTestVisible = false,
                    Background = KTheme.Vertical((Colors.Transparent, 0.25), (Colors.Black.Opacity(0.55), 0.6), (Colors.Black.Opacity(0.9), 1)),
                };
                grid.Children.Add(shade);
                var text = Details(game, 21, buttons: false);
                var buttons = Buttons(game);
                var row = new DockPanel { Margin = new Thickness(16), VerticalAlignment = VerticalAlignment.Bottom };
                DockPanel.SetDock(buttons, Dock.Right);
                buttons.VerticalAlignment = VerticalAlignment.Bottom;
                row.Children.Add(buttons);
                row.Children.Add(text);
                grid.Children.Add(row);
                card.Buttons = buttons;
            }
            if (_style == DeckStyle.spines)
            {
                card.SpineShade = new Border
                {
                    IsHitTestVisible = false,
                    Background = KTheme.Linear(new RelativePoint(0, 0.5, RelativeUnit.Relative), new RelativePoint(1, 0.5, RelativeUnit.Relative),
                        (Colors.Transparent, 0.3), (Colors.Black.Opacity(0.9), 0.62)),
                };
                grid.Children.Add(card.SpineShade);
                // The title up the spine, read bottom to top as on a book's spine.
                var title = KTheme.Display(game.DisplayTitle, 13);
                title.TextWrapping = TextWrapping.NoWrap;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                var holder = new LayoutTransformControl { Child = title, LayoutTransform = new RotateTransform(-90), IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 0, 14) };
                card.SpineTitle = holder;
                grid.Children.Add(holder);
                card.SpineInfo = new ContentControl { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
                grid.Children.Add(card.SpineInfo);
            }
            grid.Children.Add(card.Dim);
            card.Ring = new Border { BorderBrush = KTheme.Brand, BorderThickness = new Thickness(2.5), Opacity = 0, IsHitTestVisible = false };
            grid.Children.Add(card.Ring);
            card.Face = new Border
            {
                Child = grid, ClipToBounds = true,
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
            case DeckStyle.stacks: LayoutStacks(w); break;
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
        var cw = SpotWidth(width);
        var ch = cw / ArtKind.wide.AspectRatio();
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
                card.Buttons.Opacity = front;
                card.Buttons.IsHitTestVisible = front > 0.9;
            }
        }
    }

    private readonly record struct Spot(double X, double Y, double Scale, double Angle, double Dim, double Opacity, int Z);

    /// The front game heads a stack on the left, earlier games' edges showing up and to the left behind it; its
    /// details sit in the open space beside it. The games to come lean away in an "Up next" stack on the right, and the
    /// nearest comes across onto the front of the left stack as the deck moves on.
    private void LayoutStacks(double width)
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
        ShowInfo(26 * Math.Min(k, 1.2), Math.Max(180, rx - infoX - 18), infoX, y0 + 8);
        _upNext.IsVisible = Current < _games.Count - 1;
        SetLeft(_upNext, rx + 4);
        SetTop(_upNext, y0 + ch * small + 40 * k);
        _upNext.ZIndex = 200;
    }

    /// The game's art fills the stage, fading into the page at its left and bottom, its details over it on the left;
    /// the others run along a filmstrip on the right, the chosen one ringed and a little larger.
    private void LayoutCinema(double width, double height)
    {
        var k = _k;
        var lower = Math.Clamp((int)Math.Floor(_position), 0, _games.Count - 1);
        var blend = Math.Clamp(_position - lower, 0, 1);
        _heroA.Source = Hero(_games[lower]);
        _heroB.Source = lower + 1 < _games.Count ? Hero(_games[lower + 1]) : null;
        _heroB.Opacity = blend;
        Place(_hero, 0, 0, width, height);
        Place(_heroShade, 0, 0, width, height);
        _hero.ZIndex = 0;
        _heroShade.ZIndex = 1;
        double tw = 123 * k, th = 69 * k, gap = 12; // the iPhone's sizes: the chosen tile 4% larger than the rest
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
            card.Host.Opacity = d < -0.4 ? Math.Max(0, 1 + (d + 0.4) * 2.5) : 1;
            card.Host.IsVisible = card.Host.Opacity > 0.01 && x < width + 20;
            card.Face.CornerRadius = card.Host.CornerRadius = new CornerRadius(12);
            card.Ring.Opacity = near;
            card.Ring.CornerRadius = new CornerRadius(12);
            card.Dim.Opacity = (1 - near) * 0.2;
        }
        ShowInfo(28 * Math.Min(k, 1.2), width * 0.44, 20, height * 0.2);
    }

    private readonly Dictionary<Guid, Bitmap?> _heroes = new();

    private Bitmap? Hero(Game game)
    {
        if (!_heroes.TryGetValue(game.Id, out var picture)) _heroes[game.Id] = picture = CoverArt.LoadWide(game, 1280) ?? CoverArt.Load(game, 960);
        return picture;
    }

    /// The others stand as slim spines with their titles up them; the chosen one opens out wide, its details beside
    /// its art. Moving on closes it back to a spine as the next one opens.
    private void LayoutSpines(double width, double height)
    {
        var k = _k;
        double spine = 44 * k, gap = 8;
        var open = Math.Min(width * 0.56, 520 * k);
        var h = height - 10;
        var widths = Enumerable.Range(0, _cards.Count).Select(i => spine + (open - spine) * Math.Max(0, 1 - Math.Abs(i - _position))).ToArray();
        var xs = new double[widths.Length];
        double x = 0;
        for (var i = 0; i < widths.Length; i++) { xs[i] = x; x += widths[i] + gap; }
        var lower = Math.Clamp((int)Math.Floor(_position), 0, _cards.Count - 1);
        var frac = Math.Clamp(_position - lower, 0, 1);
        var anchor = 20 + 2 * (spine + gap);
        var shift = anchor - (xs[lower] + frac * (widths[lower] + gap));
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            var e = (widths[i] - spine) / (open - spine);
            Place(card.Host, xs[i] + shift, 4, widths[i], h);
            card.Host.RenderTransform = null;
            card.Host.ZIndex = (int)(e * 100);
            card.Face.CornerRadius = card.Host.CornerRadius = new CornerRadius(16);
            card.Host.IsVisible = xs[i] + shift < width + 40 && xs[i] + shift + widths[i] > -40;
            card.Dim.Opacity = (1 - e) * 0.3;
            if (card.SpineShade != null) card.SpineShade.Opacity = e;
            if (card.SpineTitle != null) card.SpineTitle.Opacity = Math.Max(0, 1 - e * 2.5);
            if (e > 0.4)
            {
                card.SpineInfo.Content ??= Details(card.Game, 21 * Math.Min(k, 1.2)).With(c => c.Width = open * 0.42);
                card.SpineInfo.Opacity = e * e;
                card.SpineInfo.IsVisible = true;
            }
            else card.SpineInfo.IsVisible = false;
        }
    }

    /// The shared details (stacks and cinema): rebuilt when the deck rests on another game, faded while it moves.
    private void ShowInfo(double titleSize, double width, double x, double y)
    {
        var current = Current;
        if (current != _infoFor)
        {
            _infoFor = current;
            _info.Content = Details(_games[current], titleSize);
        }
        _info.Width = width;
        SetLeft(_info, x);
        SetTop(_info, y);
        _info.ZIndex = 200;
        // 1 when the deck rests on a game, 0 halfway between two.
        _info.Opacity = Math.Max(0, 1 - Math.Abs(_position - Math.Round(_position)) * 2.4);
    }
}
