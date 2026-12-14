using System.Text.RegularExpressions;
using Kestrel.Emulation;

namespace Kestrel.Models;

/// In-game saves and save states brought in from elsewhere (another emulator, a backup, the iPhone app), matched to a
/// library game by file name: "Pokemon Emerald (USA).srm" goes to the game whose file is "Pokemon Emerald (USA).gba".
public static partial class SaveImport
{
    /// Battery and memory-card saves as other emulators write them; all are the console's own save memory, byte for
    /// byte, which is what Kestrel Lab keeps in Saves\<game id>.sav.
    private static readonly HashSet<string> SaveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "srm", "sav", "eep", "eeprom", "sra", "fla", "mcr", "mcd", "dsv", "rtc",
    };

    [GeneratedRegex(@"\.(state(\d+|\.auto)?|st\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex StateName();

    public static bool IsSave(string path) => SaveExtensions.Contains(Path.GetExtension(path).TrimStart('.'));
    public static bool IsState(string path) => StateName().IsMatch(path);
    public static bool IsGci(string path) => Path.GetExtension(path).Equals(".gci", StringComparison.OrdinalIgnoreCase);
    public static bool Handles(string path) => IsSave(path) || IsState(path) || IsGci(path);

    /// A GameCube memory-card save (.gci, as Dolphin and save sites export them) goes in the card Dolphin reads:
    /// Saves\User\GC\<region>\Card A, under Dolphin's own name for it ("01-GM4E-MarioKart Double Dash!!.gci").
    /// A save of the same game already there is kept as .gci.bak (Dolphin only reads .gci files).
    public static (Result result, string title) ImportGci(string path)
    {
        var bytes = File.ReadAllBytes(path);
        // The 64-byte directory entry, then blocks of 8 KB.
        if (bytes.Length < 64 + 0x2000 || (bytes.Length - 64) % 0x2000 != 0) return (Result.Unreadable, Path.GetFileName(path));
        var code = global::System.Text.Encoding.ASCII.GetString(bytes, 0, 4);
        var maker = global::System.Text.Encoding.ASCII.GetString(bytes, 4, 2);
        var name = global::System.Text.Encoding.ASCII.GetString(bytes, 8, 32).TrimEnd('\0');
        if (!code.All(char.IsAsciiLetterOrDigit) || name.Length == 0) return (Result.Unreadable, Path.GetFileName(path));
        var region = code[3] switch
        {
            'J' => "JAP",
            'P' or 'D' or 'F' or 'S' or 'I' or 'U' or 'X' or 'Y' or 'H' => "EUR",
            _ => "USA",
        };
        var card = AppPaths.Ensure(Path.Combine(AppPaths.Saves, "User", "GC", region, "Card A"));
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        var target = Path.Combine(card, $"{maker}-{code}-{safe}.gci");
        // Dolphin reads every .gci in the card; two of one save file would clash, so the old one steps aside.
        foreach (var old in Directory.EnumerateFiles(card, "*.gci"))
        {
            try
            {
                var head = new byte[40];
                using (var stream = File.OpenRead(old)) stream.ReadExactly(head);
                if (head.AsSpan(0, 6).SequenceEqual(bytes.AsSpan(0, 6)) && head.AsSpan(8, 32).SequenceEqual(bytes.AsSpan(8, 32)))
                    File.Move(old, old + ".bak", overwrite: true);
            }
            catch (Exception) { }
        }
        AtomicFile.Write(target, bytes);
        return (Result.Save, name);
    }

    /// Consoles whose cores keep their saves in the save memory Kestrel Lab stores; the others (GameCube, PS2, PSP,
    /// Saturn, Dreamcast, 3DS and the separate emulators) keep memory cards of their own.
    public static bool TakesSaves(GameSystem system) => system is not (GameSystem.gamecube or GameSystem.wii
        or GameSystem.ps2 or GameSystem.psp or GameSystem.saturn or GameSystem.dreamcast or GameSystem.n3ds
        or GameSystem.wiiu or GameSystem.vita or GameSystem.xbox360 or GameSystem.xbox or GameSystem.ps3 or GameSystem.iphoneOS
        or GameSystem.nintendoSwitch or GameSystem.nintendoSwitch2);

    /// The file's name without the save or state ending ("Game (USA).state.auto" → "Game (USA)").
    private static string Stem(string path)
    {
        var name = Path.GetFileName(path);
        var state = StateName().Match(name);
        return state.Success ? name[..state.Index] : Path.GetFileNameWithoutExtension(name);
    }

    /// The game a save or state belongs to: the game file with the same name first, then the title.
    public static Game? Match(string path, IReadOnlyList<Game> games)
    {
        var stem = Stem(path);
        var exact = games.Where(game => string.Equals(Path.GetFileNameWithoutExtension(game.Path), stem, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1) return exact[0];
        return Manuals.Match(stem + ".x", games);
    }

    /// What happened to one file, for the toast.
    public enum Result { Save, State, NoGame, WrongConsole, Kept, Unreadable }

    /// Brings one save or state in. `replace`: a save the player handed over replaces the game's current one (kept
    /// as a .bak beside it); a file found while reading a folder only fills a game that has none yet.
    public static (Result result, Game? game) Import(string path, IReadOnlyList<Game> games, bool replace)
    {
        if (Match(path, games) is not Game game) return (Result.NoGame, null);
        if (IsState(path))
        {
            if (!game.System.SupportsSaveStates()) return (Result.WrongConsole, game);
            if (!replace && SaveStateStore.Timeline(game.Id).Count > 0) return (Result.Kept, game);
            var state = Unwrap(File.ReadAllBytes(path));
            if (state == null) return (Result.Unreadable, game);
            return SaveStateStore.Write(state, null, game.Id) != null ? (Result.State, game) : (Result.Unreadable, game);
        }
        if (!TakesSaves(game.System)) return (Result.WrongConsole, game);
        var target = Path.Combine(AppPaths.Saves, game.Id.ToString().ToUpperInvariant() + ".sav");
        if (File.Exists(target))
        {
            if (!replace) return (Result.Kept, game);
            File.Copy(target, target + ".bak", overwrite: true);
        }
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0) return (Result.Unreadable, game);
        AtomicFile.Write(target, bytes);
        return (Result.Save, game);
    }

    /// Whether a save the player hands over for one game (from its page, or dropped on it while it plays) fits it: null
    /// when it does, otherwise why not. GameCube games take .gci files, which go in Dolphin's memory card; the other
    /// consoles with a memory card of their own don't take save files.
    public static string? Problem(Game game, string path)
    {
        if (game.System == GameSystem.gamecube) return IsGci(path) ? null : "GameCube saves are .gci files";
        if (!TakesSaves(game.System)) return $"{game.System.Name()} saves are kept in the emulator's own storage";
        var size = new FileInfo(path).Length;
        if (game.System == GameSystem.ps1) return size == 128 * 1024 ? null : "That isn't a PlayStation memory card (128 KB)";
        var target = EmulatorSession.BatteryFile(game);
        return size == 0 || size > 128L << 20 || File.Exists(target) && new FileInfo(target).Length != size
            ? "That save is a different size from this game's" : null;
    }

    /// Puts a save that fits (`Problem`) in place of the game's own, which is kept beside it (.before-import; a
    /// GameCube save of the same game as .gci.bak). Only while the game is closed: a running emulator writes its own.
    public static void Replace(Game game, string path)
    {
        if (IsGci(path))
        {
            if (ImportGci(path).result != Result.Save) throw new InvalidDataException("That isn't a GameCube save Kestrel Lab can read");
            return;
        }
        var target = EmulatorSession.BatteryFile(game);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (File.Exists(target)) File.Copy(target, target + ".before-import", overwrite: true);
        AtomicFile.Write(target, File.ReadAllBytes(path));
    }

    /// A save state file's core data (Kestrel Lab's, the iPhone app's or RetroArch's), or null.
    public static byte[]? ReadState(string path) => Unwrap(File.ReadAllBytes(path));

    /// A state's core data. Kestrel Lab's and the iPhone app's own states are taken as they are (packed ones
    /// included); RetroArch 1.17 and later wrap theirs ("RASTATE", then tagged blocks), and the "MEM " block is the
    /// core's data.
    private static byte[]? Unwrap(byte[] file)
    {
        if (file.Length == 0) return null;
        if (file.AsSpan(0, Math.Min(4, file.Length)).SequenceEqual("TXL4"u8)) return AppleLz4.Decode(file.AsSpan(4));
        if (file.AsSpan(0, Math.Min(4, file.Length)).SequenceEqual("TXLZ"u8)) return Kestrel.Emulation.AppleLzfse.Decode(file.AsSpan(4)); // older iPhone builds
        if (file.Length < 16 || !file.AsSpan(0, 7).SequenceEqual("RASTATE"u8)) return file;
        var at = 8;
        while (at + 8 <= file.Length)
        {
            var tag = file.AsSpan(at, 4);
            var size = BitConverter.ToInt32(file, at + 4);
            at += 8;
            if (size < 0 || at + size > file.Length) return null;
            if (tag.SequenceEqual("MEM "u8)) return file.AsSpan(at, size).ToArray();
            if (tag.SequenceEqual("END "u8)) break;
            at += (size + 7) & ~7;
        }
        return null;
    }
}
