using Kestrel.Models;

namespace Kestrel.Sync;

/// Saves that live in a console's storage rather than in a battery file (P4), as Cloud Sync names them: the iPhone's
/// ConsoleSave.rules, with where this PC's emulators keep the same saves. Slot names are the iPhone's
/// (`wii/00010000/524d4345/data`, `psp/ULUS10041DATA00`, `gc-gci/USA/Card A/01-GM4E-x.gci`), so a PSP, Wii, Wii U, Vita,
/// GameCube or PS2 save goes between the PC and the phone. They belong to the `console-saves` entry of a catalog, not to
/// a game. Switch saves aren't here: the iPhone app turns down a catalog with slots it doesn't know, so they stay on
/// the PC (exported and imported with ConsoleSaves). Mii data and 3DS extra data have catalogs of their own, left alone.
public static class ConsoleStorage
{
    private abstract record Part
    {
        public abstract bool Matches(string name);
    }

    private sealed record Literal(string Text) : Part { public override bool Matches(string name) => name == Text; }
    private sealed record AnyName : Part { public override bool Matches(string name) => SafeName(name); }
    private sealed record Hex(int Length) : Part
    {
        public override bool Matches(string name) => name.Length == Length && name.All(Uri.IsHexDigit);
    }
    private sealed record OneOf(string[] Names) : Part { public override bool Matches(string name) => Names.Contains(name.ToLowerInvariant()); }
    private sealed record ExtensionOf(string[] Extensions) : Part
    {
        public override bool Matches(string name) => SafeName(name) && Extensions.Contains(System.IO.Path.GetExtension(name).TrimStart('.').ToLowerInvariant());
    }
    /// The Vita mounts savedata0 by the TITLE_ID from param.sfo.
    private sealed record VitaTitle : Part
    {
        public override bool Matches(string name) => name.Length is >= 1 and <= 32 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    /// An iPhone app's bundle ID (com.example.game), the name touchHLE gives its save folder.
    private sealed record BundleId : Part
    {
        public override bool Matches(string name) => SafeName(name) && name.Length <= 155 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }

    private sealed record Rule(string Id, string Title, string Root, Part[] Path, bool SingleFile);

    private static readonly Rule[] Rules =
    {
        new("ps2-card", "PS2 memory card", "System/pcsx2/memcards", new Part[] { new ExtensionOf(new[] { "ps2", "mcd", "bin" }) }, true),
        new("ps2-folder", "PS2 folder card", "System/pcsx2/memcards", new Part[] { new AnyName() }, false),
        new("psp", "PSP save", "Saves/PSP/SAVEDATA", new Part[] { new AnyName() }, false),
        new("vita", "Vita save", "Emulators/Vita3K/fs/ux0/user/00/savedata", new Part[] { new VitaTitle() }, false),
        new("wiiu", "Wii U save", "Emulators/Cemu/mlc01/usr/save", new Part[] { new OneOf(new[] { "00050000", "00050002", "0005000c", "0005000e" }), new Hex(8) }, false),
        new("gc-card", "GameCube memory card", "Saves/User/GC", new Part[] { new ExtensionOf(new[] { "raw", "gcp" }) }, true),
        new("gc-gci", "GameCube save", "Saves/User/GC", new Part[] { new AnyName(), new AnyName(), new ExtensionOf(new[] { "gci" }) }, true),
        // touchHLE keeps each old iPhone game's whole sandbox (Documents, Library/Preferences…) by bundle ID.
        new("iphoneos-save", "iPhone OS save", "Emulators/touchHLE/Saves", new Part[] { new BundleId() }, false),
        new("wii", "Wii save", "Saves/User/Wii/title", new Part[] { new OneOf(new[] { "00010000", "00010001", "00010004", "00010005" }), new Hex(8), new Literal("data") }, false),
    };

    private static bool SafeName(string name) =>
        name.Length > 0 && name is not ("." or "..") && !name.StartsWith('.') && name.IndexOfAny(new[] { '/', '\\', ':', '\0' }) < 0;

    private static bool SafePath(string path) => path.Split('/').All(SafeName);

    private static (Rule Rule, string Relative)? Location(string slot)
    {
        var parts = slot.Split('/');
        var rule = Rules.FirstOrDefault(r => r.Id == parts[0]);
        if (rule == null || parts.Length != rule.Path.Length + 1) return null;
        for (var i = 0; i < rule.Path.Length; i++)
            if (!rule.Path[i].Matches(parts[i + 1])) return null;
        // Dolphin's clock and settings: written every time a GameCube game runs, never a save.
        if (rule.Id == "gc-card" && parts[1].Equals("SRAM.raw", StringComparison.OrdinalIgnoreCase)) return null;
        return (rule, string.Join('/', parts[1..]));
    }

    /// A console slot this PC keeps (others' slots of other kinds are left alone).
    public static bool Known(string slot) => Location(slot) != null;

    public static string Place(string slot) => Location(slot) is { } at
        ? System.IO.Path.Combine(AppPaths.Root, (at.Rule.Root + "/" + at.Relative).Replace('/', System.IO.Path.DirectorySeparatorChar))
        : throw new SyncException("An unknown console save.");

    public static bool Valid(string slot, IReadOnlyDictionary<string, SyncBlob> files)
    {
        if (Location(slot) is not { } at) return false;
        return at.Rule.SingleFile ? files.Count == 0 || (files.Count == 1 && files.ContainsKey("save")) : files.Keys.All(SafePath);
    }

    /// "Wii save · 524d4345", as the iPhone titles them.
    public static string Title(string slot)
    {
        if (Location(slot) is not { } at) return slot;
        var parts = at.Relative.Split('/');
        return at.Rule.Title + " · " + (parts[^1] == "data" && parts.Length >= 2 ? parts[^2] : parts[^1]);
    }

    /// Every console save on this PC: slot → its files (`save` for one file; paths inside the folder for a folder).
    public static Dictionary<string, Dictionary<string, string>> Slots()
    {
        var slots = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var rule in Rules)
        {
            void Walk(string folder, int depth, string slot)
            {
                if (!Directory.Exists(folder) || new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
                var last = depth + 1 == rule.Path.Length;
                var children = last && rule.SingleFile ? Directory.EnumerateFiles(folder) : Directory.EnumerateDirectories(folder);
                foreach (var child in children)
                {
                    var name = System.IO.Path.GetFileName(child);
                    if (!rule.Path[depth].Matches(name)) continue;
                    var inner = slot + "/" + name;
                    if (!last) { Walk(child, depth + 1, inner); continue; }
                    if (Location(inner) == null) continue;
                    if (rule.SingleFile) slots[inner] = new() { ["save"] = child };
                    else if (Tree(child) is { } files) slots[inner] = files;
                }
            }
            Walk(System.IO.Path.Combine(AppPaths.Root, rule.Root.Replace('/', System.IO.Path.DirectorySeparatorChar)), 0, rule.Id);
        }
        return slots;
    }

    /// A save folder's files by their paths inside it; null when one can't be synced (a link, an odd name).
    private static Dictionary<string, string>? Tree(string folder)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var relative = System.IO.Path.GetRelativePath(folder, file).Replace(System.IO.Path.DirectorySeparatorChar, '/');
            // Hidden files and locks aren't part of a save (the iPhone skips them too).
            if (relative.Split('/').Any(p => p.StartsWith('.')) || relative.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) continue;
            if (!SafePath(relative) || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) return null;
            files[relative] = file;
        }
        return files;
    }

    /// Puts a downloaded save in place: a file replaced, a folder replaced whole, or removed when the save was deleted
    /// elsewhere. The previous one comes back if a step fails.
    public static void Install(string slot, SaveRevision revision, string staged)
    {
        var target = Place(slot);
        var single = Location(slot)!.Value.Rule.SingleFile;
        var aside = target + ".sync-previous";
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        Remove(aside);
        var had = File.Exists(target) || Directory.Exists(target);
        if (had) Move(target, aside);
        try
        {
            if (revision.Files.Count > 0)
            {
                var source = single ? System.IO.Path.Combine(staged, "save") : staged;
                if (single) File.SetLastWriteTimeUtc(source, revision.Date);
                Move(source, target);
            }
        }
        catch
        {
            Remove(target);
            if (had) Move(aside, target);
            throw;
        }
        try { Remove(aside); } catch (IOException error) { Log.Write("sync: " + error.Message); }
    }

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    private static void Remove(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else if (File.Exists(path)) File.Delete(path);
    }
}
