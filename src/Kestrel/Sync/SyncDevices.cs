using System.Globalization;

namespace Kestrel.Sync;

/// What tells the devices of a sync folder apart in Settings: a name (numbered when several share it: iOS calls every
/// phone "iPhone"), when it was added, when it last synced and whether it is paired for Wi-Fi sync (null: the folder isn't
/// the Wi-Fi one and it isn't paired, so there is nothing to say).
public sealed record SyncDevice(Guid Id, string Name, DateTime? Added, DateTime? Synced, bool? Paired = null)
{
    /// "Paired over Wi-Fi · added Dec 10 · last synced Dec 22, 6:01 AM", in local time.
    public string Dates
    {
        get
        {
            var parts = new List<string>();
            if (Paired is bool paired) parts.Add(paired ? "paired over Wi-Fi" : "not paired");
            if (Added is DateTime added) parts.Add("added " + Text(added, false));
            parts.Add(Synced is DateTime synced ? "last synced " + Text(synced, true) : "not synced yet");
            var line = string.Join(" · ", parts);
            return char.ToUpperInvariant(line[0]) + line[1..];
        }
    }

    private static string Text(DateTime utc, bool time)
    {
        var local = utc.ToLocalTime();
        return local.ToString((local.Year == DateTime.Now.Year ? "MMM d" : "MMM d, yyyy") + (time ? ", h:mm tt" : ""), CultureInfo.InvariantCulture);
    }

    /// The devices with a list in the folder `root`, and the paired phones. `served`: it is the Wi-Fi sync folder.
    /// The name is the one in the device's folder, so a rename on the phone shows without pairing again.
    public static Dictionary<Guid, SyncDevice> Read(string root, IReadOnlyList<WifiSyncServer.Phone> paired, bool served)
    {
        var found = new Dictionary<Guid, SyncDevice>();
        var listed = new Dictionary<Guid, DateTime>();
        if (Directory.Exists(root))
            foreach (var (file, id) in SyncLibrary.CatalogFiles(root))
            {
                var written = File.GetLastWriteTimeUtc(file);
                if (listed.TryGetValue(id, out var other) && other >= written) continue; // an older copy, from before a rename
                listed[id] = written;
                var folder = Path.GetDirectoryName(file)!;
                var inDevices = Path.GetFileName(file) == "catalog.json";
                // A cloud app makes its folders here when it gets them, so only the Wi-Fi folder knows when a device came.
                DateTime? made = served && inDevices ? Directory.GetCreationTimeUtc(folder) : null;
                if (found.TryGetValue(id, out var before) && before.Added is DateTime first && (made == null || first < made)) made = first;
                found[id] = new SyncDevice(id, inDevices ? SyncLibrary.DeviceFolderName(Path.GetFileName(folder)) : "Older device", made, written, served ? false : null);
            }
        foreach (var phone in paired)
        {
            if (!Guid.TryParse(phone.Id, out var id)) continue;
            var known = found.GetValueOrDefault(id);
            // A phone whose games didn't change syncs without writing its list, so its own time can be the newer one.
            var synced = known?.Synced is DateTime a && phone.LastSync is DateTime b ? (a > b ? a : b) : known?.Synced ?? phone.LastSync;
            var added = known?.Added is DateTime c && c < phone.Paired ? c : phone.Paired;
            found[id] = new SyncDevice(id, known?.Name ?? phone.Name, added, synced, true);
        }
        foreach (var same in found.Values.GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
        {
            var number = 0;
            foreach (var device in same.OrderBy(d => d.Added ?? DateTime.MaxValue).ThenBy(d => d.Id)) found[device.Id] = device with { Name = $"{device.Name} ({++number})" };
        }
        return found;
    }
}
