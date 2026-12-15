using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Kestrel.Emulation;

namespace Kestrel.Models;

/// Settings › Data › Import saves (the iPhone's SaveImport.swift): saves made by other emulators (RetroArch, Delta,
/// mGBA, Snes9x, DuckStation, ePSXe, melonDS, DeSmuME, Mupen64Plus, Dolphin, PPSSPP, PCSX2, AetherSX2, Citra, Azahar,
/// Ryujinx, yuzu), from files, a folder or a .zip, looked through, matched to library games and put in place.
///
/// Where each save goes on this PC:
///   - Cartridge saves (.sav, .srm, .sa1) become the game's battery save (Saves\<game id>.sav), the same raw bytes.
///   - DS saves also go in the usual DS core's own file (OnlinePlay.DsLegacySave). A DeSmuME .dsv loses its footer; a
///     save whose size isn't a power of two is trimmed or padded to one, as melonDS sizes the save memory by the file.
///   - Nintendo 64: Mupen64Plus-Next keeps one combined save (EEPROM, four controller paks, SRAM, FlashRAM, in that
///     order), as RetroArch's .srm. Standalone Mupen64Plus' .eep, .mpk, .sra and .fla are put in their place in it.
///   - PlayStation: memory card 1 is the battery save (128 KB). DexDrive (.gme), Connectix (.vgs) and PSP (.vmp)
///     headers are removed.
///   - PS2: a .ps2 card becomes PCSX2's slot 1 card (System\pcsx2\memcards), which every PS2 game shares.
///   - GameCube: a .gci goes into Dolphin's GCI folder for the game's region, card A (ImportGci).
///   - PSP: a SAVEDATA folder goes to Saves\PSP\SAVEDATA.
///   - 3DS: a Citra/Azahar save folder (title/00040000/<id>/data) replaces the game's save in Azahar's sdmc.
///   - Switch: Ryujinx's and yuzu's save folders hold the same files, copied into the folder the game made on this PC
///     (Ryujinx's bis\user\save\<n>\0, found by its owner record). A game that hasn't made one yet is skipped.
///
/// Every save that would be replaced is zipped into Save Backups first ("Before save import …"), and nothing is
/// replaced without the player confirming it.
public static partial class SaveImport
{
    public enum N64Part { Eeprom, Mempak, Sram, Flash }

    public enum KindType { Battery, Dsv, N64Combined, N64, Ps1Card, Ps2Card, Gci, Psp, SwitchSave, N3ds }

    /// What a found save is: its type and what was read from it (an N64 part, a PS1 card's header length, a game ID).
    public sealed record SaveKind(KindType Type)
    {
        public N64Part Part { get; init; }
        public int Header { get; init; }
        /// A GameCube game ID, or the PSP game ID that starts a save folder's name.
        public string Id { get; init; } = "";
        public ulong Program { get; init; }
        /// A Switch save's owner, as "<program>-<type>-<index>".
        public string Key { get; init; } = "";
        public string From { get; init; } = "";
        public ulong TitleId { get; init; }

        /// Saves matched by an ID rather than a file name.
        public bool MatchesById => Type is KindType.Gci or KindType.Psp or KindType.SwitchSave or KindType.N3ds;

        /// Saves that live in the console's own storage, so they can go in without the game in the library.
        public bool ConsoleWide => Type is KindType.Psp or KindType.N3ds;

        public string Summary => Type switch
        {
            KindType.Battery => "Cartridge save",
            KindType.Dsv => "DeSmuME save (.dsv), its footer removed",
            KindType.N64Combined => "Nintendo 64 save (RetroArch, Mupen64Plus-Next)",
            KindType.N64 => Part switch
            {
                N64Part.Eeprom => "Nintendo 64 EEPROM (.eep), put in the game's combined save",
                N64Part.Mempak => "Nintendo 64 controller pak (.mpk), put in the game's combined save",
                N64Part.Sram => "Nintendo 64 SRAM (.sra), put in the game's combined save",
                _ => "Nintendo 64 FlashRAM (.fla), put in the game's combined save",
            },
            KindType.Ps1Card => Header switch
            {
                0 => "PlayStation memory card",
                64 => "PlayStation memory card, Connectix header removed",
                128 => "PlayStation memory card, PSP header removed",
                _ => "PlayStation memory card, DexDrive header removed",
            },
            KindType.Ps2Card => "PS2 memory card, for PCSX2's slot 1 (shared by every PS2 game)",
            KindType.Gci => $"GameCube save ({Id}), for Dolphin's memory card folder",
            KindType.Psp => $"PSP save folder ({Id})",
            KindType.SwitchSave => $"Switch save from {From} ({Program:X16})",
            _ => $"3DS save ({TitleId:X16})",
        };
    }

    public enum MatchConfidence { Sure, Unsure, None }

    /// One save found in what the player picked, with a copy of it in the scan's staging folder.
    public sealed class Candidate
    {
        /// Its path inside what was picked, for the list.
        public required string Name { get; init; }
        /// The staged copy: a file, or a folder for PSP, Switch and 3DS saves.
        public required string Staged { get; init; }
        public required SaveKind Kind { get; init; }
        /// Consoles whose games it can belong to.
        public required HashSet<GameSystem> Systems { get; init; }
        /// The best match in the library.
        public Guid? Suggestion { get; set; }
        public MatchConfidence Confidence { get; set; } = MatchConfidence.None;
        /// Why it can't be imported, when it can't.
        public string? Problem { get; set; }
        /// The game it goes to (saves matched by name). Set for a sure match; the player confirms an unsure one.
        public Guid? GameId { get; set; }
        /// Whether it goes in (saves matched by ID).
        public bool Include { get; set; }

        public bool Chosen => Problem == null && (Kind.MatchesById ? Include : GameId != null);
    }

    public sealed class ScanResult
    {
        public List<Candidate> Candidates { get; } = new();
        /// Files looked at that aren't saves Kestrel Lab can import.
        public int Ignored { get; set; }
        /// Holds the staged copies; removed with Discard.
        public string Staging { get; init; } = "";
    }

    public sealed class ImportProblem(string message) : Exception(message);

    /// Consoles whose saves are the core's battery memory as a raw file. PlayStation and Nintendo 64 saves are told
    /// apart by their contents; the Saturn and Sega CD keep theirs in the cores' own formats.
    private static readonly HashSet<GameSystem> BatterySystems = new()
    {
        GameSystem.gb, GameSystem.gbc, GameSystem.gba, GameSystem.nes, GameSystem.snes, GameSystem.pcEngine, GameSystem.wonderSwan,
        GameSystem.virtualBoy, GameSystem.jaguar, GameSystem.genesis, GameSystem.sg1000, GameSystem.masterSystem, GameSystem.gameGear,
        GameSystem.colecoVision, GameSystem.pcfx, GameSystem.nds,
    };

    private const int N64Size = 0x48800;
    private const int N64Mempak = 0x800;
    private const int N64Sram = 0x20800;
    private const int N64Flash = 0x28800;
    private const int Ps1CardSize = 128 << 10;
    private const long MaxFile = 72L << 20;
    private static readonly byte[] DsvMarker = "|<--Snip above here to create a raw sav by excluding this DeSmuME savedata footer:"u8.ToArray();
    private static readonly byte[] DsvEnd = "|-DESMUME SAVE-|"u8.ToArray();
    private static readonly byte[] Ps2Magic = "Sony PS2 Memory Card Format "u8.ToArray();
    private static readonly long[] Ps2Sizes = { 8_388_608, 8_650_752, 17_301_504, 34_603_008, 69_206_016 };

    private static readonly HashSet<string> ScanExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "sav", "srm", "sa1", "dsv", "eep", "sra", "fla", "mpk", "mcr", "mcd", "mc", "gme", "vmp", "vgs", "ddf", "vm1", "psm", "gci", "ps2",
    };

    [GeneratedRegex(@"^[A-Z]{4}[0-9]{5}")]
    private static partial Regex PspFolder();

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Tags();

    [GeneratedRegex(@"_[12]$")]
    private static partial Regex CardNumber();

    private static string StagingRoot => Path.Combine(AppPaths.Root, "Save import (staging)");

    // MARK: Scanning

    /// Looks through the picked files, folders and zips for saves, copies each into a staging folder in the data folder
    /// and matches it to a game. Off the UI thread.
    public static ScanResult Scan(IEnumerable<string> picked, IReadOnlyList<Game> library)
    {
        // Only one scan is kept at a time: anything an earlier one left goes.
        try { if (Directory.Exists(StagingRoot)) Directory.Delete(StagingRoot, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("save import: " + error.Message); }
        var staging = Path.Combine(StagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var scan = new ScanResult { Staging = staging };
        var budget = 50_000;
        foreach (var path in picked)
        {
            if (Directory.Exists(path))
                Walk(path, Path.GetFileName(path.TrimEnd('\\', '/')), 0, ref budget, scan);
            else if (File.Exists(path) && Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var folder = Path.Combine(staging, "zip-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                ZipFile.ExtractToDirectory(path, folder);
                Walk(folder, Path.GetFileName(path), 0, ref budget, scan);
            }
            else if (File.Exists(path)) Consider(path, Path.GetFileName(path), scan);
        }
        Match(scan.Candidates, library);
        return scan;
    }

    public static void Discard(ScanResult scan)
    {
        try { if (Directory.Exists(scan.Staging)) Directory.Delete(scan.Staging, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("save import: " + error.Message); }
    }

    private static bool IsHex(string text, int count) => text.Length == count && text.All(Uri.IsHexDigit);

    private static void Walk(string folder, string relative, int depth, ref int budget, ScanResult scan)
    {
        var info = new DirectoryInfo(folder);
        var name = info.Name;
        if (depth > 12 || name == "__MACOSX") return;
        if (depth > 0 && info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        var children = info.EnumerateFileSystemInfos().Where(c => !c.Name.StartsWith('.')).ToList();
        var names = children.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var parent = info.Parent;

        // PSP: a SAVEDATA folder holds one folder per save, named after the game ID (ULUS10041DATA00), with PARAM.SFO.
        if (names.Any(n => n.Equals("PARAM.SFO", StringComparison.OrdinalIgnoreCase)) && PspFolder().IsMatch(name))
        {
            Stage(folder, relative, new SaveKind(KindType.Psp) { Id = name[..9] }, new HashSet<GameSystem> { GameSystem.psp }, scan);
            return;
        }
        // Ryujinx: bis/user/save/<number>/ holds ExtraData0/1, which names the owner, and the committed save in 0.
        if (names.Contains("0") && (names.Contains("ExtraData0") || names.Contains("ExtraData1")))
        {
            if (SwitchOwner(folder) is { } owner)
                Stage(Path.Combine(folder, "0"), relative, new SaveKind(KindType.SwitchSave) { Key = owner.Key, Program = owner.Program, From = "Ryujinx" },
                    new HashSet<GameSystem> { GameSystem.nintendoSwitch }, scan);
            else scan.Ignored++;
            return;
        }
        // yuzu (and its successors): nand/user/save/0000000000000000/<user ID>/<title ID>/ holds the save's files.
        if (IsHex(name, 16) && parent != null && IsHex(parent.Name, 32)
            && ulong.TryParse(name, NumberStyles.HexNumber, null, out var program) && program != 0)
        {
            Stage(folder, relative, new SaveKind(KindType.SwitchSave) { Key = $"{program:x16}-1-0", Program = program, From = "yuzu" },
                new HashSet<GameSystem> { GameSystem.nintendoSwitch }, scan);
            return;
        }
        // Citra and Azahar: sdmc/Nintendo 3DS/<id0>/<id1>/title/00040000/<title>/data/ holds 00000001.
        if (name.Equals("data", StringComparison.OrdinalIgnoreCase) && parent != null && IsHex(parent.Name, 8) && parent.Parent is { } high
            && high.Name.ToLowerInvariant() is "00040000" or "00040002"
            && ulong.TryParse(parent.Name, NumberStyles.HexNumber, null, out var low) && ulong.TryParse(high.Name, NumberStyles.HexNumber, null, out var top))
        {
            Stage(folder, relative, new SaveKind(KindType.N3ds) { TitleId = top << 32 | low }, new HashSet<GameSystem> { GameSystem.n3ds }, scan);
            return;
        }

        foreach (var child in children.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            if (--budget <= 0) return;
            if (child.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var path = relative + "/" + child.Name;
            if (child is DirectoryInfo) Walk(child.FullName, path, depth + 1, ref budget, scan);
            else Consider(child.FullName, path, scan);
        }
    }

    /// Copies a save folder into staging, refusing links: one could point anywhere on the PC.
    private static void Stage(string folder, string relative, SaveKind kind, HashSet<GameSystem> systems, ScanResult scan)
    {
        if (!Directory.Exists(folder)
            || Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Any(p => File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)))
        {
            scan.Ignored++;
            return;
        }
        var copy = Path.Combine(scan.Staging, Guid.NewGuid().ToString("N"), new DirectoryInfo(folder).Name);
        CopyFolder(folder, copy);
        scan.Candidates.Add(new Candidate { Name = relative, Staged = copy, Kind = kind, Systems = systems });
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var directory in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, directory)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
    }

    private static byte[] Read(string path, long offset, int count)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (offset >= stream.Length) return Array.Empty<byte>();
        stream.Position = offset;
        var buffer = new byte[(int)Math.Min(count, stream.Length - offset)];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0) break;
            read += n;
        }
        return read == buffer.Length ? buffer : buffer[..read];
    }

    /// Where a PlayStation memory card starts in a file: after no header, a Connectix (64 bytes), PSP (128 bytes) or
    /// DexDrive (3904 bytes) header. Null when the file isn't one.
    private static int? Ps1CardOffset(byte[] head, long size)
    {
        foreach (var offset in new[] { 0, 64, 128, 3904 })
            if (size == offset + Ps1CardSize && head.Length >= offset + 2 && head[offset] == 0x4D && head[offset + 1] == 0x43) return offset; // "MC"
        return null;
    }

    private static void Consider(string file, string relative, ScanResult scan)
    {
        var ext = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
        if (!ScanExtensions.Contains(ext)) { scan.Ignored++; return; }
        var size = new FileInfo(file).Length;
        if (size <= 0 || size > MaxFile) { scan.Ignored++; return; }
        var head = Read(file, 0, 0x1000);

        SaveKind? kind = null;
        var systems = new HashSet<GameSystem>();
        switch (ext)
        {
            case "eep" when size <= 0x800: kind = new SaveKind(KindType.N64) { Part = N64Part.Eeprom }; break;
            case "sra" when size <= 0x8000: kind = new SaveKind(KindType.N64) { Part = N64Part.Sram }; break;
            case "fla" when size == 0x20000: kind = new SaveKind(KindType.N64) { Part = N64Part.Flash }; break;
            case "mpk" when size is 0x8000 or 0x20000: kind = new SaveKind(KindType.N64) { Part = N64Part.Mempak }; break;
            case "gci":
                if (head.Length >= 64 && size >= 64 + 8192 && head.Take(6).All(b => b is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'Z'))
                {
                    kind = new SaveKind(KindType.Gci) { Id = Encoding.ASCII.GetString(head, 0, 6) };
                    systems.Add(GameSystem.gamecube);
                }
                break;
            case "ps2":
                kind = new SaveKind(KindType.Ps2Card);
                break;
            case "mcd" when head.AsSpan().StartsWith(Ps2Magic):
                kind = new SaveKind(KindType.Ps2Card);
                break;
            default:
                if (Ps1CardOffset(head, size) is int offset) kind = new SaveKind(KindType.Ps1Card) { Header = offset };
                else if (ext is "sav" or "srm" && size == N64Size) kind = new SaveKind(KindType.N64Combined);
                else if (ext == "dsv" || (ext == "sav" && Read(file, Math.Max(0, size - DsvEnd.Length), DsvEnd.Length).AsSpan().SequenceEqual(DsvEnd)))
                    kind = new SaveKind(KindType.Dsv);
                else if (ext is "sav" or "srm" or "sa1" && size <= 16 << 20) kind = new SaveKind(KindType.Battery);
                break;
        }
        if (kind == null) { scan.Ignored++; return; }
        switch (kind.Type)
        {
            case KindType.Battery: systems.UnionWith(BatterySystems); break;
            case KindType.Dsv: systems.Add(GameSystem.nds); break;
            case KindType.N64 or KindType.N64Combined: systems.Add(GameSystem.n64); break;
            case KindType.Ps1Card: systems.Add(GameSystem.ps1); break;
            case KindType.Ps2Card: systems.Add(GameSystem.ps2); break;
        }
        var copy = Path.Combine(scan.Staging, Guid.NewGuid().ToString("N"), Path.GetFileName(file));
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(file, copy);
        scan.Candidates.Add(new Candidate { Name = relative, Staged = copy, Kind = kind, Systems = systems });
    }

    // MARK: Matching

    /// Words of a name, without tags in brackets: "Super Mario World (USA) [!]" → super, mario, world.
    private static List<string> Words(string name) =>
        Regex.Split(Tags().Replace(name.ToLowerInvariant(), " "), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToList();

    /// How well a save's file name matches a game: 1 for the same file name, 0.95 for the same words, otherwise the share
    /// of words in common.
    public static double Score(string save, Game game)
    {
        save = Path.GetFileNameWithoutExtension(save);
        // DuckStation's per-game cards: "<game>_1.mcd", "<game>_2.mcd".
        save = CardNumber().Replace(save, "");
        var names = new[] { Path.GetFileNameWithoutExtension(game.Path), game.Title, game.DisplayTitle }.Where(n => !string.IsNullOrEmpty(n)).ToList();
        if (names.Any(n => string.Equals(n, save, StringComparison.OrdinalIgnoreCase))) return 1;
        var saveWords = Words(save);
        if (saveWords.Count == 0) return 0;
        var small = new[] { "the", "a", "of" };
        var best = 0.0;
        foreach (var name in names)
        {
            var gameWords = Words(name);
            if (gameWords.SequenceEqual(saveWords)) return 0.95;
            var a = saveWords.Except(small).ToHashSet();
            var b = gameWords.Except(small).ToHashSet();
            if (a.Count == 0 || b.Count == 0) continue;
            best = Math.Max(best, 2.0 * a.Intersect(b).Count() / (a.Count + b.Count));
        }
        return best;
    }

    private static ulong? Hex(string? text) => text != null && ulong.TryParse(text, NumberStyles.HexNumber, null, out var value) ? value : null;

    private static void Match(List<Candidate> candidates, IReadOnlyList<Game> library)
    {
        // IDs are read from the games' files only for the consoles that have a save to match.
        var needed = candidates.Where(c => c.Kind.MatchesById).SelectMany(c => c.Systems).ToHashSet();
        var ids = new Dictionary<Guid, string>();
        foreach (var game in library.Where(g => needed.Contains(g.System)))
        {
            try { if (ConsoleSaves.GameId(game) is string id) ids[game.Id] = id; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { Log.Write("save import: " + error.Message); }
        }

        foreach (var candidate in candidates)
        {
            var games = library.Where(g => candidate.Systems.Contains(g.System)).ToList();
            if (candidate.Kind.MatchesById)
            {
                var kind = candidate.Kind;
                var found = kind.Type switch
                {
                    KindType.Gci => games.Where(g => string.Equals(ids.GetValueOrDefault(g.Id), kind.Id, StringComparison.OrdinalIgnoreCase)).ToList(),
                    KindType.Psp => games.Where(g => ids.GetValueOrDefault(g.Id) is { Length: > 0 } id && kind.Id.StartsWith(id, StringComparison.OrdinalIgnoreCase)).ToList(),
                    KindType.SwitchSave => games.Where(g => Hex(ids.GetValueOrDefault(g.Id)) is ulong id && (id & ~0x1FFFUL) == (kind.Program & ~0x1FFFUL)).ToList(),
                    KindType.N3ds => games.Where(g => Hex(ids.GetValueOrDefault(g.Id)) == kind.TitleId).ToList(),
                    _ => new List<Game>(),
                };
                candidate.Suggestion = found.FirstOrDefault()?.Id;
                if (found.Count == 1)
                {
                    candidate.Confidence = MatchConfidence.Sure;
                    candidate.Include = true;
                }
                // Two copies of the game, or a console-wide save without its game: the player decides.
                else if (found.Count > 0 || kind.ConsoleWide) candidate.Confidence = MatchConfidence.Unsure;
                else candidate.Problem = "No game with this ID is in your library. Add the game, then import again.";
                continue;
            }
            var scored = games.Select(g => (Game: g, Score: Score(Path.GetFileName(candidate.Staged), g))).OrderByDescending(s => s.Score).ToList();
            if (scored.Count == 0 || scored[0].Score < 0.5)
            {
                if (games.Count == 0) candidate.Problem = "None of your games can use this save.";
                continue;
            }
            candidate.Suggestion = scored[0].Game.Id;
            if (scored[0].Score >= 0.95 && scored.Count(s => s.Score >= 0.95) == 1)
            {
                candidate.Confidence = MatchConfidence.Sure;
                candidate.GameId = scored[0].Game.Id;
            }
            else candidate.Confidence = MatchConfidence.Unsure;
        }
    }

    // MARK: Preparing

    /// A save the player chose and the game it goes to (null only for a console-wide save without its game).
    public sealed record Selection(Candidate Candidate, Game? Game);

    /// A save ready to go in: what it replaces (backed up first) and how it is put in place.
    public sealed record ReadySave(string Name, string Game, bool Replaces, List<string> Backups, Action Apply);

    public sealed class Prepared
    {
        public List<ReadySave> Items { get; } = new();
        public List<(string Name, string Reason)> Skipped { get; } = new();
        public List<ReadySave> Replacing => Items.Where(r => r.Replaces).ToList();
    }

    /// Converts the chosen saves and works out what each replaces; writes nothing. Off the UI thread.
    public static Prepared Prepare(IReadOnlyList<Selection> selections)
    {
        var prepared = new Prepared();
        // Nintendo 64 saves for one game are combined into one file.
        var n64 = new Dictionary<Guid, (Game Game, List<Candidate> Parts)>();
        foreach (var (candidate, game) in selections)
        {
            try
            {
                if (game == null)
                {
                    if (candidate.Kind.Type == KindType.Psp) prepared.Items.Add(PreparePsp(candidate, candidate.Kind.Id));
                    else if (candidate.Kind.Type == KindType.N3ds) prepared.Items.Add(Prepare3ds(candidate, candidate.Kind.TitleId.ToString("X16")));
                    continue;
                }
                switch (candidate.Kind.Type)
                {
                    case KindType.N64 or KindType.N64Combined:
                        if (!n64.TryGetValue(game.Id, out var group)) n64[game.Id] = group = (game, new List<Candidate>());
                        group.Parts.Add(candidate);
                        break;
                    case KindType.Battery or KindType.Dsv or KindType.Ps1Card: prepared.Items.Add(PrepareBattery(candidate, game)); break;
                    case KindType.Ps2Card: prepared.Items.Add(PreparePs2(candidate, game)); break;
                    case KindType.Gci: prepared.Items.Add(PrepareGci(candidate, game)); break;
                    case KindType.Psp: prepared.Items.Add(PreparePsp(candidate, game.DisplayTitle)); break;
                    case KindType.N3ds: prepared.Items.Add(Prepare3ds(candidate, game.DisplayTitle)); break;
                    case KindType.SwitchSave: prepared.Items.Add(PrepareSwitch(candidate, game)); break;
                }
            }
            catch (Exception error) when (error is ImportProblem or IOException or UnauthorizedAccessException)
            {
                prepared.Skipped.Add((candidate.Name, error.Message));
            }
        }
        foreach (var (game, parts) in n64.Values) PrepareN64(parts, game, prepared);
        return prepared;
    }

    private static byte[] Contents(string path, long limit = MaxFile)
    {
        var size = new FileInfo(path).Length;
        if (size == 0 || size > limit) throw new ImportProblem("This save is empty or too large.");
        return File.ReadAllBytes(path);
    }

    private static void Write(List<(byte[] Data, string Path)> targets)
    {
        foreach (var (data, path) in targets)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            AtomicFile.Write(path, data);
        }
    }

    /// A DS save as melonDS opens it: no DeSmuME footer, and a power-of-two size, which is how melonDS picks the save
    /// memory. A few bytes over a size (another emulator's trailer) are trimmed; anything else is padded with 0xFF, the
    /// value of erased memory.
    public static byte[] DsSave(byte[] data)
    {
        var raw = data;
        var marker = raw.AsSpan().IndexOf(DsvMarker);
        if (marker >= 0) raw = raw[..marker];
        else if (raw.Length > 122 && raw.AsSpan(raw.Length - DsvEnd.Length).SequenceEqual(DsvEnd)) raw = raw[..^122];
        var count = raw.Length;
        if (count == 0 || (count & (count - 1)) == 0) return raw;
        var floor = 1 << System.Numerics.BitOperations.Log2((uint)count);
        if (floor >= 512 && count - floor <= 1024) return raw[..floor];
        var padded = new byte[floor * 2];
        Array.Fill(padded, (byte)0xFF);
        raw.CopyTo(padded, 0);
        return padded;
    }

    private static ReadySave PrepareBattery(Candidate candidate, Game game)
    {
        var data = Contents(candidate.Staged, 16 << 20);
        var battery = EmulatorSession.BatteryFile(game);
        var targets = new List<(byte[] Data, string Path)>();
        switch (game.System)
        {
            case GameSystem.ps1:
                if (candidate.Kind.Type != KindType.Ps1Card || data.Length != candidate.Kind.Header + Ps1CardSize)
                    throw new ImportProblem("This isn't a PlayStation memory card.");
                targets.Add((data[candidate.Kind.Header..], battery));
                break;
            case GameSystem.nds:
                data = DsSave(data);
                // melonDS DS reads the battery save; melonDS keeps its own file, which the game's start brings up to date
                // from the newer of the two (EmulatorSession.BridgeDsSave).
                targets.Add((data, battery));
                targets.Add((data, OnlinePlay.DsLegacySave(game.Path)));
                // DeSmuME keeps a .dsv of its own: updated only when one of the same size is there, whose footer is kept.
                var dsv = Path.Combine(AppPaths.Saves, "desmume_libretro", game.Id.ToString().ToUpperInvariant(), Path.GetFileNameWithoutExtension(game.Path) + ".dsv");
                if (File.Exists(dsv))
                {
                    var old = File.ReadAllBytes(dsv);
                    var at = old.AsSpan().IndexOf(DsvMarker);
                    if (at == data.Length) targets.Add((data.Concat(old[at..]).ToArray(), dsv));
                }
                break;
            default:
                if (!BatterySystems.Contains(game.System) || candidate.Kind.Type != KindType.Battery)
                    throw new ImportProblem("This save is for another console.");
                targets.Add((data, battery));
                break;
        }
        var existing = targets.Select(t => t.Path).Where(File.Exists).ToList();
        return new ReadySave(candidate.Name, game.DisplayTitle, existing.Count > 0, existing, () => Write(targets));
    }

    private static void PrepareN64(List<Candidate> parts, Game game, Prepared prepared)
    {
        var target = EmulatorSession.BatteryFile(game);
        var existing = File.Exists(target) ? File.ReadAllBytes(target) : null;
        // Without a full save, only what comes first can be written: the core keeps its own formatted memory past the end
        // of a shorter file (LoadBattery copies what there is).
        var partial = false;
        var used = new List<string>();
        byte[] buffer;
        var combined = parts.LastOrDefault(c => c.Kind.Type == KindType.N64Combined);
        byte[]? whole = null;
        if (combined != null) { try { whole = Contents(combined.Staged); } catch (Exception error) when (error is ImportProblem or IOException) { } }
        if (combined != null && whole is { Length: N64Size })
        {
            buffer = whole;
            used.Add(combined.Name);
        }
        else if (existing is { Length: N64Size }) buffer = (byte[])existing.Clone();
        else
        {
            buffer = new byte[N64Mempak];
            Array.Fill(buffer, (byte)0xFF); // erased EEPROM
            partial = true;
        }
        foreach (var candidate in parts.Where(c => c.Kind.Type == KindType.N64))
        {
            byte[] data;
            try { data = Contents(candidate.Staged); }
            catch (Exception error) when (error is ImportProblem or IOException) { prepared.Skipped.Add((candidate.Name, "The save couldn't be read.")); continue; }
            var offset = candidate.Kind.Part switch { N64Part.Eeprom => 0, N64Part.Mempak => N64Mempak, N64Part.Sram => N64Sram, _ => N64Flash };
            if (partial)
            {
                if (candidate.Kind.Part is not (N64Part.Eeprom or N64Part.Mempak))
                {
                    prepared.Skipped.Add((candidate.Name, "Play this game once in Kestrel Lab and quit it, then import again: its save has to exist first."));
                    continue;
                }
                if (buffer.Length < offset + data.Length) Array.Resize(ref buffer, offset + data.Length);
            }
            if (offset + data.Length > buffer.Length) { prepared.Skipped.Add((candidate.Name, "The save couldn't be read.")); continue; }
            data.CopyTo(buffer, offset);
            used.Add(candidate.Name);
        }
        if (used.Count == 0) return;
        var result = buffer;
        var replaces = existing != null;
        prepared.Items.Add(new ReadySave(string.Join(", ", used), game.DisplayTitle, replaces, replaces ? new List<string> { target } : new List<string>(),
            () => Write(new List<(byte[], string)> { (result, target) })));
    }

    private static ReadySave PreparePs2(Candidate candidate, Game game)
    {
        var size = new FileInfo(candidate.Staged).Length;
        // 8 MB cards with ECC (PCSX2, AetherSX2, NetherSX2), larger ones, or 8 MB without ECC.
        if (!Read(candidate.Staged, 0, Ps2Magic.Length).AsSpan().SequenceEqual(Ps2Magic) || !Ps2Sizes.Contains(size))
            throw new ImportProblem("This isn't a PS2 memory card.");
        var cards = Path.Combine(AppPaths.Root, "System", "pcsx2", "memcards");
        var names = Directory.Exists(cards) ? Directory.EnumerateFiles(cards).Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.Ordinal).ToList() : new List<string>();
        var slot1 = names.FirstOrDefault(n => n.Equals("Mcd001.ps2", StringComparison.OrdinalIgnoreCase))
            ?? names.FirstOrDefault(n => n.StartsWith("mcd001.", StringComparison.OrdinalIgnoreCase)) ?? "Mcd001.ps2";
        var target = Path.Combine(cards, slot1);
        var replaces = File.Exists(target);
        var data = Contents(candidate.Staged);
        return new ReadySave(candidate.Name, game.DisplayTitle + " (PS2 memory card 1)", replaces, replaces ? new List<string> { target } : new List<string>(),
            () => Write(new List<(byte[], string)> { (data, target) }));
    }

    /// Dolphin's GCI folder for a game code's region (its fourth letter).
    private static string GciRegion(char letter) => letter switch
    {
        'J' => "JAP",
        'P' or 'D' or 'F' or 'S' or 'I' or 'U' or 'X' or 'Y' or 'H' => "EUR",
        _ => "USA",
    };

    private static ReadySave PrepareGci(Candidate candidate, Game game)
    {
        var bytes = File.ReadAllBytes(candidate.Staged);
        if (bytes.Length < 64 + 0x2000 || (bytes.Length - 64) % 0x2000 != 0) throw new ImportProblem("That isn't a GameCube save Kestrel Lab can read.");
        var card = Path.Combine(AppPaths.Saves, "User", "GC", GciRegion((char)bytes[3]), "Card A");
        // The same save of the same game, which the new one replaces (it stays beside as .gci.bak).
        var same = Directory.Exists(card)
            ? Directory.EnumerateFiles(card, "*.gci").Where(old =>
            {
                try
                {
                    var head = Read(old, 0, 40);
                    return head.Length == 40 && head.AsSpan(0, 6).SequenceEqual(bytes.AsSpan(0, 6)) && head.AsSpan(8, 32).SequenceEqual(bytes.AsSpan(8, 32));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
            }).ToList()
            : new List<string>();
        return new ReadySave(candidate.Name, game.DisplayTitle, same.Count > 0, same, () =>
        {
            if (ImportGci(candidate.Staged).result != Result.Save) throw new ImportProblem("That isn't a GameCube save Kestrel Lab can read.");
        });
    }

    /// A folder put in place of another whole; the one it replaces comes back if copying fails.
    private static void ReplaceFolder(string source, string target)
    {
        var aside = target + ".before-import";
        if (Directory.Exists(aside)) Directory.Delete(aside, recursive: true);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var had = Directory.Exists(target);
        if (had) Directory.Move(target, aside);
        try { CopyFolder(source, target); }
        catch
        {
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            if (had) Directory.Move(aside, target);
            throw;
        }
        if (had)
            try { Directory.Delete(aside, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("save import: " + error.Message); }
    }

    private static ReadySave PreparePsp(Candidate candidate, string title)
    {
        var target = Path.Combine(AppPaths.Saves, "PSP", "SAVEDATA", Path.GetFileName(candidate.Staged));
        var replaces = Directory.Exists(target);
        return new ReadySave(candidate.Name, title, replaces, replaces ? new List<string> { target } : new List<string>(),
            () => ReplaceFolder(candidate.Staged, target));
    }

    /// Azahar's title folders in its virtual SD card (sdmc/Nintendo 3DS/<id0>/<id1>/title), or the first one it makes.
    private static List<string> N3dsTitleRoots()
    {
        var sd = Path.Combine(N3dsContent.UserFolder, "sdmc", "Nintendo 3DS");
        var roots = new List<string>();
        if (Directory.Exists(sd))
            foreach (var id0 in Directory.EnumerateDirectories(sd).Where(d => Path.GetFileName(d).Length == 32))
                foreach (var id1 in Directory.EnumerateDirectories(id0).Where(d => Path.GetFileName(d).Length == 32))
                    roots.Add(Path.Combine(id1, "title"));
        if (roots.Count == 0)
        {
            var zeros = new string('0', 32);
            roots.Add(Path.Combine(sd, zeros, zeros, "title"));
        }
        return roots;
    }

    /// The folder holding a 3DS game's save archive files (Azahar: title/00040000/<low>/data/00000001).
    public static string N3dsSaveFolder(ulong titleId)
    {
        var high = ((uint)(titleId >> 32)).ToString("x8");
        var low = ((uint)(titleId & 0xFFFF_FFFF)).ToString("x8");
        var candidates = N3dsTitleRoots().Select(root => Path.Combine(root, high, low, "data", "00000001")).ToList();
        return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
    }

    private static ReadySave Prepare3ds(Candidate candidate, string title)
    {
        var target = N3dsSaveFolder(candidate.Kind.TitleId);
        var replaces = Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any();
        return new ReadySave(candidate.Name, title, replaces, replaces ? new List<string> { target } : new List<string>(), () =>
        {
            // A Citra or Azahar "data" folder holds the archive in 00000001; a folder of the archive's own files is taken as it is.
            var files = Directory.Exists(Path.Combine(candidate.Staged, "00000001")) ? Path.Combine(candidate.Staged, "00000001") : candidate.Staged;
            if (!Directory.EnumerateFileSystemEntries(files).Any(p => !Path.GetFileName(p).StartsWith('.'))) throw new ImportProblem("That folder is empty.");
            ReplaceFolder(files, target);
        });
    }

    private sealed record SwitchOwnerInfo(ulong Program, byte Type, ushort Index)
    {
        public string Key => $"{Program:x16}-{Type}-{Index}";
    }

    /// A Switch save folder's owner from ExtraData0 (or ExtraData1): LibHac's SaveDataAttribute, the program ID first,
    /// the save's type at 0x20 and index at 0x22. Only a game's own save (type 1) and its device save (type 3) count.
    private static SwitchOwnerInfo? SwitchOwner(string folder)
    {
        foreach (var name in new[] { "ExtraData0", "ExtraData1" })
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) continue;
            byte[] data;
            try { data = Read(path, 0, 0x40); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            if (data.Length < 0x40) continue;
            var program = BitConverter.ToUInt64(data, 0);
            var type = data[0x20];
            if (program == 0 || type is not (1 or 3)) return null;
            return new SwitchOwnerInfo(program, type, BitConverter.ToUInt16(data, 0x22));
        }
        return null;
    }

    private static string RyujinxSaves => Path.Combine(AppPaths.Root, "Emulators", "Ryujinx", "bis", "user", "save");

    /// This PC's Ryujinx save folder with the same owner; the one changed last when there are two (two users).
    private static string? SwitchFolder(string key)
    {
        if (!Directory.Exists(RyujinxSaves)) return null;
        return Directory.EnumerateDirectories(RyujinxSaves)
            .Where(folder => Directory.Exists(Path.Combine(folder, "0")) && SwitchOwner(folder)?.Key == key)
            .OrderByDescending(folder => Directory.GetLastWriteTimeUtc(Path.Combine(folder, "0")))
            .FirstOrDefault();
    }

    private static ReadySave PrepareSwitch(Candidate candidate, Game game)
    {
        var folder = SwitchFolder(candidate.Kind.Key)
            ?? throw new ImportProblem("Start this Switch game once on this PC and save in it, then import again.");
        var committed = Path.Combine(folder, "0");
        return new ReadySave(candidate.Name, game.DisplayTitle, true, new List<string> { committed }, () =>
        {
            ReplaceFolder(candidate.Staged, committed);
            // The working copy the game writes to: the next start copies the committed save over it.
            var working = Path.Combine(folder, "1");
            if (Directory.Exists(working)) Directory.Delete(working, recursive: true);
        });
    }

    // MARK: Importing

    public sealed class Report
    {
        public List<string> Imported { get; init; } = new();
        public List<(string Name, string Reason)> Skipped { get; init; } = new();
        /// The zip of the saves that were replaced.
        public string? Backup { get; set; }
    }

    /// Backs up every save about to be replaced, then puts the new ones in place. Nothing is written when the backup
    /// fails. Off the UI thread, with no game running.
    public static Report Commit(Prepared prepared)
    {
        var report = new Report { Skipped = new List<(string, string)>(prepared.Skipped) };
        var backups = prepared.Items.SelectMany(r => r.Backups).Where(p => File.Exists(p) || Directory.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (backups.Count > 0)
        {
            var file = Path.Combine(SaveBackup.Folder, "Before save import " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + ".zip");
            var part = file + ".part";
            try
            {
                using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
                {
                    var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    void Add(string source, string entry)
                    {
                        if (!added.Add(entry)) return;
                        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var output = zip.CreateEntry(entry, CompressionLevel.Optimal).Open();
                        input.CopyTo(output);
                    }
                    for (var index = 0; index < backups.Count; index++)
                    {
                        var path = backups[index];
                        // The path inside the data folder, so the zip shows where each save came from.
                        var relative = Path.GetRelativePath(AppPaths.Root, path).Replace(Path.DirectorySeparatorChar, '/');
                        if (relative.Length == 0 || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                            relative = $"{index}-{Path.GetFileName(path)}";
                        if (File.Exists(path)) Add(path, relative);
                        else
                            foreach (var inner in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                                Add(inner, relative + "/" + Path.GetRelativePath(path, inner).Replace(Path.DirectorySeparatorChar, '/'));
                    }
                }
                File.Move(part, file, overwrite: true);
            }
            finally { if (File.Exists(part)) File.Delete(part); }
            report.Backup = file;
        }

        foreach (var item in prepared.Items)
        {
            try
            {
                item.Apply();
                report.Imported.Add(item.Name + " → " + item.Game);
            }
            catch (Exception error) when (error is ImportProblem or IOException or UnauthorizedAccessException)
            {
                report.Skipped.Add((item.Name, error.Message));
            }
        }
        Log.Write($"save import: {report.Imported.Count} imported, {report.Skipped.Count} skipped");
        return report;
    }

    /// What an import did, for the player.
    public static string Describe(Report report)
    {
        var text = report.Imported.Count == 0 ? "No saves were imported."
            : (report.Imported.Count == 1 ? "Imported 1 save:" : $"Imported {report.Imported.Count} saves:") + "\n" + string.Join("\n", report.Imported);
        if (report.Skipped.Count > 0) text += "\n\nSkipped:\n" + string.Join("\n", report.Skipped.Select(s => s.Name + ": " + s.Reason));
        if (report.Backup != null) text += $"\n\nThe saves that were replaced are in Save Backups ({Path.GetFileName(report.Backup)}).";
        return text;
    }

    // MARK: Check

    /// `--save-import-check <report>` (CI): made-up saves from other emulators in a throwaway data folder, scanned from
    /// loose files and a zip, matched, converted (DS footer, PS1 header, N64 parts) and put in place, with the save they
    /// replace backed up first.
    public static int SelfCheck(string reportPath)
    {
        var lines = new List<string>();
        var failed = false;
        void Expect(bool ok, string what) { lines.Add((ok ? "ok    " : "FAIL  ") + what); failed |= !ok; }
        try
        {
            if (Environment.GetEnvironmentVariable("KESTREL_DATA_FOLDER") is not { Length: > 0 }) throw new InvalidOperationException("needs KESTREL_DATA_FOLDER");
            var root = AppPaths.Root;

            // DS sizes and the DeSmuME footer.
            var raw = Enumerable.Range(0, 8192).Select(i => (byte)i).ToArray();
            var dsv = raw.Concat(DsvMarker).Concat(new byte[30]).Concat(DsvEnd).ToArray();
            Expect(DsSave(dsv).SequenceEqual(raw), "a DeSmuME footer is removed");
            Expect(DsSave(raw.Concat(new byte[16]).ToArray()).SequenceEqual(raw), "a few bytes over a power of two are trimmed");
            var odd = DsSave(new byte[5000]);
            Expect(odd.Length == 8192 && odd[^1] == 0xFF && odd[4999] == 0, "an odd size is padded with 0xFF");

            var source = Path.Combine(root, "import-source");
            var games = Path.Combine(root, "import-games");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(games);
            Game Add(GameSystem system, string file)
            {
                var path = Path.Combine(games, file);
                File.WriteAllBytes(path, new byte[16]);
                return new Game { Title = Path.GetFileNameWithoutExtension(file), System = system, Path = path };
            }
            var gba = Add(GameSystem.gba, "Pokemon Emerald (USA).gba");
            var ps1 = Add(GameSystem.ps1, "Crash Bandicoot (USA).cue");
            var n64 = Add(GameSystem.n64, "Super Mario 64 (USA).z64");
            var library = new List<Game> { gba, ps1, n64 };

            var gbaSave = Path.Combine(source, "Pokemon Emerald (USA).srm");
            File.WriteAllBytes(gbaSave, Enumerable.Repeat((byte)7, 1000).ToArray());
            var gme = new byte[3904 + Ps1CardSize];
            gme[3904] = (byte)'M';
            gme[3905] = (byte)'C';
            gme[^1] = 9;
            var ps1Save = Path.Combine(source, "Crash Bandicoot (USA).gme");
            File.WriteAllBytes(ps1Save, gme);
            // The N64 game already has a combined save here: its EEPROM is replaced, the rest kept.
            Directory.CreateDirectory(Path.GetDirectoryName(EmulatorSession.BatteryFile(n64))!);
            File.WriteAllBytes(EmulatorSession.BatteryFile(n64), Enumerable.Repeat((byte)0x11, N64Size).ToArray());

            // A zip with an N64 EEPROM, a PSP save folder and a 3DS save folder.
            var inside = Path.Combine(root, "import-zip");
            Directory.CreateDirectory(inside);
            File.WriteAllBytes(Path.Combine(inside, "Super Mario 64 (USA).eep"), Enumerable.Repeat((byte)0x22, 0x200).ToArray());
            var psp = Path.Combine(inside, "PSP", "SAVEDATA", "ULUS10041DATA00");
            Directory.CreateDirectory(psp);
            File.WriteAllText(Path.Combine(psp, "PARAM.SFO"), "sfo");
            File.WriteAllText(Path.Combine(psp, "DATA.BIN"), "psp save");
            var zeros = new string('0', 32);
            var n3ds = Path.Combine(inside, "sdmc", "Nintendo 3DS", zeros, zeros, "title", "00040000", "00030700", "data", "00000001");
            Directory.CreateDirectory(n3ds);
            File.WriteAllText(Path.Combine(n3ds, "system"), "3ds save");
            var zipPath = Path.Combine(source, "saves.zip");
            ZipFile.CreateFromDirectory(inside, zipPath);
            File.WriteAllText(Path.Combine(source, "notes.txt"), "not a save");

            var scan = Scan(new[] { zipPath, gbaSave, ps1Save, Path.Combine(source, "notes.txt") }, library);
            Candidate? Find(KindType type) => scan.Candidates.FirstOrDefault(c => c.Kind.Type == type);
            Expect(scan.Candidates.Count == 5 && scan.Ignored == 1, $"five saves found, one other file left out ({scan.Candidates.Count}, {scan.Ignored})");
            Expect(Find(KindType.Battery) is { Confidence: MatchConfidence.Sure } b && b.GameId == gba.Id, "a cartridge save is matched by its name");
            Expect(Find(KindType.Ps1Card) is { Kind.Header: 3904 } p && p.GameId == ps1.Id, "a DexDrive card is found and matched");
            Expect(Find(KindType.N64) is { Kind.Part: N64Part.Eeprom } e && e.GameId == n64.Id, "an N64 EEPROM is found and matched");
            Expect(Find(KindType.Psp) is { Confidence: MatchConfidence.Unsure, Include: false, Kind.Id: "ULUS10041" }, "a PSP save folder without its game waits for the player");
            Expect(Find(KindType.N3ds) is { Kind.TitleId: 0x0004000000030700UL }, "a 3DS save folder is found by its title ID");
            foreach (var console in scan.Candidates.Where(c => c.Kind.ConsoleWide)) console.Include = true;

            var selections = scan.Candidates.Where(c => c.Chosen)
                .Select(c => new Selection(c, library.FirstOrDefault(g => g.Id == (c.Kind.MatchesById ? c.Suggestion : c.GameId)))).ToList();
            var prepared = Prepare(selections);
            Expect(prepared.Items.Count == 5 && prepared.Replacing.Count == 1 && prepared.Skipped.Count == 0,
                $"five saves ready, one of them replacing a save ({prepared.Items.Count}, {prepared.Replacing.Count}, {prepared.Skipped.Count})");
            var report = Commit(prepared);
            Expect(report.Imported.Count == 5 && report.Skipped.Count == 0, "all five imported");

            var gbaBytes = File.ReadAllBytes(EmulatorSession.BatteryFile(gba));
            Expect(gbaBytes.Length == 1000 && gbaBytes[0] == 7, "the cartridge save is the game's battery save");
            var card = File.ReadAllBytes(EmulatorSession.BatteryFile(ps1));
            Expect(card.Length == Ps1CardSize && card[0] == 'M' && card[^1] == 9, "the PS1 card lost its DexDrive header");
            var combined = File.ReadAllBytes(EmulatorSession.BatteryFile(n64));
            Expect(combined.Length == N64Size && combined[0] == 0x22 && combined[0x1FF] == 0x22 && combined[0x200] == 0x11 && combined[^1] == 0x11,
                "the EEPROM went into the combined N64 save");
            Expect(File.ReadAllText(Path.Combine(AppPaths.Saves, "PSP", "SAVEDATA", "ULUS10041DATA00", "DATA.BIN")) == "psp save", "the PSP save is in SAVEDATA");
            Expect(File.ReadAllText(Path.Combine(N3dsSaveFolder(0x0004000000030700UL), "system")) == "3ds save", "the 3DS save is in Azahar's sdmc");
            Expect(report.Backup is string backup && File.Exists(backup) && ZipFile.OpenRead(backup) is var zip && zip.Entries.Any(x => x.FullName.EndsWith(n64.Id.ToString().ToUpperInvariant() + ".sav", StringComparison.Ordinal)),
                "the replaced N64 save was backed up first");
            Discard(scan);
            Expect(!Directory.Exists(scan.Staging), "the staged copies are gone");
        }
        catch (Exception error) { lines.Add("FAIL  " + error); failed = true; }
        lines.Add(failed ? "FAIL" : "PASS");
        File.WriteAllLines(reportPath, lines);
        return failed ? 1 : 0;
    }
}
