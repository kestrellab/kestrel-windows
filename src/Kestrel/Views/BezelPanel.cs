using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Kestrel.Models;
using SkiaSharp;

namespace Kestrel.Views;

/// Bezel artwork around the game picture: a PNG with a see-through window where the screen goes (the usual 16:9 bezel
/// packs). The picture is fitted into that window and the artwork drawn over its edges. The player's own files, in the
/// data folder's Bezels folder: one named after the game (its title or file name) wins over one named after the console
/// ("Super NES.png" or "snes.png"). Without one the picture fills the window as before.
public sealed class BezelPanel : Panel
{
    private readonly Control _content;
    private readonly Image _art = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private Size _artSize;
    private Rect _hole; // in the artwork's pixels

    public BezelPanel(Control content)
    {
        _content = content;
        Children.Add(content);
        Children.Add(_art);
        _art.IsVisible = false;
    }

    public static string Folder => Path.Combine(AppPaths.Root, "Bezels");

    /// The bezel for this game, if the player has one: the file and the see-through window found in it.
    public bool Load(Game game)
    {
        try
        {
            if (Find(game) is not { } path) return false;
            using var decoded = SKBitmap.Decode(path);
            if (decoded == null) { Log.Write($"bezel: {Path.GetFileName(path)} isn't a picture"); return false; }
            if (FindHole(decoded) is not { } hole)
            {
                Log.Write($"bezel: {Path.GetFileName(path)} has no see-through window in the middle; not shown");
                return false;
            }
            _art.Source = new Bitmap(path);
            _artSize = new Size(decoded.Width, decoded.Height);
            _hole = hole;
            _art.IsVisible = true;
            Log.Write($"bezel: {Path.GetFileName(path)} ({decoded.Width}x{decoded.Height}, screen {hole.Width}x{hole.Height} at {hole.X},{hole.Y})");
            InvalidateArrange();
            return true;
        }
        catch (Exception error)
        {
            Log.Write("bezel: " + error.Message);
            return false;
        }
    }

    private static string? Find(Game game)
    {
        if (!Directory.Exists(Folder)) return null;
        var names = new[]
        {
            Clean(game.DisplayTitle), Clean(game.Title), Clean(Path.GetFileNameWithoutExtension(game.Path)),
            Clean(game.System.Name()), game.System.ToString(),
        };
        foreach (var name in names.Where(n => n.Length > 0).Distinct())
        {
            var path = Path.Combine(Folder, name + ".png");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static string Clean(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

    /// The see-through rectangle around the middle of the artwork: walked out from the centre along the middle row and
    /// column until the artwork turns solid. It must take at least a fifth of each side.
    private static Rect? FindHole(SKBitmap art)
    {
        int width = art.Width, height = art.Height, cx = width / 2, cy = height / 2;
        bool Clear(int x, int y) => art.GetPixel(x, y).Alpha < 40;
        if (!Clear(cx, cy)) return null;
        int left = cx, right = cx, top = cy, bottom = cy;
        while (left > 0 && Clear(left - 1, cy)) left--;
        while (right < width - 1 && Clear(right + 1, cy)) right++;
        while (top > 0 && Clear(cx, top - 1)) top--;
        while (bottom < height - 1 && Clear(cx, bottom + 1)) bottom++;
        var hole = new Rect(left, top, right - left + 1, bottom - top + 1);
        return hole.Width >= width / 5.0 && hole.Height >= height / 5.0 ? hole : null;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (!_art.IsVisible || _artSize.Width <= 0)
        {
            _content.Arrange(new Rect(finalSize));
            _art.Arrange(new Rect(finalSize));
            return finalSize;
        }
        // The artwork fitted to the window (letterboxed), and the picture into its window.
        var scale = Math.Min(finalSize.Width / _artSize.Width, finalSize.Height / _artSize.Height);
        var art = new Rect((finalSize.Width - _artSize.Width * scale) / 2, (finalSize.Height - _artSize.Height * scale) / 2,
            _artSize.Width * scale, _artSize.Height * scale);
        _art.Arrange(art);
        _content.Arrange(new Rect(art.X + _hole.X * scale, art.Y + _hole.Y * scale, _hole.Width * scale, _hole.Height * scale));
        return finalSize;
    }
}
