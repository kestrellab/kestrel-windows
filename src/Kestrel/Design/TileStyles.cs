using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Kestrel.Models;

namespace Kestrel.Design;

/// How the home grid's game tiles stand off the background (Settings › Display › Tile style), as on the iPhone.
public enum TileStyle { plain, card, glow, gameCase, shelf }

public static class TileStyles
{
    public static TileStyle Parse(string? value) => Enum.TryParse<TileStyle>(value, out var style) ? style : TileStyle.plain;

    public static string Title(this TileStyle style) => style switch
    {
        TileStyle.card => "Card stock",
        TileStyle.glow => "Own glow",
        TileStyle.gameCase => "Game case",
        TileStyle.shelf => "Dark shelf",
        _ => "Plain",
    };

    public static string Detail(this TileStyle style) => style switch
    {
        TileStyle.card => "Each game on a solid card with its name.",
        TileStyle.glow => "Each tile glows in its own game's colours.",
        TileStyle.gameCase => "A bevelled frame, like a case on a shelf.",
        TileStyle.shelf => "The grid sits on a darker panel.",
        _ => "The art on its own.",
    };

    /// Names sit under the tile in every style but Plain.
    public static bool NamesBelow(this TileStyle style) => style != TileStyle.plain;

    /// A tile (the art, already sized: a focus ring or a clipped border) dressed in a style, with the game's name and
    /// console under it where the style has them, unless the player hides names. `accent` colours the console line on cards.
    public static Control Dress(TileStyle style, Control tile, Game? game, Color accent, double radius = 12, bool hideNames = false)
    {
        if (style == TileStyle.plain) return tile;
        var names = game != null && !hideNames ? Names(game, style, accent) : null;
        switch (style)
        {
            case TileStyle.card:
                if (names != null) names.Margin = new Thickness(3, 0);
                return new Border
                {
                    Child = UI.VStack(6, tile, names),
                    Padding = new Thickness(6, 6, 6, 9),
                    CornerRadius = new CornerRadius(radius + 3),
                    Background = KTheme.Vertical((Color.FromRgb(0x29, 0x29, 0x29), 0), (Color.FromRgb(0x12, 0x12, 0x12), 1)),
                    BorderBrush = KTheme.Vertical((Colors.White.Opacity(0.18), 0), (Colors.Transparent, 0.5)),
                    BorderThickness = new Thickness(1),
                    BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 9, Blur = 22, Color = Colors.Black.Opacity(0.55) }),
                };
            case TileStyle.glow:
            {
                // The tile's own colours spread beneath it: the left and right halves of its art, averaged once.
                var (left, right) = game != null ? ArtColors(game) : (KTheme.U, KTheme.V);
                var lit = new Border
                {
                    Child = new Grid { Children = { tile, Rim(radius, Colors.White.Opacity(0.35)) } },
                    CornerRadius = new CornerRadius(radius),
                    BoxShadow = new BoxShadows(new BoxShadow { OffsetX = -10, OffsetY = 12, Blur = 30, Spread = -2, Color = left.Opacity(0.85) },
                        new[]
                        {
                            new BoxShadow { OffsetX = 10, OffsetY = 12, Blur = 30, Spread = -2, Color = right.Opacity(0.85) },
                            new BoxShadow { OffsetY = 3, Blur = 10, Color = Colors.Black.Opacity(0.5) },
                        }),
                };
                return UI.VStack(7, lit, names);
            }
            case TileStyle.gameCase:
            {
                var shine = new Border
                {
                    CornerRadius = new CornerRadius(radius - 3), IsHitTestVisible = false,
                    Background = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative),
                        (Colors.White.Opacity(0.22), 0), (Colors.Transparent, 0.35)),
                    BorderBrush = new SolidColorBrush(Colors.Black.Opacity(0.5)), BorderThickness = new Thickness(1),
                };
                var frame = new Border
                {
                    Child = new Grid { Children = { tile, shine } },
                    Padding = new Thickness(5),
                    CornerRadius = new CornerRadius(radius + 2),
                    Background = KTheme.Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative),
                        (Colors.White.Opacity(0.32), 0), (Colors.White.Opacity(0.04), 0.45), (Colors.Black.Opacity(0.55), 1)),
                    BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 10, Blur = 22, Color = Colors.Black.Opacity(0.65) }),
                };
                if (names != null) names.Margin = new Thickness(2, 0);
                return UI.VStack(6, frame, names);
            }
            default: // shelf: each tile deep-shadowed on the dark panel (Shelf), its name under it
            {
                var deep = new Border
                {
                    Child = new Grid { Children = { tile, Rim(radius, Colors.White.Opacity(0.16)) } },
                    CornerRadius = new CornerRadius(radius),
                    BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 16, Color = Colors.Black.Opacity(0.8) }),
                };
                return UI.VStack(7, deep, names);
            }
        }
    }

    /// The dark raised panel the whole grid sits on in the Dark shelf style; other styles return the grid as it is.
    public static Control Shelf(TileStyle style, Control grid)
    {
        if (style != TileStyle.shelf) return grid;
        var margin = grid.Margin;
        // A grid that runs past its right margin (its tiles' last gap) does so inside the panel too.
        grid.Margin = new Thickness(0, 0, margin.Right < margin.Left ? margin.Right - margin.Left - 2 : 0, 0);
        return new Border
        {
            Child = grid,
            Margin = new Thickness(Math.Max(0, margin.Left - 10), margin.Top, Math.Max(0, Math.Max(margin.Left, margin.Right) - 10), margin.Bottom),
            Padding = new Thickness(10, 14),
            CornerRadius = new CornerRadius(24),
            Background = KTheme.Vertical((Colors.Black.Opacity(0.62), 0), (Colors.Black.Opacity(0.8), 1)),
            BorderBrush = KTheme.Vertical((Colors.White.Opacity(0.14), 0), (Colors.Transparent, 0.5)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = grid.VerticalAlignment,
        };
    }

    private static Border Rim(double radius, Color color) => new()
    {
        CornerRadius = new CornerRadius(radius), BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(1),
        IsHitTestVisible = false,
    };

    private static StackPanel Names(Game game, TileStyle style, Color accent)
    {
        var title = KTheme.Body(game.DisplayTitle, 12, FontWeight.Bold);
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var tag = KTheme.Body(game.System.Tag(), 9.5, FontWeight.Heavy, style == TileStyle.card ? 1 : 0.5);
        if (style == TileStyle.card) tag.Foreground = new SolidColorBrush(accent);
        return UI.VStack(1, title, tag);
    }

    private static readonly Dictionary<Guid, (Color, Color)> Colours = new();

    /// The average colour of the left and right halves of a game's art (its cover scaled to two pixels), kept per game.
    public static (Color left, Color right) ArtColors(Game game)
    {
        if (Colours.TryGetValue(game.Id, out var known)) return known;
        var found = (KTheme.U, KTheme.V);
        try
        {
            if (CoverArt.Load(game) is Bitmap picture)
            {
                using var small = picture.CreateScaledBitmap(new PixelSize(2, 1), BitmapInterpolationMode.MediumQuality);
                var buffer = Marshal.AllocHGlobal(8);
                try
                {
                    small.CopyPixels(new PixelRect(0, 0, 2, 1), buffer, 8, 8);
                    var bytes = new byte[8];
                    Marshal.Copy(buffer, bytes, 0, 8);
                    // Bgra, premultiplied (opaque covers, so as it is); brightened a little so a dark cover still glows.
                    Color Pixel(int at) => Lift(Color.FromRgb(bytes[at + 2], bytes[at + 1], bytes[at]));
                    found = (Pixel(0), Pixel(4));
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        catch (Exception) { }
        Colours[game.Id] = found;
        return found;
    }

    private static Color Lift(Color color)
    {
        var top = Math.Max(color.R, Math.Max(color.G, color.B));
        if (top >= 150 || top == 0) return color;
        var scale = 150.0 / top;
        return Color.FromRgb((byte)Math.Min(255, color.R * scale), (byte)Math.Min(255, color.G * scale), (byte)Math.Min(255, color.B * scale));
    }
}
