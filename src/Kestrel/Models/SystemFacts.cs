using System.Globalization;
using System.Text;

namespace Kestrel.Models;

/// The maker, first release year and other names of a system, for the system picker's grey line and its search
/// ("genesis" finds the Mega Drive, "famicom" the NES, "sega" every Sega system). Only the picker uses these (the
/// iPhone's SystemPickerFacts and SystemSearch).
public sealed record SystemFacts(string? Maker, int? Year, string[] Aliases)
{
    private static SystemFacts F(string? maker, int? year, params string[] aliases) => new(maker, year, aliases);

    public static SystemFacts For(GameSystem system) => system switch
    {
        GameSystem.atari2600 => F("Atari", 1977, "vcs", "atari vcs", "2600"),
        GameSystem.nes => F("Nintendo", 1983, "famicom", "fc", "nintendo entertainment system", "famicom disk system", "fds"),
        GameSystem.sg1000 => F("Sega", 1983, "sg1000", "sc-3000", "sc3000"),
        GameSystem.masterSystem => F("Sega", 1985, "sms", "mark iii", "sega mark iii", "sega master system"),
        GameSystem.snes => F("Nintendo", 1990, "super famicom", "sfc", "super nintendo", "satellaview"),
        GameSystem.pcEngine => F("NEC", 1987, "turbografx", "turbografx-16", "tg16", "tg-16", "pce", "pc engine cd", "turbografx-cd", "cd-rom2"),
        GameSystem.genesis => F("Sega", 1988, "mega drive", "megadrive", "md", "sega genesis"),
        GameSystem.segaCD => F("Sega", 1991, "mega cd", "mega-cd", "megacd", "scd"),
        GameSystem.gb => F("Nintendo", 1989, "gameboy", "dmg", "super game boy", "sgb"),
        GameSystem.lynx => F("Atari", 1989, "atari lynx"),
        GameSystem.jaguar => F("Atari", 1993, "atari jaguar", "jag"),
        GameSystem.gameGear => F("Sega", 1990, "gg", "sega game gear"),
        GameSystem.virtualBoy => F("Nintendo", 1995, "vb", "vboy"),
        GameSystem.gbc => F("Nintendo", 1998, "gameboy color", "game boy colour", "cgb"),
        GameSystem.ngp => F("SNK", 1998, "ngpc", "neo geo pocket color", "neogeo pocket"),
        GameSystem.wonderSwan => F("Bandai", 1999, "ws", "wsc", "wonderswan color", "swancrystal"),
        GameSystem.n64 => F("Nintendo", 1996, "n64", "ultra 64"),
        GameSystem.saturn => F("Sega", 1994, "saturn", "ss"),
        GameSystem.ps1 => F("Sony", 1994, "ps1", "psx", "psone", "playstation 1"),
        GameSystem.gba => F("Nintendo", 2001, "gameboy advance", "advance"),
        GameSystem.ps2 => F("Sony", 2000, "ps2", "playstation2"),
        GameSystem.gamecube => F("Nintendo", 2001, "gc", "gcn", "ngc", "game cube"),
        GameSystem.nds => F("Nintendo", 2004, "ds", "nds", "dsi"),
        GameSystem.psp => F("Sony", 2004, "playstation portable"),
        GameSystem.wii => F("Nintendo", 2006),
        GameSystem.xbox360 => F("Microsoft", 2005, "360", "x360", "xbox 360"),
        GameSystem.ps3 => F("Sony", 2006, "ps3", "playstation3"),
        GameSystem.n3ds => F("Nintendo", 2011, "3ds", "2ds", "new 3ds"),
        GameSystem.vita => F("Sony", 2011, "vita", "ps vita", "psvita", "psv"),
        GameSystem.wiiu => F("Nintendo", 2012, "wiiu"),
        GameSystem.dreamcast => F("Sega", 1998, "dc"),
        GameSystem.nintendoSwitch => F("Nintendo", 2017, "switch", "nx", "ns"),
        GameSystem.nintendoSwitch2 => F("Nintendo", 2025, "switch 2", "switch2"),
        GameSystem.arcade => F(null, null, "mame", "coin-op", "cps", "cps1", "cps2", "cps3"),
        GameSystem.neoGeo => F("SNK", 1990, "neogeo", "aes", "mvs"),
        GameSystem.neoGeoCD => F("SNK", 1994, "neogeo cd", "ngcd", "cdz"),
        GameSystem.intellivision => F("Mattel", 1979, "intv"),
        GameSystem.colecoVision => F("Coleco", 1982, "coleco", "adam"),
        GameSystem.atari5200 => F("Atari", 1982, "5200"),
        GameSystem.atari7800 => F("Atari", 1986, "7800"),
        GameSystem.pcfx => F("NEC", 1994, "pcfx"),
        GameSystem.pokemonMini => F("Nintendo", 2001, "pokemini", "pokemon"),
        GameSystem.msx => F("ASCII", 1983, "msx2", "msx2+", "microsoft"),
        GameSystem.c64 => F("Commodore", 1982, "c64", "c=64", "cbm"),
        GameSystem.amiga => F("Commodore", 1985, "amiga 500", "a500", "a1200"),
        GameSystem.dos => F("Microsoft", 1981, "ms-dos", "msdos", "pc", "ibm pc", "dosbox"),
        GameSystem.pet => F("Commodore", 1977, "pet", "cbm"),
        GameSystem.appleII => F("Apple", 1977, "apple 2", "apple ][", "apple iie"),
        GameSystem.atari8bit => F("Atari", 1979, "atari 800", "atari 400", "800xl", "130xe", "xl", "xe"),
        GameSystem.vic20 => F("Commodore", 1980, "vic 20", "vc-20", "vic"),
        GameSystem.zx81 => F("Sinclair", 1981, "timex sinclair 1000"),
        GameSystem.zxSpectrum => F("Sinclair", 1982, "spectrum", "speccy"),
        GameSystem.x1 => F("Sharp", 1982, "x1"),
        GameSystem.pc98 => F("NEC", 1982, "pc-9801", "pc9801", "pc98"),
        GameSystem.amstradCPC => F("Amstrad", 1984, "cpc", "cpc464", "schneider"),
        GameSystem.plus4 => F("Commodore", 1984, "plus 4", "c16", "commodore 16"),
        GameSystem.mac => F("Apple", 1984, "mac", "classic mac", "mini vmac"),
        GameSystem.c128 => F("Commodore", 1985, "c128"),
        GameSystem.atariST => F("Atari", 1985, "st", "ste"),
        GameSystem.channelF => F("Fairchild", 1976, "fairchild channel f"),
        GameSystem.odyssey2 => F("Magnavox", 1978, "videopac", "philips videopac", "philips", "odyssey 2", "o2"),
        GameSystem.gameAndWatch => F("Nintendo", 1980, "game and watch", "g&w", "lcd"),
        GameSystem.vectrex => F("GCE", 1982, "milton bradley"),
        GameSystem.superCassetteVision => F("Epoch", 1984, "scv"),
        GameSystem.superGrafx => F("NEC", 1989, "sgx", "super grafx", "pc engine supergrafx"),
        GameSystem.supervision => F("Watara", 1992, "quickshot"),
        GameSystem.megaDuck => F("Welback", 1993, "cougar boy", "duck"),
        GameSystem.cd32 => F("Commodore", 1993, "cd32"),
        GameSystem.naomi => F("Sega", 1998),
        GameSystem.atomiswave => F("Sammy", 2003, "aw"),
        GameSystem.pico8 => F("Lexaloffle", 2015, "pico", "pico 8", "p8"),
        GameSystem.tic80 => F("Nesbox", 2017, "tic"),
        GameSystem.wasm4 => F(null, 2021, "wasm"),
        GameSystem.lowResNX => F(null, 2017, "lowres"),
        GameSystem.arduboy => F(null, 2015),
        GameSystem.uzebox => F(null, 2008),
        GameSystem.vircon32 => F(null, null),
        GameSystem.lutro => F(null, null, "love", "löve"),
        GameSystem.chip8 => F(null, 1977, "chip 8", "schip", "super-chip", "xo-chip"),
        GameSystem.cdi => F("Philips", 1991, "cd i", "cdi"),
        GameSystem.creatiVision => F("VTech", 1981, "dick smith wizard"),
        GameSystem.myVision => F("Nichibutsu", 1983),
        GameSystem.vmu => F("Sega", 1998, "visual memory", "vms", "dreamcast vmu"),
        GameSystem.hyperScan => F("Mattel", 2006),
        GameSystem.playdia => F("Bandai", 1994),
        GameSystem.microW8 => F(null, null, "micro w8"),
        GameSystem.gameTank => F(null, null),
        GameSystem.uxn => F(null, null, "varvara"),
        GameSystem.scummvm => F(null, null, "scumm", "lucasarts", "point and click", "adventure"),
        GameSystem.doom => F("id Software", 1993, "prboom", "doom 2", "doom ii", "wad"),
        GameSystem.quake => F("id Software", 1996, "tyrquake"),
        GameSystem.wolf3d => F("id Software", 1992, "wolfenstein", "ecwolf"),
        GameSystem.caveStory => F("Studio Pixel", 2004, "doukutsu", "nxengine"),
        GameSystem.rpgMaker => F("ASCII", 2000, "rpg maker 2000", "rpg maker 2003", "easyrpg"),
        GameSystem.fmTowns => F("Fujitsu", 1989, "towns", "marty"),
        GameSystem.bbcMicro => F("Acorn", 1981, "bbc", "beeb"),
        GameSystem.commanderX16 => F(null, null, "x16"),
        GameSystem.pcXT => F("IBM", 1983, "xt", "ibm pc"),
        GameSystem.p2000t => F("Philips", 1980, "p2000"),
        GameSystem.bk => F("Elektronika", 1985, "bk-0010", "bk0010", "bk-0011"),
        GameSystem.enterprise => F("Enterprise Computers", 1985, "ep128", "enterprise 128"),
        GameSystem.cassetteVision => F("Epoch", 1981),
        GameSystem.ti83 => F("Texas Instruments", 1996, "ti83", "ti-83 plus", "calculator"),
        GameSystem.dice => F(null, null, "discrete", "ttl", "pong"),
        GameSystem.doom3 => F("id Software", 2004),
        GameSystem.quake2 => F("id Software", 1997, "quake 2"),
        GameSystem.freeGames => F(null, null, "mr boom", "2048", "craft", "jump n bump"),
        GameSystem.gameMusic => F(null, null, "music", "chiptune", "vgm", "nsf", "spc"),
        GameSystem.xbox => F("Microsoft", 2001, "original xbox", "xemu"),
        GameSystem.iphoneOS => F("Apple", 2008, "iphone", "ipod touch", "ipa", "ios"),
        _ => F(null, null),
    };

    /// The grey line under a system's name in the picker: maker and year ("Sega · 1988"), or what kind of system it is
    /// when it has no maker.
    public static string Subtitle(GameSystem system)
    {
        var facts = For(system);
        var parts = new List<string>();
        if (facts.Maker != null) parts.Add(facts.Maker);
        else if (system.IsEngine()) parts.Add("Game engine");
        else if (system.IsFantasy()) parts.Add("Fantasy console");
        else if (system.IsComputer()) parts.Add("Home computer");
        if (facts.Year is int year) parts.Add(year.ToString());
        return string.Join(" · ", parts);
    }

    // MARK: Search

    /// Lower case, without accents.
    private static string Fold(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }

    /// Letters and digits only, so "game boy", "gameboy" and "Game-Boy" compare equal.
    private static string Compact(string text) => new(Fold(text).Where(char.IsLetterOrDigit).ToArray());

    /// Every system the picker offers, by name.
    public static IReadOnlyList<GameSystem> Alphabetical => GameSystems.TabOrder.OrderBy(s => s.Name(), StringComparer.CurrentCultureIgnoreCase).ToList();

    /// The A–Z letter a system is listed under; names that don't start with a letter go under "#".
    public static string Letter(GameSystem system)
    {
        var first = Fold(system.Name()).FirstOrDefault();
        return first is >= 'a' and <= 'z' ? char.ToUpperInvariant(first).ToString() : "#";
    }

    /// How well a system matches what was typed; 0 is no match. The name counts most, then the short tag and other
    /// names, then the maker.
    public static int Score(GameSystem system, string query)
    {
        var q = Fold(query).Trim();
        var qc = Compact(query);
        if (qc.Length == 0) return 0;
        var facts = For(system);
        var best = Match(system.Name(), q, qc, 100, 80, 60, 40);
        best = Math.Max(best, Match(system.Tag(), q, qc, 90, 65, 0, 0));
        best = Math.Max(best, Match(system.RawValue(), q, qc, 85, 60, 0, 0));
        foreach (var alias in facts.Aliases) best = Math.Max(best, Match(alias, q, qc, 85, 65, 55, 30));
        if (facts.Maker != null) best = Math.Max(best, Match(facts.Maker, q, qc, 50, 45, 40, 0));
        return best;
    }

    private static int Match(string text, string q, string qc, int exact, int prefix, int word, int inside)
    {
        var t = Fold(text);
        var tc = Compact(text);
        if (t == q || tc == qc) return exact;
        if (t.StartsWith(q, StringComparison.Ordinal) || tc.StartsWith(qc, StringComparison.Ordinal)) return prefix;
        if (word > 0 && t.SplitWhere(c => !char.IsLetterOrDigit(c)).Any(w => w.StartsWith(qc, StringComparison.Ordinal))) return word;
        if (inside > 0 && qc.Length >= 2 && tc.Contains(qc, StringComparison.Ordinal)) return inside;
        return 0;
    }

    /// Matching systems, best match first, then by name.
    public static List<GameSystem> Results(string query) =>
        Alphabetical.Select((system, order) => (system, order, score: Score(system, query))).Where(r => r.score > 0)
            .OrderByDescending(r => r.score).ThenBy(r => r.order).Select(r => r.system).ToList();

    public static bool IsSearch(string query) => Compact(query).Length > 0;
}

internal static class SystemFactsText
{
    /// Splits where `separator` says, dropping empty parts.
    public static string[] SplitWhere(this string text, Func<char, bool> separator)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (var c in text)
        {
            if (separator(c)) { if (current.Length > 0) parts.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        if (current.Length > 0) parts.Add(current.ToString());
        return parts.ToArray();
    }
}
