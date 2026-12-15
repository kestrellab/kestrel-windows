namespace Kestrel.Models;

/// The Lynx picture's turn (the iPhone's LynxRotation): Handy's handy_rot, kept with the game's own core options and
/// changed from Game settings or the pause menu. Automatic follows the cartridge header; the others are for games whose
/// header doesn't say (homebrew, raw .o and .lyx files). Handy turns the picture itself (SET_ROTATION).
public static class LynxRotation
{
    public const string Key = "handy_rot", Automatic = "Auto";
    /// In the order the pause menu steps through them.
    public static readonly string[] Values = { Automatic, "None", "270", "180", "90" };

    public static string Title(string value) => value switch
    {
        "None" => "Off",
        "270" => "Clockwise",
        "180" => "Upside down",
        "90" => "Anticlockwise",
        _ => "Automatic",
    };

    /// The game plays on Handy, whose option it is (Beetle Lynx has none).
    public static bool Here(Game game, GamePreferences prefs) =>
        game.System == GameSystem.lynx && (Emulation.CoreChoice.For(game, prefs) ?? Emulation.CoreCatalog.CoreName(GameSystem.lynx)) == "handy_libretro";

    public static string Of(GamePreferences prefs) =>
        prefs.OwnCoreOptions.TryGetValue(Key, out var value) && Values.Contains(value) ? value : Automatic;

    public static void Set(GamePreferences prefs, string value)
    {
        if (value == Automatic || !Values.Contains(value)) prefs.OwnCoreOptions.Remove(Key);
        else prefs.OwnCoreOptions[Key] = value;
    }

    public static string Next(string value) => Values[(Array.IndexOf(Values, value) + 1 + Values.Length) % Values.Length];
}
