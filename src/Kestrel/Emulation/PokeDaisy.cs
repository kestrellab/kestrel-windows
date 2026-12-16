using System.Collections.Concurrent;
using System.Text;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// PokeDaisy's core (cores/build-core-pokedaisy.sh): mGBA with PokeDaisy's companion for Pokémon games drawn into its
/// own picture. GPL-3.0 with a section 7(b) term: "Based on PokeDaisy by Lidor Itzhari - https://pokedaisy.com" stays
/// in NOTICE, the README and About. CoreChoice offers it only for the games below, never as a console's default, and
/// never online: rooms keep using mGBA (it isn't one of EmulatorSession's netplay cores).
public static class PokeDaisy
{
    public const string Core = "pokedaisy_gbc_libretro";

    public const string Attribution = "Based on PokeDaisy by Lidor Itzhari - https://pokedaisy.com";

    private static readonly ConcurrentDictionary<(string Path, DateTime Written), bool> Known = new();

    /// A Game Boy, Color or Advance Pokémon game the companion is made for, by its cartridge header, as PokeDaisy's own
    /// launcher tells them (linux/main.c, is_pokemon_rom): the GBA's game code, or the Game Boy's title without the
    /// spin-offs (Pinball, the Trading Card Game, Pokémon Picross...). A zipped game is read inside its archive.
    public static bool IsCompanionGame(Game game)
    {
        if (game.System is not (GameSystem.gb or GameSystem.gbc or GameSystem.gba)) return false;
        DateTime written;
        try { written = File.GetLastWriteTimeUtc(game.Path); }
        catch (Exception) { return false; }
        return Known.GetOrAdd((game.Path, written), _ => Check(game));
    }

    private static bool Check(Game game)
    {
        var header = Header(game.Path);
        if (header == null) return false;
        if (game.System == GameSystem.gba)
        {
            // Retail's first three letters (the fourth is the language); a hack's own code whole.
            if (header.Length < 0xB0) return false;
            var code = Encoding.ASCII.GetString(header, 0xAC, 4);
            return new[] { "BPR", "BPG", "BPE", "AXV", "AXP", "MONE", "PUVV" }.Any(code.StartsWith);
        }
        if (header.Length < 0x144) return false;
        var title = Encoding.ASCII.GetString(header, 0x134, 16);
        if (new[] { "POKECARD", "POKEPINBALL", "POKEMON PC", "POKEMONPC", "POKEMON-CG", "POKEMON PINB" }.Any(title.StartsWith))
            return false;
        return title.StartsWith("POKE", StringComparison.Ordinal) || title.StartsWith("PM_", StringComparison.Ordinal)
            || title.StartsWith("PK", StringComparison.Ordinal);
    }

    private static byte[]? Header(string path)
    {
        const int size = 0x150;
        if (Archives.IsArchive(path)) return Archives.GameStart(path, size);
        try
        {
            using var file = File.OpenRead(path);
            var buffer = new byte[size];
            var read = 0;
            while (read < size && file.Read(buffer, read, size - read) is var n && n > 0) read += n;
            return buffer[..read];
        }
        catch (Exception) { return null; }
    }
}
