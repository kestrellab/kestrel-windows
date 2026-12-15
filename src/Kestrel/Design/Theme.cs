namespace Kestrel.Design;

/// The brand, ported value for value from the iOS app's Texel/Design/Theme.swift so a look change there carries over
/// here by editing one file. Where Windows can't match iOS exactly, docs/PLAN.md says so ("Look differences").
public static class KTheme
{
    public static Color Hex(uint hex, double opacity = 1) =>
        Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), (byte)((hex >> 16) & 0xFF), (byte)((hex >> 8) & 0xFF), (byte)(hex & 0xFF));

    public static Color Opacity(this Color color, double opacity) =>
        Color.FromArgb((byte)Math.Round(color.A * Math.Clamp(opacity, 0, 1)), color.R, color.G, color.B);

    /// The colour theme in use (Settings › Display › Colour theme; the iPhone's ThemePalette). Every colour below is
    /// the active palette's; pages built after a change use the new one.
    public static ThemePalette Palette { get; set; } = ThemePalette.neon;

    public static Color U => Hex(Palette.Colors().U);
    public static Color V => Hex(Palette.Colors().V);
    public static Color Violet => Hex(Palette.Colors().Violet);
    public static Color Rose => Hex(Palette.Colors().Rose);
    public static Color Graphite => Hex(Palette.Colors().Graphite);
    public static Color Substrate => Hex(Palette.Colors().Substrate);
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
        Text = text, FontFamily = DisplayFamily, FontSize = Access.Text(size), FontWeight = weight, Foreground = Brushes.White,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// Numbers, timers and small labels.
    public static TextBlock Mono(string text, double size, FontWeight weight = FontWeight.Medium) => new()
    {
        Text = text, FontFamily = TextFamily, FontSize = Access.Text(size), FontWeight = weight, Foreground = Brushes.White,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// Windows' Text size applies to Display, Mono and Body text (Access.TextScale), as Dynamic Type does on the iPhone.
    public static TextBlock Body(string text, double size = 14, FontWeight weight = FontWeight.Normal, double opacity = 1) => new()
    {
        Text = text, FontFamily = TextFamily, FontSize = Access.Text(size), FontWeight = weight, Foreground = Tint(opacity),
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
    public static IBrush GlassFill => Vertical((Color.FromArgb(0x4C, 0xA8, 0xB2, 0xD0), 0), (Color.FromArgb(0x26, 0x8C, 0x96, 0xB4), 1));

    /// A glass edge: bright along the top, faint at the bottom.
    public static IBrush Rim => Vertical((Colors.White.Opacity(0.4), 0), (Colors.White.Opacity(0.08), 1));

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
            new BoxShadow { Blur = 40, Spread = 2, Color = U.Opacity(0.34) },
            new BoxShadow { OffsetX = -10, OffsetY = -10, Blur = 36, Color = Violet.Opacity(0.26) },
            new BoxShadow { OffsetX = 10, OffsetY = 10, Blur = 36, Color = V.Opacity(0.22) },
        });

    /// A popup clips its content to its rounded corners, which would clip its own glow too: this puts it in a frame
    /// that carries the glow and the popup's size and place, and returns the frame (the page's View).
    public static Border Lifted(Border inner)
    {
        var frame = new Border
        {
            Child = inner, CornerRadius = inner.CornerRadius, BoxShadow = inner.BoxShadow, Margin = inner.Margin,
            Width = inner.Width, MaxWidth = inner.MaxWidth, MaxHeight = inner.MaxHeight,
            HorizontalAlignment = inner.HorizontalAlignment, VerticalAlignment = inner.VerticalAlignment,
            Background = new SolidColorBrush(Substrate),
        };
        inner.BoxShadow = default;
        inner.Margin = default;
        inner.Width = double.NaN;
        inner.MaxWidth = double.PositiveInfinity;
        inner.MaxHeight = double.PositiveInfinity;
        inner.HorizontalAlignment = HorizontalAlignment.Stretch;
        inner.VerticalAlignment = VerticalAlignment.Stretch;
        return frame;
    }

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

/// The iPhone's colour themes (exp/reskin Texel/Design/Theme.swift ThemePalette), value for value. Neon is the
/// violet-blue-mint look.
public enum ThemePalette { neon, dusk, crimson, sakura, emerald, arctic, onyx }

public sealed record PaletteColors(uint Violet, uint U, uint V, uint Rose, uint Graphite, uint Substrate,
    (uint, uint, uint) Middle, (uint, uint, uint) Bottom);

public static class ThemePalettes
{
    public static string Label(this ThemePalette palette) => palette switch
    {
        ThemePalette.neon => "Neon", ThemePalette.dusk => "Dusk", ThemePalette.crimson => "Crimson", ThemePalette.sakura => "Sakura",
        ThemePalette.emerald => "Emerald", ThemePalette.arctic => "Arctic", _ => "Onyx",
    };

    private static readonly Dictionary<ThemePalette, PaletteColors> All = new()
    {
        [ThemePalette.neon] = new(0x8A5CFF, 0x3B6BFF, 0x2EE6C5, 0xFF5C9A, 0x080A12, 0x141927, (0x1B1C5C, 0x10245E, 0x0B3A52), (0x1A1550, 0x0C1C4A, 0x073A44)),
        [ThemePalette.dusk] = new(0xC4552B, 0xE8832E, 0xFFC86B, 0xE8504A, 0x100D0A, 0x1E1A15, (0x3A1A12, 0x48260F, 0x4A3614), (0x2C130D, 0x341E0C, 0x3A2A10)),
        [ThemePalette.crimson] = new(0x9E1030, 0xE8283C, 0xFF8A5C, 0xFF5C7A, 0x10070A, 0x201014, (0x3E0E18, 0x4E1018, 0x4A1A14), (0x2E0A12, 0x380C14, 0x36140F)),
        [ThemePalette.sakura] = new(0xB04BFF, 0xFF4FA3, 0xFFB0CF, 0xFF5C7A, 0x110A12, 0x201421, (0x34124A, 0x4A1240, 0x4A1F3A), (0x280C38, 0x340C2E, 0x3A162C)),
        [ThemePalette.emerald] = new(0x138A6A, 0x2FD38A, 0xC4F56A, 0xFF6B6B, 0x07100C, 0x112019, (0x0C3A2C, 0x0E4A30, 0x284A16), (0x082A20, 0x0A3322, 0x1C3812)),
        [ThemePalette.arctic] = new(0x3D5BD9, 0x2A8BDB, 0x9FDCFF, 0xFF6FA0, 0x060A12, 0x121B28, (0x14285C, 0x10406E, 0x285670), (0x0C1C44, 0x0A2C50, 0x183E54)),
        [ThemePalette.onyx] = new(0x3A3F4C, 0x6B7385, 0xB9C0D0, 0xFF6F8A, 0x09090B, 0x17181C, (0x202228, 0x26282F, 0x2C2E35), (0x18191D, 0x1C1D22, 0x202127)),
    };

    public static PaletteColors Colors(this ThemePalette palette) => All[palette];

    /// The app icon that goes with a theme (Assets/Icons).
    public static string IconName(this ThemePalette palette) => palette.Label();
}
