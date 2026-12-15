using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Kestrel.Design;
using Kestrel.Models;
using static Kestrel.Controller.ControllerManager;

namespace Kestrel.Controller;

/// A drawing of the console's own controller with each button where it sits on the original pad, and under each, the
/// button on the controller in hand that presses it (Settings › Controls and the in-game Controller layout). Drawn
/// here from the layout, not a photo: the shapes and colours follow the original pads.
public static class PadDiagram
{
    private enum Shape { round, pill, shoulder, stick }

    private sealed record Spot(int Id, double X, double Y, Shape Shape = Shape.round, uint Color = 0x3A3D46, double Size = 26, string? Text = null);

    private sealed record Plan(Spot[] Spots, (double x, double y)? Dpad, (double x, double y)[] Sticks, double Corner);

    private const int a = RetroA, b = RetroB, x = RetroX, y = RetroY, l = RetroL, r = RetroR, l2 = RetroL2, r2 = RetroR2,
        l3 = RetroL3, r3 = RetroR3, sel = RetroSelect, st = RetroStart;

    private const uint Red = 0xC8102E, Green = 0x2E9A48, Blue = 0x3B5BA9, Yellow = 0xD9A900, Grey = 0x3A3D46, Light = 0x6B6F7A,
        Pink = 0xC2569A, Teal = 0x1FA37A, Purple = 0x6A4BC4, Magenta = 0x9B2257;

    private static Plan? For(GameSystem system) => system switch
    {
        GameSystem.nes => new(new Spot[]
        {
            new(sel, 0.42, 0.62, Shape.pill), new(st, 0.56, 0.62, Shape.pill), new(b, 0.72, 0.6, Color: Red), new(a, 0.86, 0.6, Color: Red),
        }, (0.2, 0.55), Array.Empty<(double, double)>(), 10),
        GameSystem.gb or GameSystem.gbc => new(new Spot[]
        {
            new(sel, 0.42, 0.7, Shape.pill), new(st, 0.56, 0.7, Shape.pill), new(b, 0.72, 0.6, Color: Magenta), new(a, 0.86, 0.48, Color: Magenta),
        }, (0.2, 0.5), Array.Empty<(double, double)>(), 24),
        GameSystem.gba => new(new Spot[]
        {
            new(l, 0.16, 0.05, Shape.shoulder), new(r, 0.84, 0.05, Shape.shoulder),
            new(sel, 0.42, 0.72, Shape.pill), new(st, 0.56, 0.72, Shape.pill), new(b, 0.74, 0.58, Color: Light), new(a, 0.87, 0.46, Color: Light),
        }, (0.2, 0.5), Array.Empty<(double, double)>(), 50),
        GameSystem.snes => new(new Spot[]
        {
            new(l, 0.18, 0.05, Shape.shoulder), new(r, 0.82, 0.05, Shape.shoulder),
            new(sel, 0.41, 0.58, Shape.pill), new(st, 0.54, 0.58, Shape.pill),
            new(y, 0.71, 0.52, Color: Green), new(x, 0.8, 0.35, Color: Blue), new(b, 0.8, 0.69, Color: Yellow), new(a, 0.89, 0.52, Color: Red),
        }, (0.2, 0.52), Array.Empty<(double, double)>(), 70),
        GameSystem.nds => new(new Spot[]
        {
            new(l, 0.16, 0.05, Shape.shoulder), new(r, 0.84, 0.05, Shape.shoulder),
            new(sel, 0.43, 0.75, Shape.pill), new(st, 0.57, 0.75, Shape.pill),
            new(y, 0.72, 0.5), new(x, 0.81, 0.34), new(b, 0.81, 0.66), new(a, 0.9, 0.5),
        }, (0.2, 0.55), Array.Empty<(double, double)>(), 24),
        GameSystem.n3ds => new(new Spot[]
        {
            new(l, 0.16, 0.05, Shape.shoulder), new(l2, 0.34, 0.05, Shape.shoulder), new(r2, 0.66, 0.05, Shape.shoulder), new(r, 0.84, 0.05, Shape.shoulder),
            new(sel, 0.43, 0.75, Shape.pill), new(st, 0.57, 0.75, Shape.pill),
            new(y, 0.72, 0.5), new(x, 0.81, 0.34), new(b, 0.81, 0.66), new(a, 0.9, 0.5),
        }, (0.2, 0.66), new[] { (0.2, 0.36) }, 24),
        GameSystem.n64 => new(new Spot[]
        {
            new(sel, 0.14, 0.05, Shape.shoulder), new(r2, 0.86, 0.05, Shape.shoulder), new(l2, 0.5, 0.86, Shape.pill, Text: "Z"),
            new(st, 0.5, 0.4, Color: Red, Size: 22),
            new(y, 0.65, 0.5, Color: Green), new(b, 0.73, 0.66, Color: Blue, Size: 30),
            new(x, 0.87, 0.24, Color: Yellow, Size: 22, Text: "C▲"), new(a, 0.87, 0.6, Color: Yellow, Size: 22, Text: "C▼"),
            new(l, 0.79, 0.42, Color: Yellow, Size: 22, Text: "C◀"), new(r, 0.95, 0.42, Color: Yellow, Size: 22, Text: "C▶"),
        }, (0.15, 0.42), new[] { (0.5, 0.66) }, 40),
        GameSystem.gamecube => new(new Spot[]
        {
            new(l2, 0.14, 0.05, Shape.shoulder), new(r2, 0.86, 0.05, Shape.shoulder), new(r, 0.7, 0.05, Shape.pill, Purple),
            new(st, 0.5, 0.45, Size: 20),
            new(a, 0.76, 0.5, Color: Teal, Size: 36), new(b, 0.65, 0.63, Color: Red, Size: 22),
            new(x, 0.88, 0.36, Color: Light, Size: 24), new(y, 0.72, 0.3, Color: Light, Size: 24),
        }, (0.33, 0.76), new[] { (0.18, 0.42), (0.67, 0.8) }, 60),
        GameSystem.genesis or GameSystem.segaCD => new(new Spot[]
        {
            new(st, 0.48, 0.32, Shape.pill), new(sel, 0.48, 0.62, Shape.pill),
            new(y, 0.64, 0.64), new(b, 0.76, 0.6), new(a, 0.88, 0.56),
            new(l, 0.64, 0.42, Size: 20), new(x, 0.76, 0.38, Size: 20), new(r, 0.88, 0.34, Size: 20),
        }, (0.2, 0.52), Array.Empty<(double, double)>(), 60),
        GameSystem.saturn => new(new Spot[]
        {
            new(l2, 0.16, 0.05, Shape.shoulder), new(r2, 0.84, 0.05, Shape.shoulder), new(st, 0.5, 0.6, Shape.pill),
            new(b, 0.64, 0.66), new(a, 0.76, 0.62), new(r, 0.88, 0.58),
            new(y, 0.64, 0.42, Size: 20), new(x, 0.76, 0.38, Size: 20), new(l, 0.88, 0.34, Size: 20),
        }, (0.2, 0.52), Array.Empty<(double, double)>(), 60),
        GameSystem.ps1 or GameSystem.ps2 or GameSystem.ps3 => new(new Spot[]
        {
            new(l, 0.16, 0.05, Shape.shoulder), new(l2, 0.31, 0.05, Shape.shoulder), new(r2, 0.69, 0.05, Shape.shoulder), new(r, 0.84, 0.05, Shape.shoulder),
            new(sel, 0.42, 0.45, Shape.pill), new(st, 0.58, 0.45, Shape.pill),
            new(x, 0.82, 0.29, Color: Green, Text: "△"), new(y, 0.74, 0.45, Color: Pink, Text: "□"),
            new(a, 0.9, 0.45, Color: Red, Text: "○"), new(b, 0.82, 0.61, Color: Blue, Text: "✕"),
            new(l3, 0.37, 0.77, Shape.stick), new(r3, 0.63, 0.77, Shape.stick),
        }, (0.18, 0.45), Array.Empty<(double, double)>(), 50),
        GameSystem.psp or GameSystem.vita => new(new Spot[]
        {
            new(l, 0.14, 0.05, Shape.shoulder), new(r, 0.86, 0.05, Shape.shoulder),
            new(sel, 0.44, 0.8, Shape.pill), new(st, 0.56, 0.8, Shape.pill),
            new(x, 0.84, 0.3, Color: Green, Text: "△"), new(y, 0.76, 0.46, Color: Pink, Text: "□"),
            new(a, 0.92, 0.46, Color: Red, Text: "○"), new(b, 0.84, 0.62, Color: Blue, Text: "✕"),
        }, (0.16, 0.42), new[] { (0.16, 0.74) }, 60),
        GameSystem.dreamcast => new(new Spot[]
        {
            new(l2, 0.16, 0.05, Shape.shoulder), new(r2, 0.84, 0.05, Shape.shoulder), new(st, 0.5, 0.72, Size: 18),
            new(y, 0.7, 0.52, Color: Yellow), new(x, 0.8, 0.36, Color: Green), new(b, 0.8, 0.68, Color: Red), new(a, 0.9, 0.52, Color: Blue),
        }, (0.22, 0.66), new[] { (0.22, 0.34) }, 60),
        GameSystem.xbox360 or GameSystem.xbox => new(new Spot[]
        {
            new(l2, 0.14, 0.05, Shape.shoulder), new(l, 0.31, 0.05, Shape.shoulder), new(r, 0.69, 0.05, Shape.shoulder), new(r2, 0.86, 0.05, Shape.shoulder),
            new(sel, 0.42, 0.4, Shape.pill), new(st, 0.58, 0.4, Shape.pill),
            new(a, 0.82, 0.6, Color: Green), new(b, 0.9, 0.45, Color: Red), new(x, 0.74, 0.45, Color: Blue), new(y, 0.82, 0.3, Color: Yellow),
            new(l3, 0.2, 0.4, Shape.stick), new(r3, 0.64, 0.74, Shape.stick),
        }, (0.36, 0.74), Array.Empty<(double, double)>(), 60),
        GameSystem.wiiu or GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2 => new(new Spot[]
        {
            new(l2, 0.14, 0.05, Shape.shoulder), new(l, 0.31, 0.05, Shape.shoulder), new(r, 0.69, 0.05, Shape.shoulder), new(r2, 0.86, 0.05, Shape.shoulder),
            new(sel, 0.4, 0.3, Shape.pill), new(st, 0.6, 0.3, Shape.pill),
            new(a, 0.9, 0.45), new(b, 0.82, 0.6), new(x, 0.82, 0.3), new(y, 0.74, 0.45),
            new(l3, 0.2, 0.4, Shape.stick), new(r3, 0.64, 0.74, Shape.stick),
        }, (0.36, 0.74), Array.Empty<(double, double)>(), 60),
        _ => null,
    };

    /// Short label of the controller-in-hand button for a source ("A", "LB", "Cross").
    private static string Short(PadSource source, PadKind kind)
    {
        var label = source.Label(kind);
        foreach (var cut in new[] { " · ", " (" })
            if (label.IndexOf(cut, StringComparison.Ordinal) is int at and > 0) label = label[..at];
        return label.Replace("Left stick press", "L-stick").Replace("Right stick press", "R-stick").Replace(" stick press", "-stick");
    }

    private static string StartLabel(PadKind kind) => kind switch
    {
        PadKind.xbox => "Menu",
        PadKind.playStation => "Options",
        PadKind.nintendo => "Plus",
        PadKind.wiiRemote or PadKind.wiiRemoteNunchuk => "Plus",
        _ => "Start",
    };

    public static Control Build(GameSystem system, ControlProfiles controls, PadKind kind, double width = 420, Guid? game = null)
    {
        var height = width * 0.52;
        var layout = For(system) ?? Generic(system);
        var canvas = new Canvas { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Center };
        var body = new Border
        {
            Width = width * 0.94, Height = height * 0.78, CornerRadius = new CornerRadius(layout.Corner),
            Background = KTheme.Tint(0.07), BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1.5),
        };
        Canvas.SetLeft(body, width * 0.03);
        Canvas.SetTop(body, height * 0.14);
        // The N64 pad's three handles.
        if (system == GameSystem.n64)
            foreach (var hx in new[] { 0.14, 0.5, 0.86 })
            {
                var handle = new Border { Width = width * 0.16, Height = height * 0.14, CornerRadius = new CornerRadius(0, 0, 30, 30),
                    Background = KTheme.Tint(0.07), BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1.5, 0, 1.5, 1.5) };
                Canvas.SetLeft(handle, width * hx - width * 0.08);
                Canvas.SetTop(handle, height * 0.86);
                canvas.Children.Add(handle);
            }
        canvas.Children.Add(body);

        string From(int id)
        {
            var names = ControlMappings.Sources.Where(source => controls.Target(system, source, game) == id).Select(source => Short(source, kind)).ToList();
            if (id == st) names.Insert(0, StartLabel(kind));
            // The C buttons are also on the right stick.
            if (names.Count == 0 && system == GameSystem.n64 && id is x or a or l or r) names.Add("R-stick");
            return names.Count == 0 ? "—" : string.Join(" / ", names.Distinct());
        }

        void Chip(double cx, double top, string text)
        {
            var chip = new TextBlock
            {
                Text = text, FontSize = 9.5, FontWeight = FontWeight.Bold, Width = 84, TextAlignment = TextAlignment.Center,
                Foreground = text == "—" ? KTheme.Tint(0.35) : new SolidColorBrush(KTheme.V), TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Canvas.SetLeft(chip, cx - 42);
            Canvas.SetTop(chip, top);
            canvas.Children.Add(chip);
        }

        if (layout.Dpad is (double dx, double dy))
        {
            double cx = dx * width, cy = dy * height, arm = 13, len = 40;
            foreach (var (w, h) in new[] { (len, arm), (arm, len) })
            {
                var bar = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromRgb(0x5A, 0x5E, 0x6A)) };
                Canvas.SetLeft(bar, cx - w / 2);
                Canvas.SetTop(bar, cy - h / 2);
                canvas.Children.Add(bar);
            }
            Chip(cx, cy + len / 2 + 1, "D-pad");
        }
        foreach (var (sx, sy) in layout.Sticks)
            DrawStick(canvas, sx * width, sy * height, null);

        foreach (var spot in layout.Spots)
        {
            double cx = spot.X * width, cy = spot.Y * height;
            var name = spot.Text ?? system.ButtonName(spot.Id);
            if (spot.Shape == Shape.stick)
            {
                DrawStick(canvas, cx, cy, name);
                Chip(cx, cy + 18, From(spot.Id));
                continue;
            }
            var (w, h, corner) = spot.Shape switch
            {
                Shape.pill => (Math.Max(spot.Size * 1.5, name.Length * 6.5 + 12), spot.Size * 0.62, spot.Size * 0.31),
                Shape.shoulder => (Math.Max(60, name.Length * 6.5 + 14), 18.0, 8.0),
                _ => (spot.Size, spot.Size, spot.Size / 2),
            };
            var button = new Border
            {
                Width = w, Height = h, CornerRadius = new CornerRadius(corner),
                Background = new SolidColorBrush(Color.FromRgb((byte)(spot.Color >> 16), (byte)(spot.Color >> 8), (byte)spot.Color)),
                BorderBrush = KTheme.Tint(0.25), BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = name, Foreground = Brushes.White, FontWeight = FontWeight.Bold,
                    FontSize = spot.Shape == Shape.round && name.Length > 2 ? 8 : 10.5,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Canvas.SetLeft(button, cx - w / 2);
            Canvas.SetTop(button, cy - h / 2);
            canvas.Children.Add(button);
            Chip(cx, cy + h / 2 + 1, From(spot.Id));
        }
        var legend = KTheme.Body("Under each button: what presses it on your " + kind.Title().Replace("Controller", "controller"), 11, opacity: 0.5)
            .With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextWrapping = TextWrapping.Wrap; });
        return UI.VStack(4, canvas, legend);
    }

    private static void DrawStick(Canvas canvas, double cx, double cy, string? name)
    {
        var ring = new Ellipse { Width = 32, Height = 32, Fill = new SolidColorBrush(Color.FromRgb(0x24, 0x26, 0x2C)), Stroke = KTheme.Tint(0.3), StrokeThickness = 1.5 };
        Canvas.SetLeft(ring, cx - 16);
        Canvas.SetTop(ring, cy - 16);
        canvas.Children.Add(ring);
        if (name == null) return;
        var text = new TextBlock { Text = name.Replace("Left stick button", "L3").Replace("Right stick button", "R3"), FontSize = 9, FontWeight = FontWeight.Bold, Foreground = Brushes.White, Width = 32, TextAlignment = TextAlignment.Center };
        Canvas.SetLeft(text, cx - 16);
        Canvas.SetTop(text, cy - 6);
        canvas.Children.Add(text);
    }

    /// Consoles without a drawing of their own: a plain pad with the d-pad on the left, Select and Start in the middle
    /// and the console's other buttons in rows on the right.
    private static Plan Generic(GameSystem system)
    {
        var spots = new List<Spot>();
        var buttons = system.PadButtons();
        if (buttons.Any(button => button.id == sel)) spots.Add(new(sel, 0.4, 0.78, Shape.pill));
        if (buttons.Any(button => button.id == st)) spots.Add(new(st, 0.55, 0.78, Shape.pill));
        var rest = buttons.Where(button => button.id is not (sel or st)).ToList();
        const int columns = 3;
        var rows = Math.Max(1, (rest.Count + columns - 1) / columns);
        for (var i = 0; i < rest.Count; i++)
        {
            var column = i % columns;
            var row = i / columns;
            var yAt = rows == 1 ? 0.5 : 0.3 + row * (0.42 / Math.Max(1, rows - 1));
            spots.Add(new(rest[i].id, 0.5 + column * 0.17 + (rest.Count <= 2 ? 0.17 : 0), yAt, Shape.pill, Light, 26));
        }
        return new(spots.ToArray(), (0.18, 0.5), Array.Empty<(double, double)>(), 30);
    }
}
