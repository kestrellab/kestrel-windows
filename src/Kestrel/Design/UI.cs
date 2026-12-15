namespace Kestrel.Design;

/// Small builders so the views read like their SwiftUI originals.
public static class UI
{
    public static StackPanel HStack(double spacing, params Control?[] children)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var child in children) if (child != null) stack.Children.Add(child);
        return stack;
    }

    public static StackPanel VStack(double spacing, params Control?[] children)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing };
        foreach (var child in children) if (child != null) stack.Children.Add(child);
        return stack;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Action> s_taps = new();

    /// What a click on this control does, when Tap gave it something (Views/PadInput.cs presses it for a controller).
    public static Action? TapAction(Control control) => s_taps.TryGetValue(control, out var action) ? action : null;

    /// A plain button: the control itself, clickable, with a hand cursor and a light press effect.
    public static T Tap<T>(this T control, Action action) where T : Control
    {
        s_taps.AddOrUpdate(control, action);
        // Narrator finds it as a button, named by its text (Access.Button).
        Access.Button(control);
        control.Cursor = new Cursor(StandardCursorType.Hand);
        if (control is Border { Background: null } border) border.Background = Brushes.Transparent;
        if (control is Panel { Background: null } panel) panel.Background = Brushes.Transparent;
        control.Tapped += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        control.PointerEntered += (_, _) => control.Opacity = 0.88;
        control.PointerExited += (_, _) => control.Opacity = 1;
        return control;
    }

    /// Opens a sheet or panel with a pop: it grows from 92% with a slight spring overshoot as it fades in. `from` sets
    /// where it grows from (the middle by default).
    public static void PopIn(Control view, double scale = 0.92, RelativePoint? from = null)
    {
        view.Transitions = null;
        // Windows' Animation effects off: it's simply there.
        if (Access.ReduceMotion)
        {
            view.RenderTransform = null;
            view.Opacity = 1;
            return;
        }
        view.RenderTransformOrigin = from ?? RelativePoint.Center;
        view.RenderTransform = TransformOperations.Parse($"scale({scale.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
        view.Opacity = 0;
        view.Transitions = new Transitions
        {
            new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = KTheme.PopDuration, Easing = KTheme.PopSpring },
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromSeconds(0.18), Easing = new CubicEaseOut() },
        };
        // Next frame, so the start values are drawn once and the transitions run from them.
        Dispatcher.UIThread.Post(() =>
        {
            view.RenderTransform = TransformOperations.Parse("scale(1)");
            view.Opacity = 1;
        }, DispatcherPriority.Render);
    }

    /// Closes with a quick shrink and fade, then runs `done` (which removes it).
    public static void PopOut(Control view, Action done, double scale = 0.95)
    {
        if (Access.ReduceMotion)
        {
            view.Transitions = null;
            view.Opacity = 0;
            Dispatcher.UIThread.Post(done);
            return;
        }
        view.Transitions = new Transitions
        {
            new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromSeconds(0.14), Easing = new CubicEaseIn() },
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromSeconds(0.14), Easing = new CubicEaseIn() },
        };
        view.RenderTransform = TransformOperations.Parse($"scale({scale.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
        view.Opacity = 0;
        DispatcherTimer.RunOnce(done, TimeSpan.FromSeconds(0.15));
    }

    /// Fades a backdrop in or out.
    public static void Fade(Control view, double to, double seconds = 0.22)
    {
        if (Access.ReduceMotion)
        {
            view.Transitions = null;
            view.Opacity = to;
            return;
        }
        view.Transitions = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromSeconds(seconds), Easing = new CubicEaseOut() } };
        view.Opacity = to;
    }

    public static T With<T>(this T control, Action<T> configure) where T : Control
    {
        configure(control);
        return control;
    }

    public static T Pad<T>(this T control, double left, double top, double right, double bottom) where T : Control
    {
        control.Margin = new Thickness(left, top, right, bottom);
        return control;
    }

    /// A circular icon button, as the iOS top bar's glass buttons (36 x 36, radius 18).
    public static Border GlassIconButton(string glyph, Action action, double size = 36, double iconSize = 15, string? name = null)
    {
        var card = KTheme.GlassCard(KTheme.Icon(glyph, iconSize), size / 2);
        card.Width = size;
        card.Height = size;
        // Narrator reads its tooltip when it has one, else what the icon means.
        return card.Tap(action).Button(name);
    }

    /// Fills the width it's given and is as tall as the aspect ratio (width over height) says.
    public sealed class AspectBox : Decorator
    {
        public double Aspect { get; set; } = 1;

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width;
            var height = width / Aspect;
            if (!double.IsInfinity(availableSize.Height) && height > availableSize.Height)
            {
                height = availableSize.Height;
                width = height * Aspect;
            }
            var size = new Size(width, height);
            Child?.Measure(size);
            return size;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var width = finalSize.Width;
            var height = width / Aspect;
            if (height > finalSize.Height)
            {
                height = finalSize.Height;
                width = height * Aspect;
            }
            Child?.Arrange(new Rect((finalSize.Width - width) / 2, (finalSize.Height - height) / 2, width, height));
            return finalSize;
        }
    }

    /// Fixed height; as wide as the aspect ratio says (the shelf's tiles).
    public sealed class HeightAspectBox : Decorator
    {
        public double Aspect { get; set; } = 1;
        public double TileHeight { get; set; } = 200;

        protected override Size MeasureOverride(Size availableSize)
        {
            var size = new Size(TileHeight * Aspect, TileHeight);
            Child?.Measure(size);
            return size;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Child?.Arrange(new Rect(finalSize));
            return finalSize;
        }
    }

    /// Animates a ScrollViewer to an offset with easeOut over `duration` (SwiftUI's withAnimation(.easeOut(duration: 0.2))).
    public static void ScrollTo(ScrollViewer scroll, Vector target, TimeSpan duration)
    {
        var start = scroll.Offset;
        var extent = scroll.Extent;
        var viewport = scroll.Viewport;
        target = new Vector(Math.Clamp(target.X, 0, Math.Max(0, extent.Width - viewport.Width)),
                            Math.Clamp(target.Y, 0, Math.Max(0, extent.Height - viewport.Height)));
        if (start == target) return;
        if (Access.ReduceMotion) { scroll.Offset = target; return; }
        var began = DateTime.UtcNow;
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, (DateTime.UtcNow - began).TotalSeconds / duration.TotalSeconds);
            var eased = 1 - Math.Pow(1 - t, 3);
            scroll.Offset = start + (target - start) * eased;
            if (t >= 1) timer.Stop();
        };
        timer.Start();
    }

    /// Scrolls so `item` sits in the middle of `scroll` (ScrollViewReader.scrollTo(anchor: .center)).
    public static void ScrollToCenter(ScrollViewer scroll, Control item, bool horizontal = false)
    {
        if (scroll.Content is not Visual content) return;
        var origin = item.TranslatePoint(new Point(0, 0), content);
        if (origin == null) return;
        var target = horizontal
            ? new Vector(origin.Value.X + item.Bounds.Width / 2 - scroll.Viewport.Width / 2, scroll.Offset.Y)
            : new Vector(scroll.Offset.X, origin.Value.Y + item.Bounds.Height / 2 - scroll.Viewport.Height / 2);
        ScrollTo(scroll, target, KTheme.ScrollDuration);
    }
}
