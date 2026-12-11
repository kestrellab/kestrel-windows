namespace Kestrel.Design;

/// The brand, ported value for value from the iOS app's Texel/Design/Theme.swift so a look change there carries over
/// here by editing one file. Where Windows can't match iOS exactly, docs/PLAN.md says so ("Look differences").
public static class KTheme
{
    public static Color Hex(uint hex, double opacity = 1) =>
        Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), (byte)((hex >> 16) & 0xFF), (byte)((hex >> 8) & 0xFF), (byte)(hex & 0xFF));

    public static Color Opacity(this Color color, double opacity) =>
        Color.FromArgb((byte)Math.Round(color.A * Math.Clamp(opacity, 0, 1)), color.R, color.G, color.B);

    public static readonly Color U = Hex(0x3B6BFF);
    public static readonly Color V = Hex(0x2EE6C5);
    public static readonly Color Violet = Hex(0x8A5CFF);
    public static readonly Color Rose = Hex(0xFF5C9A);
    public static readonly Color Graphite = Hex(0x080A12);
    public static readonly Color Substrate = Hex(0x141927);
    public static readonly Color Wafer = Hex(0xEEF1F5);

    public static IBrush Solid(Color color) => new SolidColorBrush(color);
    public static IBrush Tint(double opacity) => new SolidColorBrush(Colors.White.Opacity(opacity));
    public static IBrush Black(double opacity) => new SolidColorBrush(Colors.Black.Opacity(opacity));

    /// The signature sweep: violet through U blue into V mint (topLeading to bottomTrailing).
    public static IBrush Brand => Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative),
        (Violet, 0), (U, 0.5), (V, 1));

    /// The pause card's primary action: violet into U, leading to trailing.
    public static IBrush PrimaryAction => Linear(new RelativePoint(0, 0.5, RelativeUnit.Relative), new RelativePoint(1, 0.5, RelativeUnit.Relative),
        (Violet.Opacity(0.86), 0), (U.Opacity(0.85), 1));

    public static LinearGradientBrush Linear(RelativePoint start, RelativePoint end, params (Color color, double offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end, GradientStops = new GradientStops() };
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(color, offset));
        return brush;
    }

    public static LinearGradientBrush Vertical(params (Color color, double offset)[] stops) =>
        Linear(new RelativePoint(0.5, 0, RelativeUnit.Relative), new RelativePoint(0.5, 1, RelativeUnit.Relative), stops);

    // MARK: Type
    // iOS uses SF Pro Rounded for display text. Apple's fonts can't ship on Windows, so the display face is Segoe UI
    // Variable Display (Windows 11) or Segoe UI, bold. See PLAN.md.

    /// Headings are rounded, as the iPhone's are (SF Rounded there): Nunito (SIL OFL), its weights cut from the variable
    /// font in CI. A local build without it falls back to Segoe UI.
    public static readonly FontFamily DisplayFamily = HasRounded()
        ? new("avares://KestrelLab/Assets/Fonts#Nunito, Segoe UI Variable Display, Segoe UI, Arial")
        : new("Segoe UI Variable Display, Segoe UI, Arial");

    private static bool HasRounded()
    {
        try { return Avalonia.Platform.AssetLoader.Exists(new Uri("avares://KestrelLab/Assets/Fonts/Nunito-Bold.ttf")); }
        catch (Exception) { return false; }
    }
    public static readonly FontFamily TextFamily = new("Segoe UI Variable Text, Segoe UI, Arial");
    public static readonly FontFamily IconFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static TextBlock Display(string text, double size, FontWeight weight = FontWeight.Bold) => new()
    {
        Text = text, FontFamily = DisplayFamily, FontSize = size, FontWeight = weight, Foreground = Brushes.White,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// Numbers, timers and small labels.
    public static TextBlock Mono(string text, double size, FontWeight weight = FontWeight.Medium) => new()
    {
        Text = text, FontFamily = TextFamily, FontSize = size, FontWeight = weight, Foreground = Brushes.White,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    public static TextBlock Body(string text, double size = 14, FontWeight weight = FontWeight.Normal, double opacity = 1) => new()
    {
        Text = text, FontFamily = TextFamily, FontSize = size, FontWeight = weight, Foreground = Tint(opacity),
        TextWrapping = TextWrapping.Wrap,
    };

    /// SF Symbols in the iOS app; the nearest Segoe Fluent Icons glyph here (Icons.cs).
    public static TextBlock Icon(string glyph, double size = 15, IBrush? brush = null) => new()
    {
        Text = glyph, FontFamily = IconFamily, FontSize = size, Foreground = brush ?? Brushes.White,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    // MARK: Surfaces

    /// Liquid Glass on iOS 26, a material card before it. Avalonia can't blur what is behind one element, so this is
    /// the pre-iOS 26 look without the blur: a translucent plate and a hairline.
    public static Border GlassCard(Control? child = null, double cornerRadius = 24) => new()
    {
        Child = child,
        CornerRadius = new CornerRadius(cornerRadius),
        Background = GlassFill,
        BorderBrush = Rim,
        BorderThickness = new Thickness(1),
        BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 4, Blur = 14, Color = Colors.Black.Opacity(0.25) }),
    };

    /// The iPhone's glass: a little lighter at the top, as if lit from above.
    public static IBrush GlassFill => Vertical((Color.FromArgb(0x3A, 0x9C, 0xA6, 0xC4), 0), (Color.FromArgb(0x24, 0x8C, 0x96, 0xB4), 1));

    /// A glass edge: bright along the top, faint at the bottom.
    public static IBrush Rim => Vertical((Colors.White.Opacity(0.28), 0), (Colors.White.Opacity(0.07), 1));

    /// The glow under a selected or main button (Play, the chosen tab), in the brand's colours as on the iPhone.
    public static BoxShadows AccentGlow => new(new BoxShadow { OffsetY = 6, Blur = 30, Color = U.Opacity(0.55) },
        new[] { new BoxShadow { Blur = 12, Color = Violet.Opacity(0.45) } });

    /// Makes a brand-coloured box glow, with a light glass rim.
    public static T Glowing<T>(this T border) where T : Border
    {
        border.BoxShadow = AccentGlow;
        border.BorderBrush = Vertical((Colors.White.Opacity(0.45), 0), (Colors.White.Opacity(0.12), 1));
        border.BorderThickness = new Thickness(1);
        return border;
    }

    /// A plain capsule given the glass look (fill and rim).
    public static T Glass<T>(this T border) where T : Border
    {
        border.Background = GlassFill;
        border.BorderBrush = Rim;
        border.BorderThickness = new Thickness(1);
        return border;
    }

    /// A popup's edge: its drop shadow, and a soft glow of the brand's colours around it (violet towards the top left,
    /// mint towards the bottom right, U blue all round).
    public static BoxShadows SheetShadow => new(new BoxShadow { OffsetY = 14, Blur = 30, Color = Colors.Black.Opacity(0.5) },
        new[]
        {
            new BoxShadow { Blur = 46, Spread = 1, Color = U.Opacity(0.22) },
            new BoxShadow { OffsetX = -10, OffsetY = -10, Blur = 40, Color = Violet.Opacity(0.16) },
            new BoxShadow { OffsetX = 10, OffsetY = 10, Blur = 40, Color = V.Opacity(0.14) },
        });

    public static BoxShadows Shadow(Color color, double radius, double y) =>
        new(new BoxShadow { OffsetX = 0, OffsetY = y, Blur = radius, Color = color });

    /// A capsule (fully rounded) border.
    public static Border Capsule(Control child, IBrush background, double height, double horizontalPadding) => new()
    {
        Child = child, Background = background, Height = height, CornerRadius = new CornerRadius(height / 2),
        Padding = new Thickness(horizontalPadding, 0), VerticalAlignment = VerticalAlignment.Center,
    };

    // MARK: Motion

    /// SwiftUI's .spring(response: 0.28, dampingFraction: 0.72), used by focusRing.
    public static readonly Easing FocusSpring = new SpringEasing(0.28, 0.72);
    /// Sheets and panels opening: a quick spring with a little overshoot (iOS's sheet pop).
    public static readonly Easing PopSpring = new SpringEasing(0.32, 0.68);
    public static readonly TimeSpan PopDuration = TimeSpan.FromSeconds(0.42);
    public static readonly TimeSpan FocusSpringDuration = TimeSpan.FromSeconds(0.5);
    /// .easeOut(duration: 0.2), used to scroll the focused tile into view.
    public static readonly TimeSpan ScrollDuration = TimeSpan.FromSeconds(0.2);
}

/// A damped spring as an easing curve over a fixed duration: SwiftUI's spring(response:dampingFraction:).
public sealed class SpringEasing : Easing
{
    private readonly double _response;
    private readonly double _damping;
    private const double Seconds = 0.5;

    public SpringEasing(double response, double damping)
    {
        _response = response;
        _damping = damping;
    }

    public override double Ease(double progress)
    {
        if (progress >= 1) return 1;
        var t = progress * Seconds;
        var omega = 2 * Math.PI / _response;
        var zeta = _damping;
        var omegaD = omega * Math.Sqrt(1 - zeta * zeta);
        return 1 - Math.Exp(-zeta * omega * t) * (Math.Cos(omegaD * t) + zeta * omega / omegaD * Math.Sin(omegaD * t));
    }
}
