namespace Kestrel.Design;

/// iOS `focusRing`: the gradient ring and lift that mark the focused tile in controller mode. A brand-gradient border,
/// a U-blue glow (radius 22, y 8, 0.65) and a 1.07 lift, on SwiftUI's spring(response: 0.28, dampingFraction: 0.72).
public sealed class FocusRing : Grid
{
    private readonly Border _glow;
    private readonly Border _ring;
    private readonly Border _content;
    private readonly double _scale;
    private bool _focused;

    public FocusRing(Control content, double cornerRadius, double scale = 1.07, double lineWidth = 4, bool rim = false)
    {
        _scale = scale;
        _glow = new Border
        {
            CornerRadius = new CornerRadius(cornerRadius),
            Background = new SolidColorBrush(KTheme.Substrate),
            // SwiftUI's shadow radius is about half a CSS-style blur: 22 there spreads like 44 here. A tighter
            // second glow gives the bright edge the iPhone's has.
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 44, Color = KTheme.U.Opacity(0.65) },
                new[] { new BoxShadow { Blur = 14, Spread = 1, Color = KTheme.U.Opacity(0.45) } }),
            Opacity = 0,
            Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.28) } },
        };
        _content = new Border { CornerRadius = new CornerRadius(cornerRadius), ClipToBounds = true, Child = content };
        _ring = new Border
        {
            CornerRadius = new CornerRadius(cornerRadius),
            BorderBrush = KTheme.Brand,
            BorderThickness = new Thickness(lineWidth),
            Opacity = 0,
            IsHitTestVisible = false,
            Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.12) } },
        };
        Children.Add(_glow);
        Children.Add(_content);
        // A cover's glass edge, bright along the top (the iPhone's covers have one).
        if (rim) Children.Add(new Border { CornerRadius = new CornerRadius(cornerRadius), BorderBrush = KTheme.Rim, BorderThickness = new Thickness(1.2), IsHitTestVisible = false });
        Children.Add(_ring);
        RenderTransform = TransformOperations.Parse("scale(1)");
        // Windows' Animation effects off: the lift comes at once.
        if (!Access.ReduceMotion)
            Transitions = new Transitions
            {
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = KTheme.FocusSpringDuration, Easing = KTheme.FocusSpring },
            };
        // Narrator: a button named by its Tag (a settings row's title) or its text, which Invoke presses.
        Access.NameFromContent(this);
    }

    /// What Narrator's "press" does (the row's or tile's own action, where its builder gives one).
    public Action? Invoke { get; set; }

    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new FocusRingAutomationPeer(this);

    public bool Focused
    {
        get => _focused;
        set
        {
            if (_focused == value) return;
            _focused = value;
            _glow.Opacity = value ? 1 : 0;
            _ring.Opacity = value ? 1 : 0;
            ZIndex = value ? 1 : 0;
            // The lift grows a tile by at most 6 pixels on each side, so it never reaches its neighbours across the usual
            // 16-pixel gap: a small cover still gets the full 1.07, a wide landscape tile a smaller one.
            var size = Math.Max(Bounds.Width, Bounds.Height);
            var scale = size > 1 ? Math.Min(_scale, 1 + 12 / size) : _scale;
            RenderTransform = TransformOperations.Parse(FormattableString.Invariant($"scale({(value ? scale : 1)})"));
        }
    }
}
