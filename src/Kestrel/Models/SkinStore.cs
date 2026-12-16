using System.IO.Compression;
using System.Text.Json;

namespace Kestrel.Models;

/// The skins the player has added (the iPhone's SkinStore): `.deltaskin` and `.manicskin` files unpacked into the data
/// folder's Skins folder, a folder each, and the skin chosen for each console ("import:<folder>", or none for Default:
/// the game as it always looks). Kestrel Lab never downloads or includes skins; they belong to their makers.
public static class SkinStore
{
    public static readonly string[] Extensions = { "deltaskin", "manicskin" };

    public static string Folder => Path.Combine(AppPaths.Root, "Skins");
    private static string ChoicesFile => Path.Combine(Folder, "choices.json");

    private static readonly object Gate = new();
    private static List<DeltaSkin>? _imported;
    private static Dictionary<string, string>? _choices;

    public static bool IsSkinFile(string path) =>
        Extensions.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant()) && File.Exists(path);

    /// Every skin added, by name.
    public static IReadOnlyList<DeltaSkin> Imported
    {
        get
        {
            lock (Gate)
            {
                if (_imported == null) Reload();
                return _imported!;
            }
        }
    }

    private static void Reload()
    {
        var folders = Directory.Exists(Folder) ? Directory.GetDirectories(Folder) : Array.Empty<string>();
        _imported = folders.Select(DeltaSkin.Load).OfType<DeltaSkin>()
            .OrderBy(skin => skin.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static IReadOnlyList<DeltaSkin> SkinsFor(GameSystem system) => Imported.Where(skin => skin.Systems.Contains(system)).ToList();

    // MARK: Choice

    private static Dictionary<string, string> Choices
    {
        get
        {
            if (_choices != null) return _choices;
            try
            {
                _choices = File.Exists(ChoicesFile)
                    ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ChoicesFile)) ?? new()
                    : new();
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
            {
                Log.Write("skins: " + error.Message);
                _choices = new();
            }
            return _choices;
        }
    }

    /// "import:<id>" for an added skin, else "" (Default).
    public static string Selection(GameSystem system)
    {
        lock (Gate) return Choices.TryGetValue(system.ToString(), out var value) ? value : "";
    }

    /// Chooses an added skin for a console; null goes back to Default.
    public static void Select(GameSystem system, string? skinId)
    {
        lock (Gate)
        {
            if (skinId == null) Choices.Remove(system.ToString());
            else Choices[system.ToString()] = "import:" + skinId;
            try
            {
                AppPaths.Ensure(Folder);
                File.WriteAllText(ChoicesFile, JsonSerializer.Serialize(Choices, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("skins: " + error.Message); }
        }
    }

    /// The skin a console plays in, when one is chosen and still there.
    public static DeltaSkin? Chosen(GameSystem system)
    {
        var value = Selection(system);
        if (!value.StartsWith("import:", StringComparison.Ordinal)) return null;
        var id = value["import:".Length..];
        return Imported.FirstOrDefault(skin => skin.Id == id && skin.Systems.Contains(system));
    }

    // MARK: Import

    public sealed class ImportException : Exception
    {
        public ImportException(string message) : base(message) { }
    }

    /// Unpacks a skin file into the Skins folder and reads it. Throws ImportException with the iPhone's wording.
    public static DeltaSkin Import(string path)
    {
        var target = Path.Combine(AppPaths.Ensure(Folder), Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(target);
            // ZipFile refuses entries that would land outside the folder.
            ZipFile.ExtractToDirectory(path, target);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Log.Write($"skins: {Path.GetFileName(path)}: {error.Message}");
            TryDelete(target);
            throw new ImportException("That file isn't a skin Kestrel Lab can read.");
        }
        // Some skins are zipped with their folder; lift a single inner folder up.
        if (!File.Exists(Path.Combine(target, "info.json"))
            && Directory.GetDirectories(target).FirstOrDefault(inner => File.Exists(Path.Combine(inner, "info.json"))) is string innerFolder)
        {
            foreach (var entry in Directory.GetFileSystemEntries(innerFolder))
            {
                var destination = Path.Combine(target, Path.GetFileName(entry));
                try
                {
                    if (Directory.Exists(entry)) { if (!Directory.Exists(destination)) Directory.Move(entry, destination); }
                    else if (!File.Exists(destination)) File.Move(entry, destination);
                }
                catch (IOException) { }
            }
        }
        if (DeltaSkin.Load(target) is not DeltaSkin skin)
        {
            TryDelete(target);
            throw new ImportException("That file isn't a skin Kestrel Lab can read.");
        }
        if (skin.Systems.Length == 0)
        {
            TryDelete(target);
            throw new ImportException($"{skin.Name} is for a system Kestrel Lab doesn't have skins for yet.");
        }
        lock (Gate) Reload();
        Log.Write($"skins: added {skin.Name} for {string.Join(", ", skin.Systems)} ({string.Join(", ", skin.Layouts.Keys)})");
        return skin;
    }

    /// Removes an added skin; a console that used it goes back to Default.
    public static void Delete(DeltaSkin skin)
    {
        TryDelete(skin.Folder);
        foreach (var system in DeltaSkin.SkinSystems)
            if (Selection(system) == "import:" + skin.Id) Select(system, null);
        lock (Gate) Reload();
    }

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("skins: " + error.Message); }
    }
}
