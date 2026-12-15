using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Kestrel.Controller;
using Kestrel.Design;
using Kestrel.Emulation;
using Kestrel.Models;

namespace Kestrel.Views;

/// The saves timeline (iOS RewindTimelineView, "Saves" in the pause menu): every automatic and manual save of this game
/// in time order, ending at "Now". Move left to go back, then play from that moment, or test it while keeping your
/// place (the present is saved first, so it stays on the timeline to come back to).
public sealed class SaveTimelineView
{
    private sealed record Moment(SaveSlot? Slot, DateTime Date)
    {
        public Bitmap? Small, Large;
        public bool Loaded;
        public bool IsManual => Slot?.Kind == "manual";
        public bool IsNow => Slot == null;
    }

    private readonly AppSettings _settings;
    private readonly Func<SaveSlot?, Task> _play;
    private readonly Func<SaveSlot, Task> _test;
    private readonly Action _back;
    /// Oldest first; the last one is the present.
    private readonly List<Moment> _moments;
    private readonly Image _large = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _date = KTheme.Mono("", 17, FontWeight.SemiBold);
    private readonly TextBlock _interval = KTheme.Display("", 14, FontWeight.SemiBold);
    private readonly TextBlock _playLabel = KTheme.Display("", 14, FontWeight.SemiBold);
    private readonly Border _testButton;
    private readonly Slider _scrub = new() { Minimum = 0, MaxWidth = 420, Margin = new Thickness(24, 4), IsSnapToTickEnabled = true, TickFrequency = 1 };
    private readonly Strip _strip;
    private readonly double _aspect;
    private int _index;
    private bool _busy, _syncing;

    public Control View { get; }

    /// `play` jumps to a save and carries on (null: Now, just resume); `test` saves the present first, then jumps; `back` returns to the menu.
    public SaveTimelineView(Game game, AppSettings settings, Bitmap? now, double aspect, Func<SaveSlot?, Task> play, Func<SaveSlot, Task> test, Action back)
    {
        _settings = settings;
        _play = play;
        _test = test;
        _back = back;
        _aspect = aspect > 0.2 ? aspect : 4.0 / 3;
        _moments = SaveStateStore.Timeline(game.Id).OrderBy(s => s.Date).ThenBy(s => s.Id, StringComparer.Ordinal)
            .Select(slot => new Moment(slot, slot.Date)).ToList();
        _moments.Add(new Moment(null, DateTime.UtcNow) { Small = now, Large = now, Loaded = true });
        _index = _moments.Count - 1;

        // Top: the automatic save interval (as the iPhone's menu pill; a click steps through the choices) and the date.
        var pill = new Border
        {
            Padding = new Thickness(14, 0), Height = 38, CornerRadius = new CornerRadius(19), Background = KTheme.Tint(0.1),
            BorderBrush = KTheme.Tint(0.16), BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand),
            Child = UI.HStack(6, KTheme.Icon(Icons.History, 14), _interval).With(s => { s.VerticalAlignment = VerticalAlignment.Center; foreach (var c in s.Children) c.VerticalAlignment = VerticalAlignment.Center; }),
        }.Tap(NextInterval);
        ShowInterval();
        var top = new DockPanel { Margin = new Thickness(20, 0) };
        DockPanel.SetDock(pill, Dock.Left);
        top.Children.Add(pill);
        _date.HorizontalAlignment = HorizontalAlignment.Right;
        _date.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_date);

        _strip = new Strip(this) { Height = 150, Margin = new Thickness(0, 6) };
        _scrub.Maximum = Math.Max(0, _moments.Count - 1);
        _scrub.IsVisible = _moments.Count > 1;
        _scrub.HorizontalAlignment = HorizontalAlignment.Stretch;
        _scrub.ValueChanged += (_, e) => { if (!_syncing) Select((int)Math.Round(e.NewValue)); };

        Border Choice(Control label, string glyph, bool main, Action action) => new Border
        {
            Child = UI.HStack(8, KTheme.Mono(glyph, 11, FontWeight.Bold).With(t => { t.Width = 22; t.TextAlignment = TextAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }), label)
                .With(s => s.VerticalAlignment = VerticalAlignment.Center),
            Padding = new Thickness(12, 0), Height = 40, CornerRadius = new CornerRadius(20), Cursor = new Cursor(StandardCursorType.Hand),
            Background = main ? KTheme.PrimaryAction : KTheme.Tint(0.14),
        }.Tap(action);
        _testButton = Choice(KTheme.Display("Test", 14, FontWeight.SemiBold), "X", false, Test);
        var legend = UI.HStack(6, new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(ManualGreen) },
            KTheme.Body("Manual saves", 12, opacity: 0.75)).With(s => { s.VerticalAlignment = VerticalAlignment.Center; foreach (var c in s.Children) c.VerticalAlignment = VerticalAlignment.Center; });
        var actions = UI.HStack(12, Choice(_playLabel, "A", true, Play), _testButton, Choice(KTheme.Display("Back", 14, FontWeight.SemiBold), "B", false, _back), legend);
        actions.HorizontalAlignment = HorizontalAlignment.Center;
        var connected = ControllerManager.Current?.IsConnected == true;
        var hint = KTheme.Body(connected ? "Left and right move · L and R jump 5 saves · A plays from there · X tests it and keeps your place · B goes back"
            : "Left and right arrows move · Enter plays from there · T tests it and keeps your place · Esc goes back", 12, opacity: 0.6);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(16, 10, 16, 0);

        var picture = new Border
        {
            CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(24, 14), Opacity = 0.9, Child = _large,
        };
        var layout = new DockPanel { Margin = new Thickness(0, 18) };
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        var bottom = UI.VStack(4, _strip, _scrub, actions, hint);
        DockPanel.SetDock(bottom, Dock.Bottom);
        layout.Children.Add(bottom);
        layout.Children.Add(picture);
        View = new Border { Background = new SolidColorBrush(KTheme.Graphite), Child = layout, ClipToBounds = true };
        Show();
    }

    private static readonly Color ManualGreen = Color.FromRgb(0x34, 0xC7, 0x59);

    private void ShowInterval() => _interval.Text = "Auto save · " + AppSettings.AutoSaveLabel(_settings.AutoSaveSeconds);

    private void NextInterval()
    {
        var choices = AppSettings.AutoSaveChoices;
        _settings.AutoSaveSeconds = choices[(Array.IndexOf(choices, _settings.AutoSaveSeconds) + 1) % choices.Length];
        _settings.Save();
        ShowInterval();
    }

    /// A save's picture: small for the strip, larger for the chosen one. Read when first shown.
    private static void Load(Moment moment)
    {
        if (moment.Loaded || moment.Slot is not { } slot) return;
        moment.Loaded = true;
        try
        {
            if (!File.Exists(slot.ThumbnailPath)) return;
            using (var file = File.OpenRead(slot.ThumbnailPath)) moment.Small = Bitmap.DecodeToWidth(file, 240);
            using (var file = File.OpenRead(slot.ThumbnailPath)) moment.Large = new Bitmap(file);
        }
        catch (Exception error) { Log.Write("saves timeline: " + error.Message); }
    }

    private void Show()
    {
        var moment = _moments[_index];
        Load(moment);
        _large.Source = moment.Large;
        var local = moment.Date.ToLocalTime();
        _date.Text = $"{local:MM/dd/yy}  |  {local:HH:mm:ss}";
        _playLabel.Text = moment.IsNow ? "Resume" : "Play";
        _testButton.Opacity = moment.IsNow ? 0.4 : 1;
        _syncing = true;
        _scrub.Value = _index;
        _syncing = false;
        _strip.InvalidateVisual();
    }

    private void Select(int index)
    {
        index = Math.Clamp(index, 0, _moments.Count - 1);
        if (index == _index || _busy) return;
        _index = index;
        Show();
    }

    public void Handle(PadCommand command)
    {
        switch (command)
        {
            case PadCommand.left: Select(_index - 1); break;
            case PadCommand.right: Select(_index + 1); break;
            case PadCommand.previousTab: Select(_index - 5); break;
            case PadCommand.nextTab: Select(_index + 5); break;
            case PadCommand.confirm: Play(); break;
            case PadCommand.secondary: Test(); break;
            case PadCommand.back or PadCommand.menu: if (!_busy) _back(); break;
        }
    }

    /// Jumps to the chosen moment and carries on from there ("Now" just resumes).
    private async void Play()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            await _play(_moments[_index].Slot);
        }
        finally { _busy = false; }
    }

    /// Jumps to the chosen moment, but first saves where you are.
    public async void Test()
    {
        if (_busy || _moments[_index].Slot is not { } slot) return;
        _busy = true;
        try { await _test(slot); }
        finally { _busy = false; }
    }

    /// The saves side by side, the chosen one in the middle; only what shows is drawn.
    private sealed class Strip : Control
    {
        private const double Gap = 14;
        private readonly SaveTimelineView _owner;

        public Strip(SaveTimelineView owner)
        {
            _owner = owner;
            ClipToBounds = true;
            Cursor = new Cursor(StandardCursorType.Hand);
        }

        /// Cards 156 wide, tall pictures (DS and 3DS) at most 100 high, as the iPhone's thumbnail size.
        private Size Card
        {
            get
            {
                var height = 156 / _owner._aspect;
                return height <= 100 ? new Size(156, height) : new Size(100 * _owner._aspect, 100);
            }
        }

        private static FormattedText Label(string text, IBrush brush, bool display) => new(text, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, display ? new Typeface(KTheme.DisplayFamily, weight: FontWeight.SemiBold) : new Typeface("Consolas"), display ? 13 : 12, brush);

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            var card = Card;
            double step = card.Width + Gap, middle = Bounds.Width / 2, top = 22;
            var reach = (int)(middle / step) + 1;
            var green = new SolidColorBrush(ManualGreen);
            for (var i = Math.Max(0, _owner._index - reach); i <= Math.Min(_owner._moments.Count - 1, _owner._index + reach); i++)
            {
                var moment = _owner._moments[i];
                Load(moment);
                var chosen = i == _owner._index;
                var box = new Rect(middle - card.Width / 2 + (i - _owner._index) * step, top, card.Width, card.Height);
                if (chosen)
                {
                    // The marker over the chosen card.
                    var tip = new StreamGeometry();
                    using (var g = tip.Open())
                    {
                        g.BeginFigure(new Point(box.Center.X - 8, 4), true);
                        g.LineTo(new Point(box.Center.X + 8, 4));
                        g.LineTo(new Point(box.Center.X, 16));
                        g.EndFigure(true);
                    }
                    context.DrawGeometry(new SolidColorBrush(KTheme.V), null, tip);
                }
                using (context.PushClip(new RoundedRect(box, 14)))
                {
                    context.FillRectangle(KTheme.Tint(0.08), box);
                    if (moment.Small is { } picture)
                        using (context.PushOpacity(chosen ? 1 : 0.7)) context.DrawImage(picture, box);
                }
                if (chosen) context.DrawRectangle(null, new Pen(KTheme.Brand, 3), box, 14, 14);
                if (moment.IsManual)
                {
                    var dot = new Point(box.Left + 15, box.Top + 15);
                    context.DrawEllipse(green, new Pen(Brushes.White, 2), dot, 8, 8);
                }
                var text = moment.IsNow ? Label("Now", Brushes.White, display: true)
                    : Label(moment.Date.ToLocalTime().ToString("HH:mm:ss"), moment.IsManual ? green : Brushes.White, display: false);
                using (context.PushOpacity(chosen ? 1 : 0.7))
                    context.DrawText(text, new Point(box.Center.X - text.Width / 2, box.Bottom + 6));
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            e.Handled = true;
            var by = (int)Math.Round((e.GetPosition(this).X - Bounds.Width / 2) / (Card.Width + Gap));
            if (by == 0) _owner.Play();
            else _owner.Select(_owner._index + by);
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            e.Handled = true;
            if (e.Delta.Y != 0) _owner.Select(_owner._index + (e.Delta.Y > 0 ? -1 : 1));
        }
    }
}
