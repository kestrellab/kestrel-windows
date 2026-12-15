using System.Runtime.InteropServices;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.VisualTree;

namespace Kestrel.Design;

/// What the iPhone gets from VoiceOver labels, Reduce Motion and Dynamic Type, for Windows: names Narrator reads for
/// the app's own buttons, rows and tiles (they are drawn, not Windows' buttons), Windows' "Animation effects" switch
/// (Settings › Accessibility › Visual effects) and its "Text size" (Settings › Accessibility › Text size).
public static class Access
{
    // MARK: Reduce motion

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint update);

    private const uint GetClientAreaAnimation = 0x1042;
    private static bool _reduceMotion;
    private static DateTime _motionRead = DateTime.MinValue;

    /// True when Windows' Animation effects is off (or KESTREL_REDUCE_MOTION=1): sheets, pages and the deck change at
    /// once, and the welcome tour's and backgrounds' movement stands still. Read again at most every two seconds, so
    /// turning it off in Windows takes effect without a restart.
    public static bool ReduceMotion
    {
        get
        {
            if (DateTime.UtcNow - _motionRead < TimeSpan.FromSeconds(2)) return _reduceMotion;
            _motionRead = DateTime.UtcNow;
            _reduceMotion = Environment.GetEnvironmentVariable("KESTREL_REDUCE_MOTION") == "1";
            if (!_reduceMotion && OperatingSystem.IsWindows())
                try { if (SystemParametersInfo(GetClientAreaAnimation, 0, out var on, 0)) _reduceMotion = on == 0; }
                catch (Exception) { }
            return _reduceMotion;
        }
    }

    // MARK: Text size

    private static double? _textScale;

    /// Windows' Text size (100% to 225%) as a factor for the app's text, read once when Kestrel Lab opens
    /// (KESTREL_TEXT_SCALE overrides it for testing). Icons and the game picture keep their size.
    public static double TextScale => _textScale ??= ReadTextScale();

    /// True from 150%: layouts that put two things side by side (the pause card's tiles) use one column instead.
    public static bool LargeText => TextScale >= 1.5;

    private static double ReadTextScale()
    {
        if (double.TryParse(Environment.GetEnvironmentVariable("KESTREL_TEXT_SCALE"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var forced))
            return Math.Clamp(forced, 1, 2.25);
        if (!OperatingSystem.IsWindows()) return 1;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            if (key?.GetValue("TextScaleFactor") is int percent) return Math.Clamp(percent / 100.0, 1, 2.25);
        }
        catch (Exception) { }
        return 1;
    }

    /// A font size with the Text size applied.
    public static double Text(double size) => Math.Round(size * TextScale, 1);

    // MARK: Names for Narrator

    /// Marks a control as a button Narrator can find, named `name`, or when no name is given, by its own text (or
    /// tooltip, or icon) each time it is shown.
    public static T Button<T>(this T control, string? name = null) where T : Control
    {
        AutomationProperties.SetControlTypeOverride(control, AutomationControlType.Button);
        AutomationProperties.SetAccessibilityView(control, AccessibilityView.Control);
        if (!string.IsNullOrWhiteSpace(name)) AutomationProperties.SetName(control, name);
        else NameFromContent(control);
        return control;
    }

    /// Names a control (a switch, a picker, a text box) for Narrator.
    public static T Named<T>(this T control, string? name) where T : Control
    {
        if (!string.IsNullOrWhiteSpace(name)) AutomationProperties.SetName(control, name);
        return control;
    }

    /// Gives the control its text as its name when it's shown, unless something named it already.
    public static void NameFromContent(Control control)
    {
        var automatic = false;
        control.AttachedToVisualTree += (_, _) =>
        {
            var current = AutomationProperties.GetName(control);
            if (!string.IsNullOrEmpty(current) && !automatic) return;
            if (TextOf(control) is { Length: > 0 } text)
            {
                AutomationProperties.SetName(control, text);
                automatic = true;
            }
        };
    }

    /// The words a control shows: its tooltip, else its first few lines of text, else what its icon means.
    public static string? TextOf(Control control)
    {
        if (ToolTip.GetTip(control) is string tip && tip.Length > 0) return tip;
        var texts = new List<string>();
        string? glyph = null;
        foreach (var block in control.GetVisualDescendants().OfType<TextBlock>())
        {
            if (!block.IsVisible || string.IsNullOrWhiteSpace(block.Text)) continue;
            if (Equals(block.FontFamily, KTheme.IconFamily)) { glyph ??= block.Text; continue; }
            var text = block.Text.Trim();
            if (!texts.Contains(text)) texts.Add(text);
            if (texts.Count == 3) break;
        }
        if (texts.Count > 0) return string.Join(", ", texts);
        // A cover without its title shown: the game's name (GameArtwork names itself).
        foreach (var inner in control.GetVisualDescendants().OfType<Control>())
            if (AutomationProperties.GetName(inner) is { Length: > 0 } named) return named;
        return glyph != null ? GlyphName(glyph) : null;
    }

    /// What an icon on its own means (the round glass buttons).
    public static string? GlyphName(string glyph) => glyph switch
    {
        Icons.Close => "Close",
        Icons.Gear => "Settings",
        Icons.Search => "Search",
        Icons.Plus => "Add",
        Icons.Info => "Details",
        Icons.Star or Icons.StarFill => "Favorite",
        Icons.Grid => "Grid layout",
        Icons.List => "Library layout",
        Icons.Sliders => "Quick menu",
        Icons.Play => "Play",
        Icons.Trash => "Delete",
        Icons.Menu => "Menu",
        Icons.Camera => "Screenshot",
        Icons.Pencil => "Edit",
        Icons.Folder => "Open folder",
        _ => null,
    };
}

/// A FocusRing's face for Narrator: a button with the row's or tile's name that Narrator can press.
public sealed class FocusRingAutomationPeer : ControlAutomationPeer, IInvokeProvider
{
    private readonly FocusRing _ring;

    public FocusRingAutomationPeer(FocusRing owner) : base(owner) => _ring = owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

    protected override string? GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : _ring.Tag as string ?? Access.TextOf(_ring);

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    public void Invoke() => _ring.Invoke?.Invoke();
}
