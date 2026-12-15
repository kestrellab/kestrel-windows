using Avalonia.Media.Imaging;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// Behind the home: the Jump back in game's own artwork as a soft wash of its colours, tinted toward the theme, blending
/// into the next game's as the deck moves (the iPhone's SpotlightBackdrop). Each game's art is shrunk once to a few
/// pixels and stretched smoothly, so following the deck costs two small pictures' opacity, nothing more.
public sealed class SpotlightBackdrop : Grid
{
    private readonly Image _a = Layer(), _b = Layer();
    private readonly Border _tint = new() { IsHitTestVisible = false };
    private readonly Dictionary<Guid, Bitmap?> _washes = new();
    // Cinema: the game's own wide art, sharp, across the top 85% of the home, fading into the page (the iPhone's and
    // Android's fix: no picture in a box, no cover over it).
    private readonly Image _ha = Layer(), _hb = Layer();
    private readonly Grid _cinema;
    private readonly Grid _wash;
    private readonly Border _cinemaLeft = new() { IsHitTestVisible = false }, _cinemaTop = new() { IsHitTestVisible = false };
    private readonly Dictionary<Guid, IImage?> _heroes = new();
    private bool _isCinema;
    private IReadOnlyList<Game> _games = Array.Empty<Game>();
    private int _lower = -1;

    public SpotlightBackdrop()
    {
        IsHitTestVisible = false;
        _wash = new Grid { Children = { new Grid { Children = { _a, _b }, Opacity = 0.6 }, _tint } };
        Children.Add(_wash);
        // Opaque down to half its height, clear by 82%.
        var stage = new Grid
        {
            Children = { _ha, _hb }, IsHitTestVisible = false, ClipToBounds = true,
            OpacityMask = KTheme.Vertical((Colors.Black, 0), (Colors.Black, 0.5), (Colors.Transparent, 0.82)),
        };
        _cinema = new Grid { Children = { stage, _cinemaLeft, _cinemaTop }, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false };
        Children.Add(_cinema);
        SizeChanged += (_, e) => _cinema.Height = Math.Max(1, e.NewSize.Height * 0.85);
        Retint();
    }

    private static Image Layer()
    {
        var image = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        return image;
    }

    /// The theme's tint over the wash (after a colour theme change too).
    public void Retint()
    {
        Tint();
        // Darker on the left under the words, and a faint tint of the theme from the top.
        _cinemaLeft.Background = KTheme.Linear(new RelativePoint(0, 0.5, RelativeUnit.Relative), new RelativePoint(1, 0.5, RelativeUnit.Relative),
            (KTheme.Graphite.Opacity(0.85), 0), (KTheme.Graphite.Opacity(0.35), 0.38), (KTheme.Graphite.Opacity(0), 0.6));
        _cinemaLeft.OpacityMask = KTheme.Vertical((Colors.Black, 0), (Colors.Black, 0.5), (Colors.Transparent, 0.82));
        _cinemaTop.Background = KTheme.Vertical((KTheme.Violet.Opacity(0.18), 0), (KTheme.Violet.Opacity(0), 0.5));
    }

    /// Cinema shows the game's art itself; the other layouts a soft wash of its colours.
    public bool Cinema
    {
        get => _isCinema;
        set
        {
            if (_isCinema == value) return;
            _isCinema = value;
            _cinema.IsVisible = value;
            _wash.IsVisible = !value;
            _lower = -1;
            if (!value) _ha.Source = _hb.Source = null;
        }
    }

    private void Tint() => _tint.Background = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(0.5, 1, RelativeUnit.Relative),
        (KTheme.Violet.Opacity(0.42), 0), (KTheme.U.Opacity(0.2), 0.3), (KTheme.Graphite.Opacity(0.82), 0.75), (KTheme.Graphite.Opacity(0.94), 1));

    public void SetGames(IReadOnlyList<Game> games)
    {
        _games = games;
        _lower = -1;
        // Looked for again: its cover may have been found since.
        foreach (var id in _washes.Where(w => w.Value == null).Select(w => w.Key).ToList()) _washes.Remove(id);
        foreach (var id in _heroes.Where(w => w.Value == null).Select(w => w.Key).ToList()) _heroes.Remove(id);
    }

    /// The deck's position, in games: the game below it shows, the next fading in over it.
    public void Follow(double position)
    {
        if (_games.Count == 0) { _a.Source = _b.Source = null; _ha.Source = _hb.Source = null; return; }
        var lower = Math.Clamp((int)Math.Floor(position), 0, _games.Count - 1);
        if (lower != _lower)
        {
            _lower = lower;
            if (_isCinema)
            {
                _ha.Source = Hero(_games[lower]);
                _hb.Source = lower + 1 < _games.Count ? Hero(_games[lower + 1]) : null;
            }
            else
            {
                _a.Source = Wash(_games[lower]);
                _b.Source = lower + 1 < _games.Count ? Wash(_games[lower + 1]) : null;
            }
        }
        var blend = Math.Clamp(position - lower, 0, 1);
        _b.Opacity = blend;
        // A next game without a picture covers nothing, so the one in front fades out itself rather than vanishing.
        _a.Opacity = lower + 1 < _games.Count && _b.Source == null ? 1 - blend : 1;
        _hb.Opacity = blend;
        _ha.Opacity = lower + 1 < _games.Count && _hb.Source == null ? 1 - blend : 1;
    }

    /// The game's wide art; without it, its cover cropped to a wide band from 28% of the way down what's left over
    /// (below the logo, as on Android).
    private IImage? Hero(Game game)
    {
        if (_heroes.TryGetValue(game.Id, out var hero)) return hero;
        try
        {
            if (CoverArt.LoadWide(game, 1920) is Bitmap wide) hero = wide;
            // No wide art: its banner (a panoramic background) before a cropped cover.
            else if (CoverArt.LoadBanner(game, 1920) is Bitmap banner) hero = banner;
            else if (CoverArt.Load(game, 1280) is Bitmap cover)
            {
                var size = cover.PixelSize;
                var band = (int)Math.Round(size.Width * 9 / 16.0);
                hero = band < size.Height
                    ? new CroppedBitmap(cover, new PixelRect(0, (int)Math.Round((size.Height - band) * 0.28), size.Width, band))
                    : cover;
            }
        }
        catch (Exception) { hero = null; }
        _heroes[game.Id] = hero;
        return hero;
    }

    private Bitmap? Wash(Game game)
    {
        if (_washes.TryGetValue(game.Id, out var wash)) return wash;
        try
        {
            var art = CoverArt.LoadWide(game) ?? CoverArt.Load(game);
            wash = art?.CreateScaledBitmap(new PixelSize(12, 7), BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception) { wash = null; }
        _washes[game.Id] = wash;
        return wash;
    }
}
