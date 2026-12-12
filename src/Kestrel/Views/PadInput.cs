using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Kestrel.Controller;
using Kestrel.Design;

namespace Kestrel.Views;

/// Makes the interface as large as a screen seen from the sofa needs (TV mode): everything inside is laid out for about
/// 1280 x 720 and enlarged to fill the window. Off, it changes nothing.
public sealed class TvScale : LayoutTransformControl
{
    /// Set from Settings › Display › TV mode.
    public static bool On { get; private set; }
    private static event Action? Switched;

    public static void Set(bool on) { On = on; Switched?.Invoke(); }

    private TopLevel? _top;

    public TvScale(Control child) => Child = child;

    /// How much larger things are drawn in `top`.
    public static double For(TopLevel? top) => !On || top == null ? 1
        : Math.Clamp(Math.Min(top.ClientSize.Width / 1280, top.ClientSize.Height / 720), 1, 3);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top != null) _top.SizeChanged += OnSize;
        Switched += Update;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_top != null) _top.SizeChanged -= OnSize;
        Switched -= Update;
        _top = null;
    }

    private void OnSize(object? sender, SizeChangedEventArgs e) => Update();

    private void Update()
    {
        var scale = For(_top);
        if (scale == ((LayoutTransform as ScaleTransform)?.ScaleX ?? 1)) return;
        LayoutTransform = scale == 1 ? null : new ScaleTransform(scale, scale);
    }

    /// A dialog's content at the size of the window it belongs to.
    public static Control Dialog(Control content, Window owner)
    {
        var scale = For(owner);
        return scale == 1 ? content : new LayoutTransformControl { Child = content, LayoutTransform = new ScaleTransform(scale, scale) };
    }
}

/// Moves a controller's focus around a page that was made for the mouse: every text box, button, switch, list and
/// clickable part of `root` can be reached with the d-pad, the nearest one in that direction first.
public sealed class PadWalk
{
    private readonly Func<Control?> _root;
    private readonly Border _ring = new() { BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(14), IsHitTestVisible = false };
    /// Keeps the ring on its control while the page scrolls, grows or pops in.
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private Control? _current;
    private Point? _last;

    public PadWalk(Func<Control?> root)
    {
        _root = root;
        _follow.Tick += (_, _) => Place();
    }

    /// The ring over its control, in the layer above the page. Hidden while the control is gone (its page was built again).
    private void Place()
    {
        if (_current is not { } control || _ring.Parent is not Canvas layer) { _follow.Stop(); return; }
        const double out_ = 4;
        if (!control.IsEffectivelyVisible || control.TranslatePoint(default, layer) is not Point a
            || control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), layer) is not Point b)
        {
            _ring.IsVisible = false;
            return;
        }
        _ring.IsVisible = true;
        Canvas.SetLeft(_ring, a.X - out_);
        Canvas.SetTop(_ring, a.Y - out_);
        _ring.Width = Math.Max(0, b.X - a.X + out_ * 2);
        _ring.Height = Math.Max(0, b.Y - a.Y + out_ * 2);
    }

    public void Clear()
    {
        _follow.Stop();
        (_ring.Parent as Panel)?.Children.Remove(_ring);
        _current = null;
    }

    /// Puts the ring on the first control, once the page has been laid out (only with a controller in hand).
    public void Start(Control? first = null)
    {
        if (!ControllerManager.UsingPad) return;
        Dispatcher.UIThread.Post(() => { if (_root()?.IsAttachedToVisualTree() == true) Focus(first ?? Current()); }, DispatcherPriority.Background);
    }

    /// True when the command did something here; false for Back, and for a direction with nothing further that way.
    public bool Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.up: return Move(0, -1);
            case PadCommand.down: return Move(0, 1);
            case PadCommand.left: return Move(-1, 0);
            case PadCommand.right: return Move(1, 0);
            case PadCommand.confirm:
                if (Current() is not Control control) return false;
                Focus(control);
                Press(control);
                return true;
            default: return false;
        }
    }

    private static bool Usable(Control control) => control.TemplatedParent == null && control.IsEffectivelyVisible && control.IsEffectivelyEnabled
        && control.Bounds is { Width: > 2, Height: > 2 } && (control is TextBox or Button or ComboBox || UI.TapAction(control) != null);

    private List<(Control control, Rect at)> Find()
    {
        var found = new List<(Control, Rect)>();
        if (_root() is not Control root) return found;
        foreach (var control in root.GetVisualDescendants().OfType<Control>().Where(Usable))
            if (control.TranslatePoint(default, root) is Point at) found.Add((control, new Rect(at, control.Bounds.Size)));
        return found;
    }

    /// The focused control; after the page was built again, whatever is now nearest to where it was.
    private Control? Current()
    {
        var all = Find();
        if (_current != null && all.Any(a => a.control == _current)) return _current;
        if (all.Count == 0) return null;
        if (_last is not Point last) return all.OrderBy(a => Math.Round(a.at.Center.Y / 12)).ThenBy(a => a.at.X).First().control;
        return all.MinBy(a => { var d = a.at.Center - last; return d.X * d.X + d.Y * d.Y; }).control;
    }

    private bool Move(int dx, int dy)
    {
        if (Current() is not Control from) return false;
        // The first press only shows where the focus is.
        if (_current == null && _last == null) { Focus(from); return true; }
        var all = Find();
        var start = all.First(a => a.control == from).at;
        Control? best = null;
        var least = double.MaxValue;
        foreach (var (control, at) in all)
        {
            if (control == from) continue;
            // How far its middle is in that direction, and how far it is off to the side.
            var along = dx != 0 ? (at.Center.X - start.Center.X) * dx : (at.Center.Y - start.Center.Y) * dy;
            if (along < 4) continue;
            var aside = dx != 0 ? Gap(start.Top, start.Bottom, at.Top, at.Bottom) : Gap(start.Left, start.Right, at.Left, at.Right);
            if (dx != 0 && aside > 0) continue;
            var score = along + aside * 2 + (dy != 0 ? Math.Abs(at.Center.X - start.Center.X) * 0.1 : 0);
            if (score < least) { least = score; best = control; }
        }
        Focus(best ?? from);
        return best != null;
    }

    private static double Gap(double a0, double a1, double b0, double b1) => Math.Max(0, Math.Max(b0 - a1, a0 - b1));

    private void Focus(Control? control)
    {
        Clear();
        if (control == null || _root() is not Control root) return;
        _current = control;
        if (control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root) is Point centre) _last = centre;
        control.BringIntoView();
        if (OverlayLayer.GetOverlayLayer(control) is not { } layer) return;
        _ring.BorderBrush = KTheme.Brand;
        layer.Children.Add(_ring);
        Place();
        _follow.Start();
    }

    private static void Press(Control control)
    {
        switch (control)
        {
            case TextBox box:
                box.Focus();
                // When it already had the keyboard focus, that doesn't come again.
                PadKeyboard.Open(box);
                break;
            case ToggleButton toggle: toggle.IsChecked = toggle.IsChecked != true; break;
            case Button button: button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
            case ComboBox combo: _ = ChooseAsync(combo); break;
            default: UI.TapAction(control)?.Invoke(); break;
        }
    }

    private static async System.Threading.Tasks.Task ChooseAsync(ComboBox combo)
    {
        if (TopLevel.GetTopLevel(combo) is not Window window) return;
        var choices = combo.Items.Select(i => (i as ContentControl)?.Content?.ToString() ?? i?.ToString() ?? "").ToList();
        var picked = await PadList.ChooseAsync(window, "Choose", choices, combo.SelectedIndex);
        if (picked >= 0) combo.SelectedIndex = picked;
    }
}

/// The on-screen keyboard: opens by itself when a text box is chosen with a controller, whichever page or game it's in,
/// and types into that box. The box's own window stays in front, so a real keyboard goes on working too.
public sealed class PadKeyboard : Window
{
    private static PadKeyboard? s_open;
    private static DateTime s_closed, s_dialogClosed;
    private static TextBox? s_last;

    /// A dialog closed: its window puts the focus back where it was, which isn't the player choosing that box again.
    public static void DialogClosed() => s_dialogClosed = DateTime.UtcNow;

    /// Watches every text box in the app.
    public static void Install()
    {
        InputElement.GotFocusEvent.AddClassHandler<TextBox>((box, _) =>
        {
            // A page that puts the focus back in its search box as the keyboard closes doesn't open it again.
            var now = DateTime.UtcNow;
            if (!ControllerManager.UsingPad || (now - s_closed).TotalMilliseconds < 450) return;
            if (box == s_last && (now - s_dialogClosed).TotalMilliseconds < 450) return;
            Open(box);
        });
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>((_, _) => { ControllerManager.UsingPad = false; s_open?.Finish(enter: false); }, RoutingStrategies.Tunnel);
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>((_, _) => ControllerManager.UsingPad = false, RoutingStrategies.Tunnel);
    }

    public static void Open(TextBox box)
    {
        if (!ControllerManager.UsingPad || box.IsReadOnly || TopLevel.GetTopLevel(box) is not Window owner) return;
        // The page was built again around its text: typing carries on in the new box.
        if (s_open != null) { s_open.Take(box); return; }
        s_last = box;
        s_open = new PadKeyboard(box, owner);
        s_open.Show(owner);
    }

    private static readonly string[] Letters = { "1234567890", "qwertyuiop", "asdfghjkl:", "zxcvbnm,.-" };
    private static readonly string[] Symbols = { "1234567890", "@#$%&*()+=", "!?'\"/\\_;<>", "[]{}|~^`€£" };

    private sealed record Cell(int Row, int Column, int Span, Func<string> Label, Action Press);

    private TextBox _box;
    private readonly Window _ownerWindow;
    private readonly TextBlock _text = KTheme.Mono("", 18);
    private readonly Grid _keys = new() { RowDefinitions = new RowDefinitions("*,*,*,*,*"), Height = 260 };
    private readonly List<(Cell cell, Border face, TextBlock label)> _cells = new();
    private int _at = 10;
    private bool _shift, _symbols, _done;

    private PadKeyboard(TextBox box, Window owner)
    {
        _box = box;
        _ownerWindow = owner;
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = new SolidColorBrush(KTheme.Substrate);
        for (var i = 0; i < 10; i++) _keys.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        for (var row = 0; row < 4; row++)
            for (var column = 0; column < 10; column++)
            {
                int r = row, c = column;
                string Face()
                {
                    var key = (_symbols ? Symbols : Letters)[r][c].ToString();
                    return _shift ? key.ToUpperInvariant() : key;
                }
                AddKey(new Cell(r, c, 1, Face, () => { Put(Face()); if (_shift) { _shift = false; ShowKeys(); } }));
            }
        var lines = box.AcceptsReturn;
        AddKey(new Cell(4, 0, 2, () => _shift ? "SHIFT" : "Shift", () => { _shift = !_shift; ShowKeys(); }));
        AddKey(new Cell(4, 2, lines ? 1 : 2, () => _symbols ? "abc" : "#+=", () => { _symbols = !_symbols; ShowKeys(); }));
        AddKey(new Cell(4, lines ? 3 : 4, 2, () => "Space", () => Put(" ")));
        if (lines) AddKey(new Cell(4, 5, 2, () => "New line", () => Put(Environment.NewLine)));
        AddKey(new Cell(4, lines ? 7 : 6, lines ? 1 : 2, () => "Del", Delete));
        AddKey(new Cell(4, 8, 2, () => "Done", () => Finish(enter: true)));

        _text.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        _text.TextWrapping = TextWrapping.NoWrap;
        _text.VerticalAlignment = VerticalAlignment.Center;
        var content = new Border
        {
            Width = 720, Padding = new Thickness(16), BorderBrush = KTheme.Rim, BorderThickness = new Thickness(1),
            Child = UI.VStack(12,
                new Border { Height = 44, Padding = new Thickness(14, 0), CornerRadius = new CornerRadius(12), Background = KTheme.Tint(0.08), Child = _text },
                _keys,
                Hints((PadAction.confirm, "Type"), (PadAction.secondary, "Delete"), (PadAction.favorite, "Space"), (PadAction.back, "Close"), (PadAction.menu, "Done"))
                    .With(h => h.HorizontalAlignment = HorizontalAlignment.Center)),
        };
        Content = TvScale.Dialog(content, owner);
        ShowKeys();
        _box.PropertyChanged += OnBox;
        ShowText();
        ControllerManager.Current?.Push("keyboard", Handle, capturesMenu: true, modal: true);
        // Along the bottom of the window it types into, or of the screen for a small dialog.
        Opened += (_, _) =>
        {
            if (Screens.ScreenFromWindow(owner) is not { } screen) return;
            var bounds = screen.Bounds;
            var size = PixelSize.FromSize(ClientSize, RenderScaling);
            var corner = owner.PointToScreen(new Point(owner.ClientSize.Width / 2, owner.ClientSize.Height));
            var bottom = owner.ClientSize.Height < 600 ? bounds.Bottom : Math.Min(corner.Y, bounds.Bottom);
            Position = new PixelPoint(Math.Clamp(corner.X - size.Width / 2, bounds.X, Math.Max(bounds.X, bounds.Right - size.Width)),
                Math.Max(bounds.Y, bottom - size.Height - 24));
        };
        Closed += (_, _) =>
        {
            _done = true;
            _box.PropertyChanged -= OnBox;
            ControllerManager.Current?.Pop("keyboard");
            s_closed = DateTime.UtcNow;
            if (s_open == this) s_open = null;
        };
    }

    /// What each button does, with the badge of the controller in hand.
    public static StackPanel Hints(params (PadAction action, string label)[] hints)
    {
        var kind = ControllerManager.Current?.Kind ?? PadKind.generic;
        var row = UI.HStack(14);
        foreach (var (action, label) in hints)
            if (kind.Has(action))
                row.Children.Add(UI.HStack(6, PadGlyphs.Badge(kind, action), KTheme.Body(label, 12, FontWeight.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center)));
        return row;
    }

    private void Take(TextBox box)
    {
        if (box == _box) return;
        _box.PropertyChanged -= OnBox;
        _box = s_last = box;
        _box.PropertyChanged += OnBox;
        ShowText();
    }

    private void OnBox(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBox.TextProperty || e.Property == TextBox.CaretIndexProperty) ShowText();
    }

    private void AddKey(Cell cell)
    {
        var label = KTheme.Display("", cell.Row < 4 ? 19 : 14, FontWeight.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        var face = new Border { Child = label, CornerRadius = new CornerRadius(10), Margin = new Thickness(3), BorderBrush = KTheme.Brand };
        Grid.SetRow(face, cell.Row);
        Grid.SetColumn(face, cell.Column);
        Grid.SetColumnSpan(face, cell.Span);
        _keys.Children.Add(face);
        _cells.Add((cell, face, label));
    }

    private void ShowKeys()
    {
        for (var i = 0; i < _cells.Count; i++)
        {
            var (cell, face, label) = _cells[i];
            label.Text = cell.Label();
            face.Background = KTheme.Tint(i == _at ? 0.24 : cell.Row == 4 ? 0.14 : 0.08);
            face.BorderThickness = new Thickness(i == _at ? 3 : 0);
        }
    }

    private void ShowText()
    {
        var text = _box.Text ?? "";
        if (_box.PasswordChar != '\0') text = new string(_box.PasswordChar, text.Length);
        var caret = Math.Clamp(_box.CaretIndex, 0, text.Length);
        _text.Text = (text[..caret] + "|" + text[caret..]).ReplaceLineEndings(" / ");
    }

    private void Put(string text)
    {
        _box.SelectedText = text;
        ShowText();
    }

    private void Delete()
    {
        if (_box.SelectionStart == _box.SelectionEnd)
        {
            var caret = Math.Clamp(_box.CaretIndex, 0, (_box.Text ?? "").Length);
            if (caret == 0) return;
            _box.SelectionStart = caret - 1;
            _box.SelectionEnd = caret;
        }
        _box.SelectedText = "";
        ShowText();
    }

    private void MoveCaret(int step)
    {
        var caret = Math.Clamp(_box.CaretIndex + step, 0, (_box.Text ?? "").Length);
        _box.CaretIndex = caret;
        _box.SelectionStart = _box.SelectionEnd = caret;
        ShowText();
    }

    private void Handle(PadCommand command)
    {
        var (cell, _, _) = _cells[_at];
        switch (command)
        {
            case PadCommand.left: Step(cell.Row, cell.Column - 1); break;
            case PadCommand.right: Step(cell.Row, cell.Column + cell.Span); break;
            case PadCommand.up: Step(cell.Row - 1, cell.Column); break;
            case PadCommand.down: Step(cell.Row + 1, cell.Column); break;
            case PadCommand.confirm: cell.Press(); break;
            case PadCommand.secondary: Delete(); break;
            case PadCommand.favorite: Put(" "); break;
            case PadCommand.previousTab: MoveCaret(-1); break;
            case PadCommand.nextTab: MoveCaret(1); break;
            case PadCommand.menu: Finish(enter: true); break;
            case PadCommand.back: Finish(enter: false); break;
        }
    }

    /// The key at a place on the board; past an edge it comes round to the other side.
    private void Step(int row, int column)
    {
        row = (row + 5) % 5;
        column = (column + 10) % 10;
        var found = _cells.FindIndex(c => c.cell.Row == row && column >= c.cell.Column && column < c.cell.Column + c.cell.Span);
        if (found < 0) return;
        _at = found;
        ShowKeys();
    }

    /// Closes the keyboard. Done also presses Enter in the box, for the ones that search or sign in on it; a form's box
    /// (Tag "field") has its own buttons for that.
    private void Finish(bool enter)
    {
        if (_done) return;
        _done = true;
        var box = _box;
        Close();
        if (enter && !box.AcceptsReturn && box.Tag as string != "field" && box.IsAttachedToVisualTree())
        {
            var pad = ControllerManager.UsingPad;
            box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = box });
            ControllerManager.UsingPad = pad;
        }
        // Leaving the box is what saves it on most pages.
        if (!box.IsFocused) return;
        // To the window itself, so it has nothing else to give the focus back to later.
        _ownerWindow.Focusable = true;
        if (!_ownerWindow.Focus()) _ownerWindow.FocusManager?.ClearFocus();
    }
}
