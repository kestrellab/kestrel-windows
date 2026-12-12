using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Models;

namespace Kestrel.Views;

/// The PIN pad for kid mode: four digits by mouse, keyboard or controller. Asks for the PIN in use, or for a new one twice.
public sealed class PinView : IPage
{
    private const int Length = 4;
    private static readonly string[] Keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "cancel", "0", "delete" };

    private readonly AppModel _app;
    private readonly bool _choosing;
    private readonly Action<string> _done;
    private readonly Border _root;
    private readonly TextBlock _title = KTheme.Display("", 20, FontWeight.SemiBold);
    private readonly TextBlock _note = KTheme.Body("", 13, opacity: 0.7);
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly List<FocusRing> _rings = new();
    private int _focus = 4;
    private string _typed = "";
    private string? _first;

    /// Wrong PINs in a row, and until when the pad waits after too many: shared, so reopening the pad doesn't reset them.
    private static int s_wrong;
    private static DateTime s_waitUntil;

    public Control View { get; }

    public PinView(AppModel app, bool choosing, Action<string> done)
    {
        _app = app;
        _choosing = choosing;
        _done = done;
        foreach (var text in new[] { _title, _note })
        {
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.TextAlignment = TextAlignment.Center;
            text.TextWrapping = TextWrapping.Wrap;
        }
        var pad = new UniformGrid { Columns = 3, HorizontalAlignment = HorizontalAlignment.Center };
        for (var i = 0; i < Keys.Length; i++)
        {
            var index = i;
            Control face = Keys[i] switch
            {
                "cancel" => KTheme.Icon(Icons.Close, 16),
                "delete" => KTheme.Icon("\uE750", 16),
                var digit => KTheme.Display(digit, 22, FontWeight.SemiBold),
            };
            face.HorizontalAlignment = HorizontalAlignment.Center;
            face.VerticalAlignment = VerticalAlignment.Center;
            var ring = new FocusRing(new Border { Width = 72, Height = 56, Background = KTheme.Tint(0.1), Child = face }, 16, 1.05, 3);
            ring.Tap(() => { SetFocus(index); Press(index); });
            _rings.Add(ring);
            pad.Children.Add(ring.Pad(6, 6, 6, 6));
        }
        _root = new Border
        {
            CornerRadius = new CornerRadius(28), Width = 340, Padding = new Thickness(26, 24), Margin = new Thickness(32),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(KTheme.Substrate), BorderBrush = KTheme.Rim, BorderThickness = new Thickness(1), BoxShadow = KTheme.SheetShadow,
            Child = UI.VStack(16, _title, _note, _dots, pad),
        };
        View = _root;
        _title.Text = choosing ? "Choose a PIN" : "Enter the PIN";
        _note.Text = choosing ? "Four digits. It turns kid mode off again." : "Kid mode is on.";
        ShowDots();
        SetFocus(_focus);
    }

    public void Activate()
    {
        _app.Pad.Push("pin", Handle);
        _app.Window.KeyCapture = Type;
    }

    public void Deactivate()
    {
        _app.Pad.Pop("pin");
        _app.Window.KeyCapture = null;
    }

    public void Refresh() { }

    /// Digits and Backspace from the keyboard; the rest moves around the pad as a controller does.
    private bool Type(Key key)
    {
        if (key is >= Key.D0 and <= Key.D9) { Add((char)('0' + (key - Key.D0))); return true; }
        if (key is >= Key.NumPad0 and <= Key.NumPad9) { Add((char)('0' + (key - Key.NumPad0))); return true; }
        if (key == Key.Back) { Delete(); return true; }
        return false;
    }

    private void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.left: if (_focus % 3 > 0) SetFocus(_focus - 1); break;
            case PadCommand.right: if (_focus % 3 < 2) SetFocus(_focus + 1); break;
            case PadCommand.up: if (_focus >= 3) SetFocus(_focus - 3); break;
            case PadCommand.down: if (_focus < Keys.Length - 3) SetFocus(_focus + 3); break;
            case PadCommand.confirm: Press(_focus); break;
            case PadCommand.secondary: Delete(); break;
            case PadCommand.back: _app.Window.CloseSheet(); break;
        }
    }

    private void Press(int index)
    {
        if (Keys[index] == "cancel") _app.Window.CloseSheet();
        else if (Keys[index] == "delete") Delete();
        else Add(Keys[index][0]);
    }

    private void Delete()
    {
        if (_typed.Length > 0) _typed = _typed[..^1];
        ShowDots();
    }

    private void Add(char digit)
    {
        if (!_choosing && DateTime.UtcNow < s_waitUntil)
        {
            _note.Text = $"Too many wrong tries. Wait {Math.Ceiling((s_waitUntil - DateTime.UtcNow).TotalSeconds):0} seconds.";
            return;
        }
        _typed += digit;
        ShowDots();
        if (_typed.Length < Length) return;
        var pin = _typed;
        _typed = "";
        ShowDots();
        if (!_choosing)
        {
            if (KidMode.Matches(_app.Settings, pin)) { s_wrong = 0; _done(pin); return; }
            if (++s_wrong % 5 == 0) s_waitUntil = DateTime.UtcNow.AddSeconds(30);
            _note.Text = s_wrong % 5 == 0 ? "Too many wrong tries. Wait 30 seconds." : "That isn't the PIN. Try again.";
        }
        else if (_first == null)
        {
            _first = pin;
            _title.Text = "Enter it again";
            _note.Text = "The same four digits.";
        }
        else if (_first == pin) _done(pin);
        else
        {
            _first = null;
            _title.Text = "Choose a PIN";
            _note.Text = "Those didn't match. Start again.";
        }
    }

    private void ShowDots()
    {
        _dots.Children.Clear();
        for (var i = 0; i < Length; i++)
            _dots.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = i < _typed.Length ? new SolidColorBrush(KTheme.V) : KTheme.Tint(0.2) });
    }

    private void SetFocus(int index)
    {
        _focus = index;
        for (var i = 0; i < _rings.Count; i++) _rings[i].Focused = i == index;
    }
}
