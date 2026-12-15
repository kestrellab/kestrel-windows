namespace Kestrel.Models;

/// How the DS's and the 3DS's two screens are arranged (the iPhone's DualScreenLayout, Settings › Display, with a
/// game's own choice in Game settings). Stacked is the PC's own: both screens one above the other, as before. The rest
/// are the iPhone's landscape arrangements, drawn by the cores themselves, so the mouse still touches the touch screen
/// wherever it is: melonDS's and DeSmuME's hybrid and side-by-side layouts, Azahar's large-screen and side-by-side
/// ones (the touch screen at the top right is its large screen with the small one moved up, cores/patches/azahar-0006).
public static class DualScreens
{
    public const string Stacked = "stacked", LargeRight = "largeRight", SideBySide = "sideBySide", TouchTopRight = "touchTopRight";

    public static bool Supports(GameSystem system) => system is GameSystem.nds or GameSystem.n3ds;

    /// The arrangements a console offers, in the iPhone's order after the PC's stacked one.
    public static (string Value, string Title)[] Choices(GameSystem system) => system == GameSystem.n3ds
        ? new[] { (Stacked, "Stacked"), (TouchTopRight, "Touch screen at top right"), (LargeRight, "Large top screen"), (SideBySide, "Equal side by side") }
        : new[] { (Stacked, "Stacked"), (LargeRight, "Large top screen"), (SideBySide, "Equal side by side") };

    public static string Title(GameSystem system, string layout) => Choices(system).FirstOrDefault(c => c.Value == layout).Title ?? "Stacked";

    private static string Valid(GameSystem system, string? layout) => Choices(system).Any(c => c.Value == layout) ? layout! : Stacked;

    /// Settings' arrangement for every game of the console.
    public static string Default(GameSystem system, AppSettings? settings) =>
        Valid(system, system == GameSystem.n3ds ? settings?.N3dsScreenLayout : settings?.DsScreenLayout);

    /// The game's own arrangement, else Settings'.
    public static string For(GamePreferences prefs, GameSystem system) =>
        prefs.ScreenLayout is string own && Choices(system).Any(c => c.Value == own) ? own : Default(system, AppSettings.Shared);

    /// Core options that the layout rows set (GamePreferences.ManagedKeys).
    public static readonly string[] Keys =
    {
        "melonds_screen_layout", "melonds_hybrid_small_screen", "desmume_screens_layout", "desmume_hybrid_showboth_screens",
        "citra_layout_option", "citra_swap_screen", "citra_small_screen_position", "citra_large_screen_proportion",
    };

    /// The layout and screen order in each core's own words: melonDS and DeSmuME for the DS (whichever plays), Azahar
    /// for the 3DS. `swap` puts the touch screen first (on top, on the left, or large).
    public static void AddOptions(Dictionary<string, string> options, GameSystem system, string layout, bool swap)
    {
        if (system == GameSystem.nds)
        {
            (options["melonds_screen_layout"], options["desmume_screens_layout"]) = layout switch
            {
                LargeRight => swap ? ("Hybrid Bottom", "hybrid/bottom") : ("Hybrid Top", "hybrid/top"),
                SideBySide => swap ? ("Right/Left", "right/left") : ("Left/Right", "left/right"),
                _ => swap ? ("Bottom/Top", "bottom/top") : ("Top/Bottom", "top/bottom"),
            };
            // The small screen beside the large one is the other screen only (melonDS shows the large one's again otherwise).
            options["melonds_hybrid_small_screen"] = swap ? "Top" : "Bottom";
            options["desmume_hybrid_showboth_screens"] = "disabled";
        }
        else if (system == GameSystem.n3ds)
        {
            options["citra_layout_option"] = layout switch { LargeRight or TouchTopRight => "large_screen", SideBySide => "side_by_side", _ => "default" };
            options["citra_swap_screen"] = swap ? "Bottom" : "Top";
            options["citra_small_screen_position"] = layout == TouchTopRight ? "top_right" : "bottom_right";
            // The iPhone's proportions: the touch screen half the top screen's size, two thirds of it at the top right.
            options["citra_large_screen_proportion"] = layout == TouchTopRight ? "1.50" : "2.00";
        }
    }

    /// melonDS DS's name for the same layout (OnlinePlay.DsOptions, Nintendo Wi-Fi games).
    public static string MelonDsDsLayout(string layout, bool swap) => layout switch
    {
        LargeRight => swap ? "hybrid-bottom" : "hybrid-top",
        SideBySide => swap ? "right-left" : "left-right",
        _ => swap ? "bottom-top" : "top-bottom",
    };
}
