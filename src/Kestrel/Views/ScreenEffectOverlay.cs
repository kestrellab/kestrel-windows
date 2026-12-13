using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Kestrel.Models;

namespace Kestrel.Views;

/// A screen effect drawn over the game picture, lined up with the console's own pixels. The window's compositor draws
/// it and redraws only when the picture's size or the effect changes, so it costs the emulation nothing and works the
/// same over the software picture and the GPU one.
public sealed class ScreenEffectOverlay : Control
{
    private ScreenEffect _effect;
    private int _columns, _rows;
    private bool _dimMidtones;

    public ScreenEffectOverlay() => IsHitTestVisible = false;

    public ScreenEffect Effect
    {
        get => _effect;
        set { if (_effect == value) return; _effect = value; Drop(); }
    }

    /// The console picture's size in its own pixels. Pictures drawn above the console's resolution (an upscaled N64 or
    /// PlayStation) are counted down, so lines stay the size of the console's own lines.
    public void SetSource(int width, int height, GameSystem system)
    {
        while (height > 300 && width > 0) { height /= 2; width /= 2; }
        // Game Boy family: unlit screens, whose mid-tones the games were drawn darker for.
        var dim = system is GameSystem.gb or GameSystem.gbc or GameSystem.gba;
        if (width == _columns && height == _rows && dim == _dimMidtones) return;
        _columns = width;
        _rows = height;
        _dimMidtones = dim;
        Drop();
    }

    // The pattern, drawn once at the overlay's size in screen pixels and shown as one picture each frame.
    private RenderTargetBitmap? _cache;
    private Size _cacheSize;

    private void Drop()
    {
        _cache?.Dispose();
        _cache = null;
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && change.GetNewValue<Rect>().Size != _cacheSize) Drop();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Drop();
    }

    private static readonly IBrush Line = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));
    private static readonly IBrush Scan = new SolidColorBrush(Color.FromArgb(105, 0, 0, 0));
    private static readonly IBrush DeepScan = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0));
    private static readonly IBrush Grid = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
    private static readonly IBrush Green = new SolidColorBrush(Color.FromArgb(120, 0x5A, 0x8A, 0x10));
    private static readonly IBrush GreenGap = new SolidColorBrush(Color.FromArgb(150, 0x9B, 0xBC, 0x0F));
    private static readonly IBrush SoftGrid = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0));
    private static readonly IBrush Black = Brushes.Black;
    private static readonly IBrush[] Stripes =
    {
        new SolidColorBrush(Color.FromArgb(60, 0, 255, 255)), new SolidColorBrush(Color.FromArgb(60, 255, 0, 255)),
        new SolidColorBrush(Color.FromArgb(60, 255, 255, 0)),
    };
    private static readonly IBrush Edges = new RadialGradientBrush
    {
        GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.5), new GradientStop(Color.FromArgb(170, 0, 0, 0), 1.0) },
        RadiusX = new RelativeScalar(0.72, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.72, RelativeUnit.Relative),
    };
    private static readonly IBrush Midtone = new SolidColorBrush(Color.FromArgb(22, 30, 40, 20));
    private static readonly IBrush[] Mask =
    {
        new SolidColorBrush(Color.FromArgb(26, 0, 255, 255)), new SolidColorBrush(Color.FromArgb(26, 255, 0, 255)),
        new SolidColorBrush(Color.FromArgb(26, 255, 255, 0)),
    };
    private static readonly IBrush Corners = new RadialGradientBrush
    {
        GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.62), new GradientStop(Color.FromArgb(120, 0, 0, 0), 1.0) },
        RadiusX = new RelativeScalar(0.72, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.72, RelativeUnit.Relative),
    };

    public override void Render(DrawingContext context)
    {
        if (_effect == ScreenEffect.none || _columns <= 0 || _rows <= 0 || Bounds.Width < 1 || Bounds.Height < 1) return;
        if (_cache == null)
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            _cacheSize = Bounds.Size;
            _cache = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(_cacheSize.Width * scale), (int)Math.Ceiling(_cacheSize.Height * scale)), new Vector(96 * scale, 96 * scale));
            using (var drawing = _cache.CreateDrawingContext()) Draw(drawing, _cacheSize);
        }
        context.DrawImage(_cache, new Rect(Bounds.Size));
    }

    private void Draw(DrawingContext context, Size size)
    {
        var cellY = size.Height / _rows;
        var cellX = size.Width / _columns;
        switch (_effect)
        {
            case ScreenEffect.scanlines:
                // The lower third of each console line, darkened; nothing at all when lines are under 2 pixels tall.
                if (cellY < 2) return;
                for (var row = 0; row < _rows; row++)
                    context.FillRectangle(Line, new Rect(0, row * cellY + cellY * 0.62, size.Width, cellY * 0.38));
                break;
            case ScreenEffect.lcd:
                if (_dimMidtones) context.FillRectangle(Midtone, new Rect(size));
                if (cellX < 2.5 || cellY < 2.5) return;
                var thick = Math.Max(1, Math.Min(cellX, cellY) * 0.14);
                for (var row = 1; row < _rows; row++) context.FillRectangle(Grid, new Rect(0, row * cellY - thick / 2, size.Width, thick));
                for (var column = 1; column < _columns; column++) context.FillRectangle(Grid, new Rect(column * cellX - thick / 2, 0, thick, size.Height));
                break;
            case ScreenEffect.crt:
                // An aperture grille (thin colour stripes three screen pixels wide), deeper scanlines and darker corners.
                for (var x = 0.0; x < size.Width; x += 3)
                    for (var stripe = 0; stripe < 3; stripe++)
                        context.FillRectangle(Mask[stripe], new Rect(x + stripe, 0, 1, size.Height));
                if (cellY >= 2)
                    for (var row = 0; row < _rows; row++)
                    {
                        context.FillRectangle(Scan, new Rect(0, row * cellY + cellY * 0.55, size.Width, cellY * 0.2));
                        context.FillRectangle(DeepScan, new Rect(0, row * cellY + cellY * 0.75, size.Width, cellY * 0.25));
                    }
                context.FillRectangle(Corners, new Rect(size));
                break;
            // The shader draws these from the console's pixels; over a GPU core's picture (or without shaders) the
            // overlay can only lay a pattern on top, so they come out close rather than exact.
            case ScreenEffect.gameBoyGreen:
                context.FillRectangle(Green, new Rect(size));
                if (cellX < 2.5 || cellY < 2.5) return;
                var line = Math.Max(1, Math.Min(cellX, cellY) * 0.12);
                for (var row = 1; row < _rows; row++) context.FillRectangle(GreenGap, new Rect(0, row * cellY - line / 2, size.Width, line));
                for (var column = 1; column < _columns; column++) context.FillRectangle(GreenGap, new Rect(column * cellX - line / 2, 0, line, size.Height));
                break;
            case ScreenEffect.softLCD:
                if (_dimMidtones) context.FillRectangle(Midtone, new Rect(size));
                if (cellX < 2.5 || cellY < 2.5) return;
                var soft = Math.Max(1, Math.Min(cellX, cellY) * 0.1);
                for (var row = 1; row < _rows; row++) context.FillRectangle(SoftGrid, new Rect(0, row * cellY - soft / 2, size.Width, soft));
                for (var column = 1; column < _columns; column++) context.FillRectangle(SoftGrid, new Rect(column * cellX - soft / 2, 0, soft, size.Height));
                break;
            case ScreenEffect.arcadeCRT:
                for (var x = 0.0; x < size.Width; x += 3)
                    for (var stripe = 0; stripe < 3; stripe++)
                        context.FillRectangle(Stripes[stripe], new Rect(x + stripe, 0, 1, size.Height));
                if (cellY >= 2)
                    for (var row = 0; row < _rows; row++)
                        context.FillRectangle(DeepScan, new Rect(0, row * cellY + cellY * 0.6, size.Width, cellY * 0.4));
                context.FillRectangle(Edges, new Rect(size));
                // Rounded corners, as the tube's mask has.
                var radius = Math.Min(size.Width, size.Height) * 0.035;
                var corners = new PathGeometry();
                using (var path = corners.Open())
                {
                    foreach (var (cx, cy, dx, dy) in new[] { (0.0, 0.0, 1, 1), (size.Width, 0.0, -1, 1), (0.0, size.Height, 1, -1), (size.Width, size.Height, -1, -1) })
                    {
                        path.BeginFigure(new Point(cx, cy), true);
                        path.LineTo(new Point(cx + dx * radius, cy));
                        path.ArcTo(new Point(cx, cy + dy * radius), new Size(radius, radius), 0, false, dx * dy < 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
                        path.EndFigure(true);
                    }
                }
                context.DrawGeometry(Black, null, corners);
                break;
        }
    }
}
