using System.Security.Cryptography;

namespace Kestrel.Netplay;

/// The same BIOS on every device in a room (the Android app's docs/online-cores.md, section 2): the host names the BIOS
/// files its options use, with their SHA-256, and a joiner whose files differ, or who has none, can't join.
/// Stands alone like NetplayBuilds; the app points SystemFolder at AppPaths.SystemFiles (NetplayBuilds.UseAppFolders).
public static class NetplayBios
{
    public static Func<string> SystemFolder { get; set; } = () => Path.Combine(AppContext.BaseDirectory, "System");

    /// The groups of names a console's BIOS may have, for the host's options; the first name present in a group counts.
    private static IEnumerable<string[]> Groups(string system, IReadOnlyDictionary<string, string> options)
    {
        string? Option(string key) => options.TryGetValue(key, out var value) ? value : null;
        switch (system)
        {
            case "colecoVision": yield return new[] { "colecovision.rom", "coleco.rom" }; break;
            case "intellivision": yield return new[] { "exec.bin" }; yield return new[] { "grom.bin" }; break;
            case "neoGeo": yield return new[] { Option("geolith_system_type") == "aes" ? "aes.zip" : "neogeo.zip" }; break;
            case "atari5200": if (Option("a5200_bios") == "official") yield return new[] { "5200.rom" }; break;
            case "masterSystem" or "gameGear":
                var gg = system == "gameGear";
                if (options.Any(o => o.Key.StartsWith("gearsystem_bios_", StringComparison.Ordinal)
                        && o.Key.EndsWith(gg ? "gg" : "sms", StringComparison.Ordinal) && o.Value == "Enabled"))
                    yield return new[] { gg ? "bios.gg" : "bios.sms" };
                break;
        }
    }

    private static string? Hash(string name)
    {
        var path = Path.Combine(SystemFolder(), name);
        if (!File.Exists(path)) return null;
        try { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(); }
        catch (Exception) { return null; }
    }

    /// The host's list: each group's first file present, with its SHA-256. Empty when its options use none.
    public static List<(string Name, string Sha256)> For(string system, IReadOnlyDictionary<string, string> options)
    {
        var list = new List<(string, string)>();
        foreach (var group in Groups(system, options))
            foreach (var name in group)
                if (Hash(name) is { } sha) { list.Add((name, sha)); break; }
        return list;
    }

    /// A joiner has every BIOS file the host named, the same file under any name of its group.
    public static bool Matches(string system, IReadOnlyDictionary<string, string> options, IReadOnlyList<(string Name, string Sha256)> wanted)
    {
        var groups = Groups(system, options).ToList();
        foreach (var (name, sha) in wanted)
        {
            var names = groups.FirstOrDefault(g => g.Contains(name, StringComparer.OrdinalIgnoreCase)) ?? new[] { name };
            if (!names.Any(n => string.Equals(Hash(n), sha, StringComparison.OrdinalIgnoreCase))) return false;
        }
        return true;
    }
}
