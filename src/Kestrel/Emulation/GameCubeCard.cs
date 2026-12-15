using System.Security.Cryptography;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// A GameCube game's saves on Dolphin's memory cards (GCI folders, Saves\User\GC\<region>\Card A|Card B): listed,
/// exported, and imported into the region and card the player chooses, replacing the same save only when they say so
/// (the iPhone's GameCubeSaveFiles). A save is the game's when its file starts with the game's six-character ID.
public static class GameCubeCard
{
    public static readonly string[] Regions = { "USA", "JAP", "EUR" };
    public static readonly string[] Slots = { "Card A", "Card B" };
    /// The most blocks Dolphin's GCI folder takes.
    private const int MaxBytes = 64 + 2043 * 8192;

    public sealed class Problem : Exception { public Problem(string message) : base(message) { } }

    public sealed record Entry(string File, string Region, string Slot, byte[] NameBytes, string Name)
    {
        public string Label => $"{Region} · {Slot}";
    }

    /// A .gci ready to go in: replacing `Existing` (and only while it still has `Previous`'s bytes), or a new file.
    public sealed record Import(byte[] Bytes, string Region, string Slot, string? Existing, byte[]? Previous)
    {
        public bool ReplacesSave => Existing != null;
    }

    public static string Folder(string region, string slot) => Path.Combine(AppPaths.Saves, "User", "GC", region, slot);

    /// The card region the game's ID suggests (its fourth letter).
    public static string SuggestedRegion(string gameId) => gameId.Length < 4 ? "USA" : gameId[3] switch
    {
        'J' or 'K' or 'W' => "JAP",
        'D' or 'F' or 'H' or 'I' or 'L' or 'M' or 'P' or 'R' or 'S' or 'U' or 'X' or 'Y' => "EUR",
        _ => "USA",
    };

    private static Entry? Parse(byte[] header, long size, string file, string gameId, string region, string slot)
    {
        if (header.Length < 64 || !header.AsSpan(0, 6).SequenceEqual(System.Text.Encoding.ASCII.GetBytes(gameId))) return null;
        var blocks = header[56] << 8 | header[57];
        if (blocks is < 1 or > 2043 || size != 64 + blocks * 8192L) return null;
        var name = header.AsSpan(8, 32).ToArray().TakeWhile(b => b != 0).ToArray();
        if (name.Length == 0) return null;
        var text = name.All(b => b is >= 0x20 and < 0x7F) ? System.Text.Encoding.ASCII.GetString(name) : Convert.ToHexString(name);
        return new Entry(file, region, slot, name, text);
    }

    private static Entry? Read(string file, string gameId, string region, string slot)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length < 64 || info.Length > MaxBytes || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        var header = new byte[64];
        using (var stream = File.OpenRead(file)) stream.ReadExactly(header);
        return Parse(header, info.Length, file, gameId, region, slot);
    }

    private static List<Entry> EntriesIn(string gameId, string region, string slot)
    {
        var folder = Folder(region, slot);
        if (!Directory.Exists(folder)) return new();
        return Directory.EnumerateFiles(folder, "*.gci").OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => Read(f, gameId, region, slot)).OfType<Entry>().ToList();
    }

    /// The game's saves on every card.
    public static List<Entry> Entries(string gameId) =>
        Regions.SelectMany(region => Slots.SelectMany(slot => EntriesIn(gameId, region, slot))).ToList();

    private static byte[] Contents(string file)
    {
        if (new FileInfo(file).Length > MaxBytes) throw new Problem("The GameCube save is too large.");
        return File.ReadAllBytes(file);
    }

    /// Reads a .gci for the game, for the chosen card. Throws with a sentence for the player when it isn't one.
    public static Import Prepare(string source, string gameId, string region, string slot)
    {
        var bytes = Path.GetExtension(source).Equals(".gci", StringComparison.OrdinalIgnoreCase) ? Contents(source) : Array.Empty<byte>();
        if (Parse(bytes, bytes.Length, source, gameId, region, slot) is not { } incoming)
            throw new Problem($"Choose a valid .gci save for {gameId}.");
        var matches = EntriesIn(gameId, region, slot).Where(e => e.NameBytes.AsSpan().SequenceEqual(incoming.NameBytes)).ToList();
        if (matches.Count > 1) throw new Problem("This card contains duplicate copies of this save.");
        var existing = matches.FirstOrDefault()?.File;
        return new Import(bytes, region, slot, existing, existing != null ? SHA256.HashData(Contents(existing)) : null);
    }

    /// Puts a prepared save on the card: in place of the save it replaces (only with `replacing`, and only if that one
    /// hasn't changed since), or as a new file under Dolphin's own name for it.
    public static void Install(Import prepared, string gameId, bool replacing)
    {
        var folder = AppPaths.Ensure(Folder(prepared.Region, prepared.Slot));
        if (Parse(prepared.Bytes, prepared.Bytes.Length, folder, gameId, prepared.Region, prepared.Slot) is not { } incoming)
            throw new Problem("This save belongs to a different game.");
        var matches = EntriesIn(gameId, prepared.Region, prepared.Slot).Where(e => e.NameBytes.AsSpan().SequenceEqual(incoming.NameBytes)).ToList();
        if (prepared.Existing is string existing)
        {
            if (!replacing || matches.Count != 1 || !string.Equals(matches[0].File, existing, StringComparison.OrdinalIgnoreCase)
                || !SHA256.HashData(Contents(existing)).AsSpan().SequenceEqual(prepared.Previous!))
                throw new Problem("The destination save changed. Choose it again before replacing it.");
            AtomicFile.Write(existing, prepared.Bytes);
            return;
        }
        if (matches.Count > 0) throw new Problem("A matching save appeared. Choose the file again to replace it.");
        var safe = string.Concat(incoming.Name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_'));
        var stem = $"{gameId[4..6]}-{gameId[..4]}-{safe}";
        var target = Path.Combine(folder, stem + ".gci");
        if (File.Exists(target)) target = Path.Combine(folder, stem + "-" + Guid.NewGuid().ToString("N") + ".gci");
        AtomicFile.Write(target, prepared.Bytes);
    }

    /// Copies one save to `target`, checked to be the save that was listed.
    public static void Export(Entry entry, string gameId, string target)
    {
        var bytes = Contents(entry.File);
        if (Parse(bytes, bytes.Length, entry.File, gameId, entry.Region, entry.Slot) is not { } now || !now.NameBytes.AsSpan().SequenceEqual(entry.NameBytes))
            throw new Problem("The GameCube save changed. Choose it again.");
        AtomicFile.Write(target, bytes);
    }

    /// The save as Save History names it, relative to the data folder.
    public static string Unit(string file) => Path.GetRelativePath(AppPaths.Root, file).Replace(Path.DirectorySeparatorChar, '/');
}
