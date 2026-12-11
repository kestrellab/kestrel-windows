using ShapePath = Avalonia.Controls.Shapes.Path;
using Kestrel.Design;
using static Kestrel.Controller.ControllerManager;

namespace Kestrel.Controller;

/// What a button does in the menus.
public enum PadAction { confirm, back, secondary, favorite, tabs, menu }

/// Button art for the hint bar and the Controller help: each button drawn the way it looks on the controller in
/// hand, with its own colours (Xbox's coloured letters, PlayStation's shapes, the GameCube's green A and red B...).
public static class PadGlyphs
{
    private enum Shape { letter, cross, circle, square, triangle }

    private sealed record Look(string Text, Color Fill, Color Ink, Shape Shape = Shape.letter, bool Pill = false);

    private static Color Hex(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static readonly Color Dark = Hex(0x23252B), White = Colors.White, Grey = Hex(0x4A4D57);

    /// The retro bit that does an action in the menus (ControllerManager reads it the same way).
    public static int Bit(this PadAction action, PadKind kind) => action switch
    {
        PadAction.confirm => kind.ConfirmsWithA() ? RetroA : RetroB,
        PadAction.back => kind.ConfirmsWithA() ? RetroB : RetroA,
        PadAction.secondary => RetroY,
        PadAction.favorite => RetroX,
        PadAction.menu => RetroStart,
        _ => RetroL,
    };

    /// Whether the controller has the buttons for an action (a Wii Remote alone has no shoulder buttons).
    public static bool Has(this PadKind kind, PadAction action) => !(kind == PadKind.wiiRemote && action == PadAction.tabs);

    /// The button's name as printed, for text ("A", "Cross", "L1 / R1").
    public static string Name(this PadKind kind, PadAction action)
    {
        if (action == PadAction.tabs) return string.Join(" / ", Tabs(kind).Select(look => look.Text));
        var look = Face(kind, action.Bit(kind));
        return look.Shape switch
        {
            Shape.cross => "Cross", Shape.circle => "Circle", Shape.square => "Square", Shape.triangle => "Triangle",
            _ => look.Text == "☰" ? "Menu" : look.Text,
        };
    }

    /// The badge(s) for an action on this controller.
    public static Control Badge(PadKind kind, PadAction action)
    {
        if (action == PadAction.tabs)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            foreach (var look in Tabs(kind)) row.Children.Add(Draw(look));
            return row;
        }
        return Draw(Face(kind, action.Bit(kind)));
    }

    private static Look[] Tabs(PadKind kind) => kind switch
    {
        PadKind.xbox => new[] { new Look("LB", Dark, White, Pill: true), new Look("RB", Dark, White, Pill: true) },
        PadKind.playStation => new[] { new Look("L1", Dark, White, Pill: true), new Look("R1", Dark, White, Pill: true) },
        PadKind.gameCube => new[] { new Look("L", Hex(0xB9BBC6), Hex(0x2A2C34), Pill: true), new Look("R", Hex(0xB9BBC6), Hex(0x2A2C34), Pill: true) },
        PadKind.n64 => new[] { new Look("L", Hex(0x8C8F99), White, Pill: true), new Look("R", Hex(0x8C8F99), White, Pill: true) },
        PadKind.wiiRemoteNunchuk => new[] { new Look("1", White, Grey), new Look("2", White, Grey) },
        PadKind.nintendo => new[] { new Look("L", Grey, White, Pill: true), new Look("R", Grey, White, Pill: true) },
        _ => new[] { new Look("L1", Grey, White, Pill: true), new Look("R1", Grey, White, Pill: true) },
    };

    private static Look Face(PadKind kind, int bit) => kind switch
    {
        // Dark buttons with coloured letters.
        PadKind.xbox => bit switch
        {
            RetroB => new Look("A", Dark, Hex(0x6CC04A)),
            RetroA => new Look("B", Dark, Hex(0xE5483A)),
            RetroY => new Look("X", Dark, Hex(0x3A8EE6)),
            RetroX => new Look("Y", Dark, Hex(0xF5C518)),
            _ => new Look("☰", Dark, White),
        },
        PadKind.playStation => bit switch
        {
            RetroB => new Look("", Dark, Hex(0x7EA7E6), Shape.cross),
            RetroA => new Look("", Dark, Hex(0xFF6B6B), Shape.circle),
            RetroY => new Look("", Dark, Hex(0xE08FCF), Shape.square),
            RetroX => new Look("", Dark, Hex(0x3FD9B0), Shape.triangle),
            _ => new Look("OPTIONS", Dark, White, Pill: true),
        },
        // The big green A, the red B, grey X and Y, and START.
        PadKind.gameCube => bit switch
        {
            RetroA => new Look("A", Hex(0x16A878), White),
            RetroB => new Look("B", Hex(0xD62839), White),
            RetroX => new Look("X", Hex(0xC9CBD4), Hex(0x2A2C34)),
            RetroY => new Look("Y", Hex(0xC9CBD4), Hex(0x2A2C34)),
            _ => new Look("START", Hex(0xC9CBD4), Hex(0x2A2C34), Pill: true),
        },
        // Blue A, green B, yellow C buttons, red START.
        PadKind.n64 => bit switch
        {
            RetroA => new Look("A", Hex(0x2E5BD8), White),
            RetroB => new Look("B", Hex(0x2FA84F), White),
            RetroX => new Look("C", Hex(0xF2C230), Hex(0x2A2C34)),
            RetroY => new Look("C", Hex(0xF2C230), Hex(0x2A2C34)),
            _ => new Look("START", Hex(0xD62839), White, Pill: true),
        },
        // White buttons with grey print; held sideways in the menus.
        PadKind.wiiRemote => bit switch
        {
            RetroA => new Look("2", White, Grey),
            RetroB => new Look("1", White, Grey),
            RetroX => new Look("A", White, Grey),
            RetroY => new Look("B", White, Grey),
            _ => new Look("+", White, Grey),
        },
        PadKind.wiiRemoteNunchuk => bit switch
        {
            RetroA => new Look("A", White, Grey),
            RetroB => new Look("B", White, Grey),
            RetroX => new Look("C", White, Grey),
            RetroY => new Look("Z", White, Grey),
            _ => new Look("+", White, Grey),
        },
        // Switch Pro, Joy-Con and the rest of Nintendo's: dark buttons, white letters, A on the right.
        PadKind.nintendo => bit switch
        {
            RetroA => new Look("A", Grey, White),
            RetroB => new Look("B", Grey, White),
            RetroX => new Look("X", Grey, White),
            RetroY => new Look("Y", Grey, White),
            _ => new Look("+", Grey, White),
        },
        _ => bit switch
        {
            RetroB => new Look("A", Grey, White),
            RetroA => new Look("B", Grey, White),
            RetroY => new Look("X", Grey, White),
            RetroX => new Look("Y", Grey, White),
            _ => new Look("☰", Grey, White),
        },
    };

    private static Control Draw(Look look)
    {
        Control content = look.Shape switch
        {
            Shape.letter => new TextBlock
            {
                Text = look.Text,
                FontSize = look.Text.Length > 2 ? 9 : 12,
                FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(look.Ink),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            _ => new ShapePath
            {
                Data = Geometry.Parse(look.Shape switch
                {
                    Shape.cross => "M1,1 L11,11 M11,1 L1,11",
                    Shape.circle => "M6,1 A5,5 0 1 1 5.99,1 Z",
                    Shape.square => "M1.5,1.5 L10.5,1.5 L10.5,10.5 L1.5,10.5 Z",
                    _ => "M6,1 L11,10.5 L1,10.5 Z",
                }),
                Stroke = new SolidColorBrush(look.Ink),
                StrokeThickness = 1.8,
                StrokeLineCap = PenLineCap.Round,
                Width = 12,
                Height = 12,
                Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        return new Border
        {
            Child = content,
            Background = new SolidColorBrush(look.Fill),
            BorderBrush = new SolidColorBrush(Colors.White.Opacity(0.14)),
            BorderThickness = new Thickness(1),
            Height = 24,
            MinWidth = 24,
            Padding = new Thickness(look.Pill || look.Text.Length > 1 ? 7 : 0, 0),
            CornerRadius = new CornerRadius(12),
            VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
