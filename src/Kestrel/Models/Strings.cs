namespace Kestrel.Models;

/// Sentences shown in more than one place, kept together so they can be translated later (as the iPhone's
/// Localizable strings are).
public static class Strings
{
    /// The library's line under its heading: "385 games across 12 consoles", "1 game across 1 console".
    public static string GamesAcrossConsoles(int games, int consoles) =>
        $"{games} {(games == 1 ? "game" : "games")} across {consoles} {(consoles == 1 ? "console" : "consoles")}";
}
