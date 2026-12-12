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
    private IReadOnlyList<Game> _games = Array.Empty<Game>();
    private int _lower = -1;

    public SpotlightBackdrop()
    {
        IsHitTestVisible = false;
        var art = new Grid { Children = { _a, _b }, Opacity = 0.6 };
        Children.Add(art);
        Children.Add(_tint);
        Retint();
    }

    private static Image Layer()
    {
        var image = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        return image;
    }

    /// The theme's tint over the wash (after a colour theme change too).
    public void Retint() => _tint.Background = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(0.5, 1, RelativeUnit.Relative),
        (KTheme.Violet.Opacity(0.42), 0), (KTheme.U.Opacity(0.2), 0.3), (KTheme.Graphite.Opacity(0.82), 0.75), (KTheme.Graphite.Opacity(0.94), 1));

    public void SetGames(IReadOnlyList<Game> games)
    {
        _games = games;
        _lower = -1;
        // Looked for again: its cover may have been found since.
        foreach (var id in _washes.Where(w => w.Value == null).Select(w => w.Key).ToList()) _washes.Remove(id);
    }

    /// The deck's position, in games: the game below it shows, the next fading in over it.
    public void Follow(double position)
    {
        if (_games.Count == 0) { _a.Source = _b.Source = null; return; }
        var lower = Math.Clamp((int)Math.Floor(position), 0, _games.Count - 1);
        if (lower != _lower)
        {
            _lower = lower;
            _a.Source = Wash(_games[lower]);
            _b.Source = lower + 1 < _games.Count ? Wash(_games[lower + 1]) : null;
        }
        var blend = Math.Clamp(position - lower, 0, 1);
        _b.Opacity = blend;
        // A next game without a picture covers nothing, so the one in front fades out itself rather than vanishing.
        _a.Opacity = lower + 1 < _games.Count && _b.Source == null ? 1 - blend : 1;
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
