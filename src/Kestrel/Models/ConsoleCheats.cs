using System.Globalization;
using System.Text.RegularExpressions;

namespace Kestrel.Models;

/// The cheat formats of the consoles whose cores take cheats through Kestrel Lab's own core patches instead of
/// retro_cheat_set (iOS DolphinCheats, PSPCheats, ThreeDSCheats, DreamcastMemoryCheat): each checks a code strictly,
/// so an entry the core couldn't honour exactly is refused rather than half applied.
public static class ConsoleCheats
{
    private static bool Hex8(string field) => field.Length == 8 && field.All(Uri.IsHexDigit);

    // MARK: GameCube and Wii: Action Replay and Gecko single-address MEM1 writes

    public static uint[]? DolphinWords(string input)
    {
        var fields = input.Split(new[] { ' ', '\t', '\r', '\n', '+' }, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length is < 2 or > 128 || fields.Length % 2 != 0 || !fields.All(Hex8)) return null;
        var words = fields.Select(field => uint.Parse(field, NumberStyles.HexNumber)).ToArray();
        for (var i = 0; i < words.Length; i += 2)
        {
            uint command = words[i], value = words[i + 1];
            uint type = command >> 25, offset = command & 0x01ff_ffff;
            if (type > 2) return null;
            var width = 1u << (int)type;
            if (offset > 0x0180_0000 - width || offset % width != 0) return null;
            if (type == 0 && (offset == 0 || value > 0xff)) return null;
            if (type == 1 && value > 0xffff) return null;
        }
        return words;
    }

    private static string Pairs(uint[] words, string separator = "+") =>
        string.Join(separator, Enumerable.Range(0, words.Length / 2).Select(i => $"{words[i * 2]:X8} {words[i * 2 + 1]:X8}"));

    public static string? DolphinCanonical(string input) => DolphinWords(input) is { } words ? Pairs(words) : null;

    /// Dolphin's GameSettings INI: "$Name" entries under [ActionReplay] or [Gecko].
    public static List<GameCheat> ParseDolphinIni(string text)
    {
        var result = new List<GameCheat>();
        string? name = null;
        var rows = new List<string>();
        var codes = false;
        void Finish()
        {
            if (name != null && DolphinCanonical(string.Join("+", rows)) is string code) result.Add(new GameCheat { Name = name, Code = code });
            name = null;
            rows.Clear();
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                Finish();
                codes = line is "[ActionReplay]" or "[Gecko]";
            }
            else if (codes && line.StartsWith('$'))
            {
                Finish();
                var title = line[1..].Trim();
                name = title.Length == 0 ? null : title;
            }
            else if (codes && name != null && line.Length > 0 && line[0] is not ('*' or '#' or ';')) rows.Add(line);
        }
        Finish();
        return result;
    }

    /// The GameSettings files that apply to a disc, broadest first (Dolphin's own order): "G", "GAL", "GALE01",
    /// "GALE01r1". Read from the copy of Dolphin's Sys folder in the System folder.
    public static List<GameCheat> DolphinLocal(string systemFolder, string discId, int revision)
    {
        var folder = Path.Combine(systemFolder, "dolphin-emu", "Sys", "GameSettings");
        var entries = new List<GameCheat>();
        foreach (var name in new[] { discId[..1], discId[..3], discId, $"{discId}r{revision}" })
        {
            var file = Path.Combine(folder, name + ".ini");
            if (File.Exists(file)) entries.AddRange(ParseDolphinIni(File.ReadAllText(file)));
        }
        // A more specific file can refine a same-named code from a shared regional one.
        var seen = new HashSet<string>();
        return entries.AsEnumerable().Reverse().Where(cheat => seen.Add(cheat.Name)).Reverse().ToList();
    }

    // MARK: PSP: PPSSPP CWCheat writes to user RAM

    public static uint[]? PspWords(string text)
    {
        var fields = text.ToUpperInvariant().Split(new[] { ' ', '\t', '\r', '\n', '+' }, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length is 0 or > 192) return null;
        var words = new List<uint>();
        var i = 0;
        while (i < fields.Length)
        {
            if (fields[i] == "_L") i++;
            if (i + 1 >= fields.Length) return null;
            for (var j = i; j <= i + 1; j++)
            {
                var hex = fields[j].StartsWith("0X") ? fields[j][2..] : fields[j];
                if (!Hex8(hex)) return null;
                words.Add(uint.Parse(hex, NumberStyles.HexNumber));
            }
            uint op = words[^2], value = words[^1];
            uint type = op >> 28, offset = op & 0x0fff_ffff;
            if (type > 2 || (op == 0 && value == 0) || (type == 1 && value > 0xffff)) return null;
            uint width = type == 0 ? (value > 0xffff ? 4u : value > 0xff ? 2u : 1u) : 1u << (int)type;
            if (offset > 0x0380_0000 - width || offset % width != 0) return null;
            i += 2;
        }
        return words.ToArray();
    }

    public static string? PspCanonical(string text) => PspWords(text) is { } words ? Pairs(words) : null;

    /// A PPSSPP cheat.db / CWCheat INI: "_S ULUS-10041", "_C0 Name", "_L 0x... 0x...". With several games in the
    /// file, only the one with the disc's ID (when known) is read.
    public static List<GameCheat> ParsePspIni(string text, string? discId)
    {
        static string Serial(string raw) => new(raw.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        var lines = text.Split('\n').Select(line => line.Trim().Trim('﻿')).ToList();
        var ids = lines.Where(line => line.StartsWith("_S ")).Select(line => Serial(line[3..])).ToHashSet();
        var target = discId == null ? null : Serial(discId);
        if (ids.Count > 1 && target == null) return new();
        var result = new List<GameCheat>();
        string? name = null;
        var rows = new List<string>();
        var inGame = ids.Count == 0;
        void Finish()
        {
            if (inGame && !string.IsNullOrEmpty(name) && PspCanonical(string.Join("\n", rows)) is string code)
                result.Add(new GameCheat { Name = name, Code = code });
            name = null;
            rows.Clear();
        }
        foreach (var line in lines)
        {
            if (line.StartsWith("_S ")) { Finish(); inGame = target == null || Serial(line[3..]) == target; }
            else if (line.StartsWith("_C0 ") || line.StartsWith("_C1 ")) { Finish(); name = line[4..]; }
            else if (name != null && line.Length > 0 && !line.StartsWith("//") && !line.StartsWith('#')) rows.Add(line);
        }
        Finish();
        return result;
    }

    // MARK: 3DS: the Gateway codes Kestrel Lab's Azahar patch takes

    private static readonly (ulong start, ulong end)[] N3dsRam =
    {
        (0x00100000, 0x04000000), (0x08000000, 0x10000000), (0x14000000, 0x1C000000), (0x30000000, 0x40000000),
    };

    public static string? N3dsCanonical(string input)
    {
        ulong offsetBase = 0;
        var result = new List<string>();
        var hasWrite = false;
        foreach (var raw in input.Split(new[] { '\r', '\n', '+' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0) continue;
            if (result.Count >= 128 || fields.Length != 2 || !fields.All(Hex8)) return null;
            uint left = uint.Parse(fields[0], NumberStyles.HexNumber), right = uint.Parse(fields[1], NumberStyles.HexNumber);
            if (left == 0xD3000000) offsetBase = right;
            else if (left == 0xD2000000 && right == 0) offsetBase = 0;
            else
            {
                var type = left >> 28;
                if (type > 2) return null;
                var width = (ulong)(4 >> (int)type);
                var address = offsetBase + (left & 0x0FFFFFFF);
                if (!N3dsRam.Any(range => address >= range.start && address + width <= range.end) || address % width != 0) return null;
                if ((type == 1 && right > 0xFFFF) || (type == 2 && right > 0xFF)) return null;
                hasWrite = true;
            }
            result.Add($"{left:X8} {right:X8}");
        }
        return hasWrite ? string.Join("\n", result) : null;
    }

    /// A Sharkive file: "[Name]" then the code's lines.
    public static List<GameCheat> ParseSharkive(string text)
    {
        var result = new List<GameCheat>();
        string? name = null;
        var lines = new List<string>();
        void Finish()
        {
            if (!string.IsNullOrEmpty(name) && N3dsCanonical(string.Join("\n", lines)) is string code) result.Add(new GameCheat { Name = name, Code = code });
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { Finish(); name = line[1..^1].Trim(); lines.Clear(); }
            else if (name != null && line.Length > 0 && !line.StartsWith('*')) lines.Add(line);
        }
        Finish();
        return result;
    }

    // MARK: Dreamcast: constant writes to the 16 MiB of main RAM, "offset:value" (little-endian 8, 16 or 32 bits)

    public static (uint offset, uint width, uint value)? DreamcastWrite(string code)
    {
        var parts = code.Trim().Split(':');
        if (parts.Length != 2 || parts[0].Length is < 1 or > 8 || parts[1].Length is not (2 or 4 or 8)
            || !parts.All(part => part.All(Uri.IsHexDigit))) return null;
        uint offset = uint.Parse(parts[0], NumberStyles.HexNumber), value = uint.Parse(parts[1], NumberStyles.HexNumber);
        var width = (uint)parts[1].Length / 2;
        if (offset > 16u * 1024 * 1024 - width || (width < 4 && value >= 1u << (int)(width * 8))) return null;
        return (offset, width, value);
    }

    public static string? DreamcastCanonical(string code) =>
        DreamcastWrite(code) is { } write ? $"{write.offset:X6}:{write.value.ToString("X" + write.width * 2)}" : null;

    /// RetroArch .cht memory entries (handler 1, cheat_type 1) for the Dreamcast. A file with conditional entries is
    /// refused as a whole: a condition controls the next entry, which imported alone would change its meaning.
    public static List<GameCheat> DreamcastFromCht(SortedDictionary<int, Dictionary<string, string>> entries)
    {
        static uint? Number(string? raw)
        {
            if (string.IsNullOrEmpty(raw) || raw[0] is '+' or '-') return null;
            try
            {
                if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return Convert.ToUInt32(raw[2..], 16);
                return Convert.ToUInt32(raw, raw.Length > 1 && raw[0] == '0' ? 8 : 10);
            }
            catch (Exception) { return null; }
        }
        if (entries.Values.Any(row => row.GetValueOrDefault("handler") == "1" && Number(row.GetValueOrDefault("cheat_type")) is >= 4 and <= 7)) return new();
        var result = new List<GameCheat>();
        var ordinal = 0;
        foreach (var row in entries.Values)
        {
            ordinal++;
            if (row.GetValueOrDefault("handler") != "1" || Number(row.GetValueOrDefault("cheat_type")) != 1
                || Number(row.GetValueOrDefault("repeat_count") ?? "1") != 1 || Number(row.GetValueOrDefault("rumble_type") ?? "0") != 0
                || Number(row.GetValueOrDefault("memory_search_size")) is not uint size || size is < 3 or > 5
                || Number(row.GetValueOrDefault("address")) is not uint address || Number(row.GetValueOrDefault("value")) is not uint value) continue;
            var width = 1u << (int)(size - 3);
            var big = (row.GetValueOrDefault("big_endian") ?? "false").ToLowerInvariant();
            if (big is not ("false" or "0" or "true" or "1")) continue;
            if (big is "true" or "1")
                value = width switch { 2 => (uint)(ushort)((value & 0xff) << 8 | (value >> 8 & 0xff)), 4 => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value), _ => value };
            if (DreamcastCanonical($"{address:X}:{value.ToString("X" + width * 2)}") is not string code) continue;
            var name = row.GetValueOrDefault("desc");
            result.Add(new GameCheat { Name = string.IsNullOrEmpty(name) ? $"Cheat {ordinal}" : name, Code = code });
        }
        return result;
    }

    public static bool LooksLikeDolphinIni(string text) => Regex.IsMatch(text, @"^\s*\[(ActionReplay|Gecko)\]\s*$", RegexOptions.Multiline);

    public static bool LooksLikePspIni(string text) => Regex.IsMatch(text, @"^\s*_C[01] ", RegexOptions.Multiline);
}
