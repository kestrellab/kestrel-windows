using Kestrel.Models;

namespace Kestrel.Sync;

/// Which console a system file in the cloud library is for, by its path there (Android's Consoles.of): the picker lists
/// each console's own BIOS and firmware with its games. A console is named as the catalogs name it (GameSystem's raw value).
public static class SyncConsoles
{
    public const string Other = "other";

    private static readonly Dictionary<string, string> Folders = new()
    {
        ["pcsx2"] = "ps2", ["Azahar"] = "n3ds", ["vita"] = "vita", ["Switch"] = "nintendoSwitch", ["PS3"] = "ps3", ["Cemu"] = "wiiu", ["NAOMI"] = "naomi",
    };

    /// The start of a file's name, in small letters: the first that fits counts.
    private static readonly (string Start, string System)[] Names =
    {
        ("scph", "ps1"), ("ps1", "ps1"), ("psx", "ps1"), ("sega_101", "saturn"), ("mpr-17933", "saturn"), ("saturn", "saturn"), ("dc_", "dreamcast"),
        ("gba_bios", "gba"), ("lynxboot", "lynx"), ("bios7.bin", "nds"), ("bios9.bin", "nds"), ("firmware.bin", "nds"),
        ("syscard", "pcEngine"), ("gexpress", "pcEngine"), ("neocd", "neoGeoCD"), ("hod2bios", "naomi"), ("f355", "naomi"), ("airlbios", "naomi"),
        ("naomi", "naomi"), ("awbios", "atomiswave"), ("kick", "amiga"), ("disksys", "nes"),
    };

    /// The console's raw name, or Other.
    public static string Of(string path)
    {
        if (SystemFile.OwnerOf(path) is GameSystem owner) return owner.RawValue();
        var slash = path.IndexOf('/');
        if (slash > 0 && Folders.TryGetValue(path[..slash], out var system)) return system;
        var name = path[(path.LastIndexOf('/') + 1)..].ToLowerInvariant();
        foreach (var (start, at) in Names)
            if (name.StartsWith(start, StringComparison.Ordinal)) return at;
        return slash < 0 && (name.EndsWith(".zip", StringComparison.Ordinal) || name.EndsWith(".chd", StringComparison.Ordinal)) ? "arcade" : Other;
    }

    public static string Label(string system) => system == Other ? "Other system files" : GameSystems.FromRawValue(system)?.Name() ?? system;

    /// What is chosen as one thing: firmware is hundreds of files that only work together, so it goes by its folder.
    public static string Group(string path) =>
        SyncBios.IsSwitchFirmware(path) ? SyncBios.FirmwarePrefix : SyncBios.IsPs3Firmware(path) ? SyncBios.Ps3Prefix : path;

    public static string Title(string group) =>
        group == SyncBios.FirmwarePrefix ? "Firmware" : group == SyncBios.Ps3Prefix ? "System software" : group[(group.LastIndexOf('/') + 1)..];

    /// Whether this PC has it.
    public static bool Installed(string group) =>
        group == SyncBios.FirmwarePrefix ? SyncBios.SwitchFirmwareInstalled
        : group == SyncBios.Ps3Prefix ? SyncBios.Ps3FirmwareInstalled
        : SyncBios.LocalPath(group) is string path && File.Exists(path);

    /// A system file (or a whole firmware) another device has.
    public sealed record Item(string Group, string System, long Size, bool Here, bool Arrived)
    {
        /// The device that offers it without having uploaded it, and the hash of each of its files, to ask for it.
        public string? Device { get; init; }
        public Dictionary<string, string> Hashes { get; init; } = new();
        public string Title => SyncConsoles.Title(Group);
    }

    /// This PC's own system files, to choose which to send.
    public static List<Item> Mine() => SyncBios.Local().GroupBy(f => Group(f.Key))
        .Select(set => new Item(set.Key, Of(set.First().Key), set.Sum(f => new FileInfo(f.Value).Length), true, true))
        .OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase).ToList();

    /// The other devices' system files this PC can use, each once: from the first device whose copy has all arrived, as
    /// installing does.
    public static List<Item> Files(SyncLibrary library, Guid? own, Dictionary<string, HashSet<int>> pieces)
    {
        var result = new Dictionary<string, Item>(StringComparer.Ordinal);
        foreach (var catalog in library.Catalogs.Select(c => c.Catalog).Where(c => c.Writer != own))
        {
            if (!catalog.Extras.TryGetValue("bios", out var files)) continue;
            foreach (var set in files.Where(f => SyncBios.LocalPath(f.Key) != null).GroupBy(f => Group(f.Key)))
            {
                var blobs = set.ToDictionary(f => f.Key, f => f.Value);
                var (have, need) = SyncLibrary.Arrived(new SyncedGame("", "", "", blobs, null), pieces);
                if (result.TryGetValue(set.Key, out var seen) && (seen.Arrived || have < need)) continue;
                result[set.Key] = new Item(set.Key, Of(set.First().Key), blobs.Values.Sum(b => b.Size), Installed(set.Key), have >= need);
            }
        }
        foreach (var (writer, device, offers) in library.Offers.Where(o => o.Writer != own))
            foreach (var set in offers.Files.Where(f => SyncBios.LocalPath(f.Key) != null).GroupBy(f => Group(f.Key)))
                result.TryAdd(set.Key, new Item(set.Key, Of(set.First().Key), set.Sum(f => f.Value.Size), Installed(set.Key), false)
                    { Device = device, Hashes = set.ToDictionary(f => f.Key, f => f.Value.Hash) });
        return result.Values.OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
