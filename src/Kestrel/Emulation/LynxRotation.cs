using Kestrel.Models;

namespace Kestrel.Emulation;

/// The Lynx picture's turn (iOS LynxRotation): Handy's handy_rot values, in the order the pause card steps through them.
/// Automatic follows the cartridge header; the others are for games whose header doesn't say (homebrew, raw .o and .lyx
/// files). Kept as the game's own core option, so Game settings › Core options shows the same choice; Handy turns its
/// picture when the option changes.
public static class LynxRotation
{
    public const string Key = "handy_rot";
    public const string Automatic = "Auto";
    public static readonly string[] Values = { Automatic, "None", "270", "180", "90" };

    public static string Title(string value) => value switch
    {
        "None" => "Off",
        "270" => "Clockwise",
        "180" => "Upside down",
        "90" => "Anticlockwise",
        _ => "Automatic",
    };

    public static string Next(string value) => Values[(Math.Max(0, Array.IndexOf(Values, value)) + 1) % Values.Length];

    /// Only Handy has the option (Beetle Lynx turns nothing).
    public static bool Offered(EmulatorSession session) => session.Game.System == GameSystem.lynx && session.CoreName == "handy_libretro";

    public static string Current(GamePreferences prefs) =>
        prefs.OwnCoreOptions.TryGetValue(Key, out var value) && Values.Contains(value) ? value : Automatic;

    public static void Set(GamePreferences prefs, string value)
    {
        if (value == Automatic) prefs.OwnCoreOptions.Remove(Key);
        else prefs.OwnCoreOptions[Key] = value;
    }
}
