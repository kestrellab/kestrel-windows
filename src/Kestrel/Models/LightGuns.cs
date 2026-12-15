using System.Text.Json;

namespace Kestrel.Models;

/// Arcade games played with a light gun (iOS ArcadeSet.usesLightgun and NaomiSets.usesLightgun): MAME sets whose
/// control type is "lightgun" in arcade_games.json (American Laser Games, Laser Ghost, Desert Gun...), and the NAOMI and
/// Atomiswave gun games Flycast plays with its light gun device.
public static class LightGuns
{
    private static readonly HashSet<string> NaomiGames = new(StringComparer.Ordinal)
    {
        "hotd2", "hotd2e", "hotd2o", "hotd2p", "confmiss", "deathcox", "deathcoxo", "mok", "ninjaslt", "ninjaslta", "ninjasltj",
        "ninjasltu", "lupinsho", "gunsur2", "gunsur2e", "gunsur2j",
        "xtrmhunt", "xtrmhnt2", "rangrmsn", "sprtshot", "claychal",
    };

    /// Read only when an arcade game starts.
    private static readonly Lazy<HashSet<string>> MameGames = new(() =>
    {
        var sets = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var stream = typeof(ArcadeSets).Assembly.GetManifestResourceStream("Kestrel.Models.Arcade.arcade_games.json");
            if (stream == null) return sets;
            using var json = JsonDocument.Parse(stream);
            foreach (var item in json.RootElement.GetProperty("sets").EnumerateObject())
                if (item.Value.TryGetProperty("i", out var controls) && controls.ValueKind == JsonValueKind.String
                    && (controls.GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("lightgun"))
                    sets.Add(item.Name);
        }
        catch (Exception error) { Log.Write("light gun list: " + error.Message); }
        return sets;
    });

    /// Whether this game is played with a light gun.
    public static bool Uses(Game game) => game.System switch
    {
        GameSystem.arcade => ArcadeSets.Name(game.Path) is string set && MameGames.Value.Contains(set),
        GameSystem.naomi or GameSystem.atomiswave => NaomiGames.Contains(Path.GetFileNameWithoutExtension(game.Path).ToLowerInvariant()),
        _ => false,
    };
}
