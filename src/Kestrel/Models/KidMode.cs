using System.Security.Cryptography;

namespace Kestrel.Models;

/// Kid mode (Settings › Library): the library opens for playing only, and Settings, adding and removing ask for a PIN.
/// It keeps a child out of the settings; someone who can open the data folder can turn it off there.
public static class KidMode
{
    public const string Favorites = "favorites";

    public static string Hash(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return Convert.ToHexString(salt) + ":" + Convert.ToHexString(Derive(pin, salt));
    }

    public static bool Matches(AppSettings settings, string pin)
    {
        try
        {
            return settings.KidPin?.Split(':') is { Length: 2 } parts
                && CryptographicOperations.FixedTimeEquals(Derive(pin, Convert.FromHexString(parts[0])), Convert.FromHexString(parts[1]));
        }
        catch (FormatException) { return false; }
    }

    private static byte[] Derive(string pin, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(pin, salt, 50_000, HashAlgorithmName.SHA256, 32);

    /// The games the library shows while kid mode is on; null shows all of them. A collection that is gone shows none.
    public static Func<Game, bool>? Filter(AppSettings settings, LibraryStore library)
    {
        if (!settings.KidMode || settings.KidGames.Length == 0) return null;
        if (settings.KidGames == Favorites) return game => game.IsFavorite;
        return game => library.Collections.FirstOrDefault(c => c.Id.ToString() == settings.KidGames)?.GameIds.Contains(game.Id) == true;
    }

    public static string GamesTitle(AppSettings settings, LibraryStore library) => settings.KidGames switch
    {
        "" => "All games",
        Favorites => "Favorites",
        _ => library.Collections.FirstOrDefault(c => c.Id.ToString() == settings.KidGames)?.Name ?? "A deleted collection",
    };
}
