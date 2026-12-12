using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The rewind timeline (iOS QuickRewindView): the chosen moment large, a filmstrip of the last minute or so under it and
/// a time ruler to sweep across. Opened from the pause menu; the pictures fill in from the newest back.
public sealed class RewindTimelineView
{
    private sealed record Moment(long Frame, double Back) { public Bitmap? Picture; }

    private readonly EmulatorSession _session;
    private readonly Func<bool, byte[]?, double, Task> _closed;
    /// Oldest first; the last one is the present.
    private readonly List<Moment> _moments;
    private readonly Image _large = new() { Stretch = Stretch.Fill };
    private readonly TextBlock _waiting = KTheme.Body("Getting this moment…", 15, opacity: 0.7);
    private readonly TextBlock _time = KTheme.Mono("", 18, FontWeight.Bold);
    private readonly TextBlock _playLabel = KTheme.Display("", 15, FontWeight.SemiBold);
    private readonly Strip _strip;
    private readonly Ruler _ruler;
    private int _index;
    private bool _leaving;

    public Control View { get; }

    /// `closed` gets whether the game went back, its state from before (for Undo load) and the seconds.
    public static async Task<RewindTimelineView?> OpenAsync(EmulatorSession session, double aspect, Bitmap? now, Func<bool, byte[]?, double, Task> closed)
    {
        var moments = await session.OpenTimelineAsync();
        return moments == null ? null : new RewindTimelineView(session, moments, aspect, now, closed);
    }

    private RewindTimelineView(EmulatorSession session, List<(long Frame, double Back)> moments, double aspect, Bitmap? now, Func<bool, byte[]?, double, Task> closed)
    {
        _session = session;
        _closed = closed;
        _moments = moments.Select(m => new Moment(m.Frame, m.Back)).Reverse().ToList();
        _moments.Add(new Moment(long.MaxValue, 0) { Picture = now });
        _index = _moments.Count - 1;
        aspect = aspect > 0.2 ? aspect : 4.0 / 3;

        _time.Foreground = new SolidColorBrush(KTheme.V);
        var heading = UI.HStack(10, KTheme.Icon(Icons.Rewind, 18, new SolidColorBrush(KTheme.V)), KTheme.Display("Rewind", 22), _time);
        foreach (var child in heading.Children) child.VerticalAlignment = VerticalAlignment.Center;

        _waiting.HorizontalAlignment = HorizontalAlignment.Center;
        _waiting.VerticalAlignment = VerticalAlignment.Center;
        var picture = new UI.AspectBox
        {
            Aspect = aspect, Margin = new Thickness(0, 14),
            Child = new Border
            {
                CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = KTheme.Tint(0.06),
                BorderBrush = KTheme.Tint(0.18), BorderThickness = new Thickness(1),
                Child = new Panel { Children = { _waiting, _large } },
            },
        };

        _strip = new Strip(this, aspect) { Height = 104 };
        _ruler = new Ruler(this) { Height = 40, Margin = new Thickness(24, 4, 24, 0) };

        Border Choice(Control label, bool main, Action action)
        {
            var button = new Border
            {
                Child = label, Padding = new Thickness(22, 10), CornerRadius = new CornerRadius(20), Cursor = new Cursor(StandardCursorType.Hand),
                Background = main ? KTheme.PrimaryAction : KTheme.Tint(0.1),
            };
            button.Tap(action);
            return button;
        }
        var choices = UI.HStack(10, Choice(_playLabel, true, Play), Choice(KTheme.Display("Cancel", 15, FontWeight.SemiBold), false, Cancel));
        choices.HorizontalAlignment = HorizontalAlignment.Center;
        choices.Margin = new Thickness(0, 6, 0, 0);
        var connected = ControllerManager.Current?.IsConnected == true;
        var hint = KTheme.Body(connected ? "Left and right move · L and R jump 5 seconds · A plays from there · B cancels"
            : "Left and right arrows move · drag the line to sweep · Enter plays from there · Esc cancels", 12, opacity: 0.6);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(16, 10, 16, 0);

        var layout = new DockPanel { Margin = new Thickness(0, 18) };
        heading.Margin = new Thickness(24, 0);
        DockPanel.SetDock(heading, Dock.Top);
        layout.Children.Add(heading);
        var bottom = UI.VStack(0, _strip, _ruler, choices, hint);
        DockPanel.SetDock(bottom, Dock.Bottom);
        layout.Children.Add(bottom);
        layout.Children.Add(picture);
        // Solid: the game's own picture behind it changes while the moments are drawn.
        View = new Border { Background = new SolidColorBrush(KTheme.Graphite), Child = layout, ClipToBounds = true };
        Show();
        _ = FillAsync();
    }

    private async Task FillAsync()
    {
        try
        {
            while (!_leaving && await _session.NextTimelinePictureAsync() is { } got)
            {
                var index = _moments.FindIndex(m => m.Frame == got.Frame);
                if (index < 0) continue;
                _moments[index].Picture = ToBitmap(got);
                if (index == _index) Show();
                else _strip.InvalidateVisual();
            }
        }
        catch (Exception error) { Log.Write("rewind timeline: " + error.Message); }
    }

    private static unsafe Bitmap ToBitmap(EmulatorSession.RewindPicture picture)
    {
        var bitmap = new WriteableBitmap(new PixelSize(picture.Width, picture.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var buffer = bitmap.Lock();
        fixed (uint* pixels = picture.Pixels)
            for (var y = 0; y < picture.Height; y++)
                Buffer.MemoryCopy(pixels + y * picture.Width, (byte*)buffer.Address + y * buffer.RowBytes, buffer.RowBytes, picture.Width * 4);
        return bitmap;
    }

    private void Show()
    {
        var moment = _moments[_index];
        _large.Source = moment.Picture;
        _waiting.IsVisible = moment.Picture == null;
        _time.Text = moment.Back <= 0 ? "Now" : $"−{moment.Back:0.0} s";
        _playLabel.Text = moment.Back <= 0 ? "Resume" : "Play from here";
        _strip.InvalidateVisual();
        _ruler.InvalidateVisual();
    }

    private void Select(int index)
    {
        index = Math.Clamp(index, 0, _moments.Count - 1);
        if (index == _index || _leaving) return;
        _index = index;
        Show();
    }

    private int Nearest(double back)
    {
        var best = 0;
        for (var i = 1; i < _moments.Count; i++)
            if (Math.Abs(_moments[i].Back - back) < Math.Abs(_moments[best].Back - back)) best = i;
        return best;
    }

    public void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.left: Select(_index - 1); break;
            case PadCommand.right: Select(_index + 1); break;
            case PadCommand.previousTab: Select(Math.Min(_index - 1, Nearest(_moments[_index].Back + 5))); break;
            case PadCommand.nextTab: Select(Math.Max(_index + 1, Nearest(Math.Max(0, _moments[_index].Back - 5)))); break;
            case PadCommand.confirm: Play(); break;
            case PadCommand.back or PadCommand.menu: Cancel(); break;
        }
    }

    private void Play()
    {
        if (_moments[_index].Back <= 0) Cancel(resume: true);
        else Leave(_moments[_index]);
    }

    private void Cancel() => Cancel(resume: false);

    private void Cancel(bool resume) => Leave(null, resume);

    private async void Leave(Moment? moment, bool resume = false)
    {
        if (_leaving) return;
        _leaving = true;
        byte[]? before = null;
        try { before = await _session.CloseTimelineAsync(moment?.Frame); }
        catch (Exception error) { Log.Write("rewind timeline: " + error.Message); }
        // Seconds back: 0 is the present (play on), below 0 is back to the menu.
        await _closed(moment == null || before != null, before, moment?.Back ?? (resume ? 0 : -1));
    }

    /// The filmstrip: the chosen moment in the middle, its neighbours either side. Only what shows is drawn.
    private sealed class Strip : Control
    {
        private const double Gap = 8;
        private readonly RewindTimelineView _owner;
        private readonly double _aspect;

        public Strip(RewindTimelineView owner, double aspect)
        {
            _owner = owner;
            _aspect = aspect;
            ClipToBounds = true;
            Cursor = new Cursor(StandardCursorType.Hand);
        }

        private double CardWidth => (Bounds.Height - 12) * _aspect;

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            double width = CardWidth, height = Bounds.Height - 12, step = width + Gap, middle = Bounds.Width / 2;
            var reach = (int)(middle / step) + 1;
            for (var i = Math.Max(0, _owner._index - reach); i <= Math.Min(_owner._moments.Count - 1, _owner._index + reach); i++)
            {
                var chosen = i == _owner._index;
                var box = new Rect(middle - width / 2 + (i - _owner._index) * step, 6, width, height);
                using (context.PushClip(new RoundedRect(box, 8)))
                {
                    context.FillRectangle(KTheme.Tint(0.08), box);
                    if (_owner._moments[i].Picture is { } picture)
                        using (context.PushOpacity(chosen ? 1 : 0.6)) context.DrawImage(picture, box);
                }
                if (chosen) context.DrawRectangle(null, new Pen(KTheme.Brand, 3), box, 8, 8);
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            e.Handled = true;
            var by = (int)Math.Round((e.GetPosition(this).X - Bounds.Width / 2) / (CardWidth + Gap));
            if (by == 0) { if (e.ClickCount == 2) _owner.Play(); }
            else _owner.Select(_owner._index + by);
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            e.Handled = true;
            if (e.Delta.Y != 0) _owner.Select(_owner._index + (e.Delta.Y > 0 ? -1 : 1));
        }
    }

    /// The whole history as one line, to cross in a single drag.
    private sealed class Ruler : Control
    {
        private readonly RewindTimelineView _owner;

        public Ruler(RewindTimelineView owner)
        {
            _owner = owner;
            Cursor = new Cursor(StandardCursorType.Hand);
        }

        private double Span => Math.Max(0.1, _owner._moments[0].Back);

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            var at = Bounds.Width * (1 - _owner._moments[_owner._index].Back / Span);
            context.DrawRectangle(KTheme.Tint(0.2), null, new Rect(0, 11, Bounds.Width, 4), 2, 2);
            context.DrawRectangle(KTheme.Brand, null, new Rect(0, 11, at, 4), 2, 2);
            context.DrawEllipse(Brushes.White, null, new Point(at, 13), 7, 7);
            FormattedText Label(string text) => new(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Consolas"), 11, new SolidColorBrush(Color.FromArgb(178, 255, 255, 255)));
            context.DrawText(Label($"−{Span:0} s"), new Point(0, 24));
            var now = Label("Now");
            context.DrawText(now, new Point(Bounds.Width - now.Width, 24));
        }

        private void Sweep(PointerEventArgs e) =>
            _owner.Select(_owner.Nearest((1 - Math.Clamp(e.GetPosition(this).X / Math.Max(1, Bounds.Width), 0, 1)) * Span));

        protected override void OnPointerPressed(PointerPressedEventArgs e) { e.Handled = true; e.Pointer.Capture(this); Sweep(e); }
        protected override void OnPointerMoved(PointerEventArgs e) { if (e.Pointer.Captured == this) Sweep(e); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) => e.Pointer.Capture(null);
    }
}
