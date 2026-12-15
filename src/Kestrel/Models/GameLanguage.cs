using System.Globalization;

namespace Kestrel.Models;

/// The language a game is told to use, on consoles whose core can tell the game the console's language (as on the
/// iPhone). A game without its own choice follows Settings' default; without one there it follows Windows' display
/// language ("Automatic"), mapped to the closest language the console offers.
public enum GameLanguage
{
    english, britishEnglish, japanese, french, canadianFrench, german, italian, spanish, latinAmericanSpanish,
    dutch, portuguese, brazilianPortuguese, russian, korean, simplifiedChinese, traditionalChinese,
}

public static class GameLanguages
{
    /// One console's core option and the value for each language it offers, in list order.
    public sealed record Console(string Key, (GameLanguage Language, string Value)[] Values)
    {
        public GameLanguage[] Languages => Values.Select(v => v.Language).ToArray();
        public string? ValueFor(GameLanguage language) => Values.FirstOrDefault(v => v.Language == language).Value;
    }

    public static Console? For(GameSystem system) => system switch
    {
        // DS (melonDS): the firmware language, used because Kestrel Lab turns off melonds_use_fw_settings.
        GameSystem.nds => new("melonds_language", new[]
        {
            (GameLanguage.english, "English"), (GameLanguage.japanese, "Japanese"), (GameLanguage.french, "French"),
            (GameLanguage.german, "German"), (GameLanguage.italian, "Italian"), (GameLanguage.spanish, "Spanish"),
        }),
        // GameCube (Dolphin): the IPL language, without Japanese, Korean or Chinese. NTSC games mostly ignore it.
        GameSystem.gamecube => new("dolphin_language", new[]
        {
            (GameLanguage.english, "1"), (GameLanguage.german, "2"), (GameLanguage.french, "3"), (GameLanguage.spanish, "4"),
            (GameLanguage.italian, "5"), (GameLanguage.dutch, "6"),
        }),
        // Wii (Dolphin): the SYSCONF language.
        GameSystem.wii => new("dolphin_language", new[]
        {
            (GameLanguage.english, "1"), (GameLanguage.japanese, "0"), (GameLanguage.german, "2"), (GameLanguage.french, "3"),
            (GameLanguage.spanish, "4"), (GameLanguage.italian, "5"), (GameLanguage.dutch, "6"), (GameLanguage.korean, "9"),
        }),
        // 3DS (Azahar): the system language.
        GameSystem.n3ds => new("citra_language_value", new[]
        {
            (GameLanguage.english, "English"), (GameLanguage.japanese, "Japanese"), (GameLanguage.french, "French"),
            (GameLanguage.spanish, "Spanish"), (GameLanguage.german, "German"), (GameLanguage.italian, "Italian"),
            (GameLanguage.dutch, "Dutch"), (GameLanguage.portuguese, "Portuguese"), (GameLanguage.russian, "Russian"),
            (GameLanguage.korean, "Korean"), (GameLanguage.simplifiedChinese, "Simplified Chinese"),
            (GameLanguage.traditionalChinese, "Traditional Chinese"),
        }),
        // PSP (PPSSPP): the system language.
        GameSystem.psp => new("ppsspp_language", new[]
        {
            (GameLanguage.english, "English"), (GameLanguage.japanese, "Japanese"), (GameLanguage.french, "French"),
            (GameLanguage.spanish, "Spanish"), (GameLanguage.german, "German"), (GameLanguage.italian, "Italian"),
            (GameLanguage.dutch, "Dutch"), (GameLanguage.portuguese, "Portuguese"), (GameLanguage.russian, "Russian"),
            (GameLanguage.korean, "Korean"), (GameLanguage.simplifiedChinese, "Chinese Simplified"),
            (GameLanguage.traditionalChinese, "Chinese Traditional"),
        }),
        // Dreamcast (Flycast): the BIOS language.
        GameSystem.dreamcast => new("reicast_language", new[]
        {
            (GameLanguage.english, "English"), (GameLanguage.japanese, "Japanese"), (GameLanguage.german, "German"),
            (GameLanguage.french, "French"), (GameLanguage.spanish, "Spanish"), (GameLanguage.italian, "Italian"),
        }),
        // Saturn (Beetle Saturn): the BIOS language.
        GameSystem.saturn => new("beetle_saturn_autortc_lang", new[]
        {
            (GameLanguage.english, "english"), (GameLanguage.japanese, "japanese"), (GameLanguage.german, "german"),
            (GameLanguage.french, "french"), (GameLanguage.spanish, "spanish"), (GameLanguage.italian, "italian"),
        }),
        // Switch (Ryujinx, in-process), PS3 (RPCS3) and Switch 2 (Lichii): the system language, which Kestrel Lab hands
        // to the emulator at start (Emulation/EmulatorOptions); the keys aren't core options.
        GameSystem.nintendoSwitch => new("ryujinx_language", new[]
        {
            (GameLanguage.english, "AmericanEnglish"), (GameLanguage.britishEnglish, "BritishEnglish"), (GameLanguage.japanese, "Japanese"),
            (GameLanguage.french, "French"), (GameLanguage.canadianFrench, "CanadianFrench"), (GameLanguage.german, "German"),
            (GameLanguage.italian, "Italian"), (GameLanguage.spanish, "Spanish"), (GameLanguage.latinAmericanSpanish, "LatinAmericanSpanish"),
            (GameLanguage.dutch, "Dutch"), (GameLanguage.portuguese, "Portuguese"), (GameLanguage.brazilianPortuguese, "BrazilianPortuguese"),
            (GameLanguage.russian, "Russian"), (GameLanguage.korean, "Korean"), (GameLanguage.simplifiedChinese, "SimplifiedChinese"),
            (GameLanguage.traditionalChinese, "TraditionalChinese"),
        }),
        GameSystem.nintendoSwitch2 => new("lichii_language", new[]
        {
            (GameLanguage.english, "1"), (GameLanguage.britishEnglish, "12"), (GameLanguage.japanese, "0"), (GameLanguage.french, "2"),
            (GameLanguage.canadianFrench, "13"), (GameLanguage.german, "3"), (GameLanguage.italian, "4"), (GameLanguage.spanish, "5"),
            (GameLanguage.latinAmericanSpanish, "14"), (GameLanguage.dutch, "8"), (GameLanguage.portuguese, "9"),
            (GameLanguage.brazilianPortuguese, "17"), (GameLanguage.russian, "10"), (GameLanguage.korean, "7"),
            (GameLanguage.simplifiedChinese, "15"), (GameLanguage.traditionalChinese, "16"),
        }),
        // Wii U (Cemu): the console language in Cemu's settings.xml (its CafeConsoleLanguage numbers).
        GameSystem.wiiu => new("cemu_language", new[]
        {
            (GameLanguage.english, "1"), (GameLanguage.japanese, "0"), (GameLanguage.french, "2"), (GameLanguage.german, "3"),
            (GameLanguage.italian, "4"), (GameLanguage.spanish, "5"), (GameLanguage.simplifiedChinese, "6"), (GameLanguage.korean, "7"),
            (GameLanguage.dutch, "8"), (GameLanguage.portuguese, "9"), (GameLanguage.russian, "10"), (GameLanguage.traditionalChinese, "11"),
        }),
        GameSystem.ps3 => new("rpcs3_language", new[]
        {
            (GameLanguage.english, "English (US)"), (GameLanguage.britishEnglish, "English (UK)"), (GameLanguage.japanese, "Japanese"),
            (GameLanguage.french, "French"), (GameLanguage.german, "German"), (GameLanguage.italian, "Italian"), (GameLanguage.spanish, "Spanish"),
            (GameLanguage.dutch, "Dutch"), (GameLanguage.portuguese, "Portuguese (Portugal)"), (GameLanguage.brazilianPortuguese, "Portuguese (Brazil)"),
            (GameLanguage.russian, "Russian"), (GameLanguage.korean, "Korean"), (GameLanguage.simplifiedChinese, "Chinese (Simplified)"),
            (GameLanguage.traditionalChinese, "Chinese (Traditional)"),
        }),
        // PS Vita (Vita3K): the system language (sys-lang in its config.yml, SceSystemParamLang numbers).
        GameSystem.vita => new("vita3k_language", new[]
        {
            (GameLanguage.english, "1"), (GameLanguage.britishEnglish, "18"), (GameLanguage.japanese, "0"), (GameLanguage.french, "2"),
            (GameLanguage.spanish, "3"), (GameLanguage.german, "4"), (GameLanguage.italian, "5"), (GameLanguage.dutch, "6"),
            (GameLanguage.portuguese, "7"), (GameLanguage.brazilianPortuguese, "17"), (GameLanguage.russian, "8"), (GameLanguage.korean, "9"),
            (GameLanguage.traditionalChinese, "10"), (GameLanguage.simplifiedChinese, "11"),
        }),
        GameSystem.ngp => new("ngp_language", new[] { (GameLanguage.english, "english"), (GameLanguage.japanese, "japanese") }),
        GameSystem.wonderSwan => new("wswan_language", new[] { (GameLanguage.english, "english"), (GameLanguage.japanese, "japanese") }),
        _ => null,
    };

    public static bool Supports(GameSystem system) => For(system) != null;

    private static GameLanguage[] Fallbacks(this GameLanguage language) => language switch
    {
        GameLanguage.english => new[] { GameLanguage.english, GameLanguage.britishEnglish },
        GameLanguage.britishEnglish => new[] { GameLanguage.britishEnglish, GameLanguage.english },
        GameLanguage.french => new[] { GameLanguage.french, GameLanguage.canadianFrench },
        GameLanguage.canadianFrench => new[] { GameLanguage.canadianFrench, GameLanguage.french },
        GameLanguage.spanish => new[] { GameLanguage.spanish, GameLanguage.latinAmericanSpanish },
        GameLanguage.latinAmericanSpanish => new[] { GameLanguage.latinAmericanSpanish, GameLanguage.spanish },
        GameLanguage.portuguese => new[] { GameLanguage.portuguese, GameLanguage.brazilianPortuguese },
        GameLanguage.brazilianPortuguese => new[] { GameLanguage.brazilianPortuguese, GameLanguage.portuguese },
        GameLanguage.simplifiedChinese => new[] { GameLanguage.simplifiedChinese, GameLanguage.traditionalChinese },
        GameLanguage.traditionalChinese => new[] { GameLanguage.traditionalChinese, GameLanguage.simplifiedChinese },
        _ => new[] { language },
    };

    private static GameLanguage? Closest(GameLanguage language, Console console) =>
        language.Fallbacks().Select(l => (GameLanguage?)l).FirstOrDefault(l => console.ValueFor(l!.Value) != null);

    /// The language Windows' display language names, or null for one no console offers.
    public static GameLanguage? Matching(CultureInfo culture)
    {
        var name = culture.Name;
        var region = name.Contains('-') ? name[(name.LastIndexOf('-') + 1)..].ToUpperInvariant() : "";
        return culture.TwoLetterISOLanguageName switch
        {
            "en" => region is "GB" or "IE" or "AU" or "NZ" or "IN" or "ZA" ? GameLanguage.britishEnglish : GameLanguage.english,
            "es" => region is "" or "ES" ? GameLanguage.spanish : GameLanguage.latinAmericanSpanish,
            "pt" => region == "PT" ? GameLanguage.portuguese : GameLanguage.brazilianPortuguese,
            "fr" => region == "CA" ? GameLanguage.canadianFrench : GameLanguage.french,
            "zh" => name.Contains("Hant") || region is "TW" or "HK" or "MO" ? GameLanguage.traditionalChinese : GameLanguage.simplifiedChinese,
            "ja" => GameLanguage.japanese,
            "de" => GameLanguage.german,
            "it" => GameLanguage.italian,
            "nl" => GameLanguage.dutch,
            "ru" => GameLanguage.russian,
            "ko" => GameLanguage.korean,
            _ => null,
        };
    }

    /// The language a game starts in: its own choice, else Settings' default, else Windows' language; null on a
    /// console that takes none.
    public static GameLanguage? Resolve(GameLanguage? chosen, GameSystem system, GameLanguage? global)
    {
        if (For(system) is not { } console) return null;
        if (chosen is { } own && console.ValueFor(own) != null) return own;
        if (global is { } g && Closest(g, console) is { } match) return match;
        if (Matching(CultureInfo.CurrentUICulture) is { } windows && Closest(windows, console) is { } near) return near;
        return Closest(GameLanguage.english, console) ?? console.Languages.First();
    }

    /// Each language in its own name.
    public static string Title(this GameLanguage language) => language switch
    {
        GameLanguage.english => "English",
        GameLanguage.britishEnglish => "English (UK)",
        GameLanguage.japanese => "日本語",
        GameLanguage.french => "Français",
        GameLanguage.canadianFrench => "Français (Canada)",
        GameLanguage.german => "Deutsch",
        GameLanguage.italian => "Italiano",
        GameLanguage.spanish => "Español",
        GameLanguage.latinAmericanSpanish => "Español (Latinoamérica)",
        GameLanguage.dutch => "Nederlands",
        GameLanguage.portuguese => "Português",
        GameLanguage.brazilianPortuguese => "Português (Brasil)",
        GameLanguage.russian => "Русский",
        GameLanguage.korean => "한국어",
        GameLanguage.simplifiedChinese => "简体中文",
        _ => "繁體中文",
    };
}
