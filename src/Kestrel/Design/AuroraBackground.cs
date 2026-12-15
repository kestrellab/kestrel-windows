using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Kestrel.Design;

/// The app's ground: a slow-moving mesh of the brand colours that falls away into graphite (iOS AuroraBackground).
/// SwiftUI draws a 3x3 MeshGradient; here the same nine points and colours are interpolated into a small bitmap 20
/// times a second and stretched smoothly over the window, then the same scrim goes on top.
public sealed class AuroraBackground : Control
{
    private const int W = 64, H = 40;
    private readonly WriteableBitmap _bitmap = new(new PixelSize(W, H), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
    private readonly DispatcherTimer _timer;
    private readonly DateTime _reference = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public double Intensity { get; set; } = 1;

    // Each colour already over graphite, as the SwiftUI view's .background(Theme.graphite) composites it.
    // The active colour theme's mesh (its middle and bottom rows).
    private static Color[] Points
    {
        get
        {
            var c = KTheme.Palette.Colors();
            return new[]
            {
                Over(KTheme.Violet, 0.95), Over(KTheme.U, 0.95), Over(KTheme.V, 0.85),
                Over(KTheme.Hex(c.Middle.Item1), 1), Over(KTheme.Hex(c.Middle.Item2), 1), Over(KTheme.Hex(c.Middle.Item3), 1),
                // A PC window is far bigger than a phone, so the bottom row keeps some of the colour above it instead of
                // the lower half going almost black.
                Mix(KTheme.Hex(c.Bottom.Item1), KTheme.Hex(c.Middle.Item1), 0.32), Mix(KTheme.Hex(c.Bottom.Item2), KTheme.Hex(c.Middle.Item2), 0.32),
                Mix(KTheme.Hex(c.Bottom.Item3), KTheme.Hex(c.Middle.Item3), 0.32),
            };
        }
    }

    public AuroraBackground()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / 20), DispatcherPriority.Background, (_, _) => Tick());
        Paint();
    }

    /// Stops the animation while a game is on screen.
    public bool Animating
    {
        get => _timer.IsEnabled;
        set { if (value && !Access.ReduceMotion) _timer.Start(); else _timer.Stop(); }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Windows' Animation effects off: the aurora is painted once and stays.
        if (!Access.ReduceMotion) _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    private void Tick()
    {
        Paint();
        InvalidateVisual();
    }

    private static Color Over(Color color, double opacity)
    {
        var g = KTheme.Graphite;
        byte Mix(byte c, byte b) => (byte)Math.Round(c * opacity + b * (1 - opacity));
        return Color.FromRgb(Mix(color.R, g.R), Mix(color.G, g.G), Mix(color.B, g.B));
    }

    private static Color Mix(Color from, Color to, double amount)
    {
        byte M(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromRgb(M(from.R, to.R), M(from.G, to.G), M(from.B, to.B));
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);

    private unsafe void Paint()
    {
        var t = (DateTime.UtcNow - _reference).TotalSeconds;
        var points = Points;
        var a = Math.Sin(t * 0.21) * 0.08;
        var b = Math.Cos(t * 0.17) * 0.08;
        // The moving points of the SwiftUI mesh: the middle row's heights and the middle column's positions.
        double[] rowY = { 0.52 + b, 0.46 + a, 0.56 - a };
        double[] colX = { 0.5 + a, 0.5 - b, 0.5 + b };
        using var buffer = _bitmap.Lock();
        var row = (byte*)buffer.Address;
        for (var y = 0; y < H; y++, row += buffer.RowBytes)
        {
            var v = y / (double)(H - 1);
            var pixel = (uint*)row;
            for (var x = 0; x < W; x++)
            {
                var u = x / (double)(W - 1);
                // The middle column's x at this height, and the middle row's y at this x (piecewise linear).
                var midX = v < 0.42 ? Lerp(colX[0], colX[1], v / 0.42) : Lerp(colX[1], colX[2], (v - 0.42) / 0.58);
                var midY = u < midX ? Lerp(rowY[0], rowY[1], u / midX) : Lerp(rowY[1], rowY[2], (u - midX) / (1 - midX));
                int cx = u < midX ? 0 : 1, cy = v < midY ? 0 : 1;
                var fx = Smooth(cx == 0 ? u / midX : (u - midX) / (1 - midX));
                var fy = Smooth(cy == 0 ? v / midY : (v - midY) / (1 - midY));
                var c00 = points[cy * 3 + cx]; var c10 = points[cy * 3 + cx + 1];
                var c01 = points[(cy + 1) * 3 + cx]; var c11 = points[(cy + 1) * 3 + cx + 1];
                double Channel(byte p00, byte p10, byte p01, byte p11) =>
                    Lerp(Lerp(p00, p10, fx), Lerp(p01, p11, fx), fy);
                var r = Channel(c00.R, c10.R, c01.R, c11.R);
                var g = Channel(c00.G, c10.G, c01.G, c11.G);
                var bl = Channel(c00.B, c10.B, c01.B, c11.B);
                // The scrim: graphite at 0.26 at the top, 0.46 in the middle, 0.4 at the bottom (lighter than the iPhone's
                // 0.34/0.6/0.5, for the bigger screen).
                var scrim = v < 0.5 ? Lerp(0.26, 0.46, v / 0.5) : Lerp(0.46, 0.4, (v - 0.5) / 0.5);
                var gr = KTheme.Graphite;
                r = r * (1 - scrim) + gr.R * scrim;
                g = g * (1 - scrim) + gr.G * scrim;
                bl = bl * (1 - scrim) + gr.B * scrim;
                pixel[x] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)bl;
            }
        }
    }

    private static double Lerp(double from, double to, double t) => from + (to - from) * Math.Clamp(t, 0, 1);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(KTheme.Graphite), new Rect(Bounds.Size));
        context.DrawImage(_bitmap, new Rect(0, 0, W, H), new Rect(Bounds.Size));
    }
}
