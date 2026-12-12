using System.Buffers.Binary;
using System.Text;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Microsoft.Win32;

namespace Kestrel.Models;

/// Games of the library in Steam's own library, as its non-Steam games (userdata\<account>\config\shortcuts.vdf). Steam
/// reads that file when it starts and writes over it while it runs, so it is only changed while Steam is closed; Kestrel
/// Lab never closes Steam. Every entry that isn't Kestrel Lab's is kept byte for byte.
public static class SteamShortcuts
{
    /// A folder standing in for Steam, for testing; a file "running" in it stands for Steam being open.
    private static string? Test => Environment.GetEnvironmentVariable("KESTREL_TEST_STEAM") is { Length: > 0 } folder ? folder : null;

    public static string? Root
    {
        get
        {
            if (Test is string test) return test;
            // A scripted test run never touches the player's Steam.
            if (Environment.GetEnvironmentVariable("KESTREL_TEST_SCRIPT") != null) return null;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                return key?.GetValue("SteamPath") is string path && Directory.Exists(path) ? Path.GetFullPath(path) : null;
            }
            catch (Exception) { return null; }
        }
    }

    public static bool Running
    {
        get
        {
            if (Test is string test) return File.Exists(Path.Combine(test, "running"));
            var found = System.Diagnostics.Process.GetProcessesByName("steam");
            foreach (var process in found) process.Dispose();
            return found.Length > 0;
        }
    }

    /// The config folder of the Steam account used last on this PC, or null when nobody has signed in.
    private static string? Config()
    {
        if (Root is not string root || !Directory.Exists(Path.Combine(root, "userdata"))) return null;
        return Directory.EnumerateDirectories(Path.Combine(root, "userdata"))
            .Where(d => uint.TryParse(Path.GetFileName(d), out var id) && id != 0).Select(d => Path.Combine(d, "config")).Where(Directory.Exists)
            .OrderByDescending(d => new FileInfo(Path.Combine(d, "localconfig.vdf")) is { Exists: true } file ? file.LastWriteTimeUtc : DateTime.MinValue).FirstOrDefault();
    }

    public static bool Available => Config() != null;

    /// Steam's number for the game: the same whichever build of Kestrel Lab made the entry, so its cover and the hours
    /// Steam counts stay with it.
    public static uint AppId(Guid game) => Crc32.Of(new MemoryStream(Encoding.ASCII.GetBytes("Kestrel Lab " + game.ToString().ToUpperInvariant()))) | 0x80000000;

    // MARK: The file: nested lists of named values

    private sealed record Node(byte Type, byte[] Name, byte[] Value, List<Node>? Items)
    {
        public bool Is(string name) => string.Equals(Encoding.UTF8.GetString(Name), name, StringComparison.OrdinalIgnoreCase);
        public string Text => Encoding.UTF8.GetString(Value);
        public Node? Get(string name) => Items?.FirstOrDefault(i => i.Is(name));
    }

    private static Node Str(string name, string value) => new(1, Encoding.UTF8.GetBytes(name), Encoding.UTF8.GetBytes(value), null);
    private static Node Int(string name, uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return new Node(2, Encoding.UTF8.GetBytes(name), bytes, null);
    }
    private static Node List(string name, IEnumerable<Node> items) => new(0, Encoding.UTF8.GetBytes(name), Array.Empty<byte>(), items.ToList());

    private static List<Node> Read(byte[] bytes, ref int at)
    {
        var items = new List<Node>();
        while (true)
        {
            if (at >= bytes.Length) throw new InvalidDataException("Steam's shortcut list ends early");
            var type = bytes[at++];
            if (type == 8) return items;
            var name = Word(bytes, ref at);
            switch (type)
            {
                case 0: items.Add(new Node(type, name, Array.Empty<byte>(), Read(bytes, ref at))); break;
                case 1: items.Add(new Node(type, name, Word(bytes, ref at), null)); break;
                case 2 or 3 or 4 or 6: items.Add(new Node(type, name, Take(bytes, ref at, 4), null)); break;
                case 7 or 10: items.Add(new Node(type, name, Take(bytes, ref at, 8), null)); break;
                default: throw new InvalidDataException($"Steam's shortcut list has something unknown in it ({type})");
            }
        }
    }

    private static byte[] Word(byte[] bytes, ref int at)
    {
        var end = Array.IndexOf(bytes, (byte)0, at);
        if (end < 0) throw new InvalidDataException("Steam's shortcut list ends early");
        var word = bytes[at..end];
        at = end + 1;
        return word;
    }

    private static byte[] Take(byte[] bytes, ref int at, int count)
    {
        if (at + count > bytes.Length) throw new InvalidDataException("Steam's shortcut list ends early");
        at += count;
        return bytes[(at - count)..at];
    }

    private static void Write(Stream to, List<Node> items)
    {
        foreach (var item in items)
        {
            to.WriteByte(item.Type);
            to.Write(item.Name);
            to.WriteByte(0);
            if (item.Items != null) Write(to, item.Items);
            else
            {
                to.Write(item.Value);
                if (item.Type == 1) to.WriteByte(0);
            }
        }
        to.WriteByte(8);
    }

    private static List<Node> Entries(string config)
    {
        var file = Path.Combine(config, "shortcuts.vdf");
        if (!File.Exists(file) || new FileInfo(file).Length == 0) return new();
        var at = 0;
        var bytes = File.ReadAllBytes(file);
        var top = Read(bytes, ref at);
        return top.FirstOrDefault(n => n.Is("shortcuts"))?.Items ?? throw new InvalidDataException("Steam's shortcut list isn't one");
    }

    private static void Save(string config, List<Node> entries)
    {
        var file = Path.Combine(config, "shortcuts.vdf");
        using var stream = new MemoryStream();
        // Numbered from 0, with no gaps.
        Write(stream, new() { List("shortcuts", entries.Select((e, i) => e with { Name = Encoding.ASCII.GetBytes(i.ToString()) })) });
        if (File.Exists(file)) File.Copy(file, Path.Combine(config, "shortcuts.kestrel-backup.vdf"), overwrite: true);
        AtomicFile.Write(file, stream.ToArray());
    }

    private static uint? Id(Node entry) => entry.Get("appid") is { Type: 2 } id ? BinaryPrimitives.ReadUInt32LittleEndian(id.Value) : null;
    private static string Exe(Node entry) => entry.Get("Exe")?.Text.Trim('"') ?? "";
    private static bool Ours(Node entry) => Path.GetFileName(Exe(entry)).Equals("KestrelLab.exe", StringComparison.OrdinalIgnoreCase);
    private static string Options(Game game) => $"--play \"{Path.GetFullPath(game.Path)}\"";

    // MARK: What the app asks

    public static bool Has(Guid game)
    {
        try { return Config() is string config && Entries(config).Any(e => Ours(e) && Id(e) == AppId(game)); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    /// Adds and removes the games asked for, and points entries at this build where the one they start is gone. Only while
    /// Steam is closed. `exe` is this build's program.
    public static void Apply(IReadOnlyCollection<Game> add, IReadOnlyCollection<Guid> remove, IReadOnlyCollection<Game> library, string exe)
    {
        if (Running) throw new InvalidOperationException("Steam is open");
        if (Config() is not string config) throw new InvalidOperationException("Steam has no account on this PC yet");
        var entries = Entries(config);
        var changed = false;
        var leaving = remove.Select(AppId).ToHashSet();
        changed |= entries.RemoveAll(e => Ours(e) && Id(e) is uint id && leaving.Contains(id)) > 0;
        foreach (var id in leaving)
            try { File.Delete(Path.Combine(config, "grid", id + "p.png")); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }

        var games = library.Concat(add).GroupBy(g => AppId(g.Id)).ToDictionary(g => g.Key, g => g.First());
        for (var i = 0; i < entries.Count; i++)
        {
            // A build that was replaced by a newer one is gone from its folder; one still there is left as it is.
            if (!Ours(entries[i]) || Id(entries[i]) is not uint id || !games.TryGetValue(id, out var game) || File.Exists(Exe(entries[i]))) continue;
            entries[i] = Pointed(entries[i], game, exe);
            changed = true;
        }
        foreach (var game in add)
        {
            var picture = Cover(game, config);
            if (entries.Any(e => Ours(e) && Id(e) == AppId(game.Id))) continue;
            entries.Add(List("", new[]
            {
                Int("appid", AppId(game.Id)), Str("AppName", game.DisplayTitle), Str("Exe", $"\"{exe}\""), Str("StartDir", $"\"{Path.GetDirectoryName(exe)}\""),
                Str("icon", picture ?? exe), Str("ShortcutPath", ""), Str("LaunchOptions", Options(game)), Int("IsHidden", 0), Int("AllowDesktopConfig", 1),
                Int("AllowOverlay", 1), Int("OpenVR", 0), Int("Devkit", 0), Str("DevkitGameID", ""), Int("DevkitOverrideAppID", 0), Int("LastPlayTime", 0),
                Str("FlatpakAppID", ""), List("tags", Array.Empty<Node>()),
            }));
            changed = true;
        }
        if (changed) Save(config, entries);
    }

    /// Whether some entry of ours starts a build that is gone.
    public static bool Stale()
    {
        try { return Config() is string config && Entries(config).Any(e => Ours(e) && !File.Exists(Exe(e))); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    private static Node Pointed(Node entry, Game game, string exe) => entry with
    {
        Items = entry.Items!.Select(i =>
            i.Is("Exe") ? i with { Value = Encoding.UTF8.GetBytes($"\"{exe}\"") }
            : i.Is("StartDir") ? i with { Value = Encoding.UTF8.GetBytes($"\"{Path.GetDirectoryName(exe)}\"") }
            : i.Is("LaunchOptions") ? i with { Value = Encoding.UTF8.GetBytes(Options(game)) }
            : i.Is("icon") && !File.Exists(i.Text) ? i with { Value = Encoding.UTF8.GetBytes(exe) } : i).ToList(),
    };

    /// The cover as Steam's upright library picture (600 x 900), all of it on black. Null without one.
    private static string? Cover(Game game, string config)
    {
        try
        {
            if (CoverArt.PathFor(game) is not string cover) return null;
            using var art = new Bitmap(cover);
            var fit = Math.Min(600 / art.Size.Width, 900 / art.Size.Height);
            var shown = new Size(art.Size.Width * fit, art.Size.Height * fit);
            using var target = new RenderTargetBitmap(new PixelSize(600, 900));
            using (var context = target.CreateDrawingContext())
            {
                context.FillRectangle(Brushes.Black, new Rect(0, 0, 600, 900));
                context.DrawImage(art, new Rect(art.Size), new Rect(new Point((600 - shown.Width) / 2, (900 - shown.Height) / 2), shown));
            }
            Directory.CreateDirectory(Path.Combine(config, "grid"));
            var file = Path.Combine(config, "grid", AppId(game.Id) + "p.png");
            target.Save(file);
            return file;
        }
        catch (Exception error) { Log.Write("steam cover: " + error.Message); return null; }
    }

    // MARK: The check

    /// `--steam-check <report.txt>`, with KESTREL_TEST_STEAM an empty throwaway folder: a made-up account's list.
    public static int Check(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Expect(bool ok, string what) { lines.Add((ok ? "ok    " : "FAIL  ") + what); failed |= !ok; }
        try
        {
            if (Test is not string root) throw new InvalidOperationException("needs KESTREL_TEST_STEAM");
            var config = Path.Combine(root, "userdata", "1234", "config");
            Directory.CreateDirectory(config);
            var file = Path.Combine(config, "shortcuts.vdf");
            var exe = Path.Combine(root, "KestrelLab.exe");
            File.WriteAllText(exe, "");
            Game Made(string title) => new() { Title = title, System = GameSystem.nes, Path = Path.Combine(root, title + ".nes") };
            var one = Made("Pokémon \"made up\" 漢字".Replace("\"", ""));
            var two = Made("Second");
            var library = new[] { one, two };

            Apply(new[] { one }, Array.Empty<Guid>(), library, exe);
            Expect(Has(one.Id) && !Has(two.Id), "a game is added where there was no list");
            var entry = Entries(config).Single();
            Expect(entry.Get("AppName")?.Text == one.Title && entry.Get("LaunchOptions")?.Text == Options(one) && entry.Get("Exe")?.Text == $"\"{exe}\"", "with its name, this program and its file");

            // Another program's entry, with values Kestrel Lab doesn't know.
            var other = List("0", new[] { Int("appid", 7), Str("AppName", "Other"), Str("Exe", "\"C:\\Other\\KestrelLab.old.exe\""), Int("New thing", 9), List("tags", new[] { Str("0", "Mine") }) });
            Save(config, new() { other, entry });
            var before = Entries(config)[0];
            byte[] Raw(Node node) { using var s = new MemoryStream(); Write(s, new() { node }); return s.ToArray(); }
            Apply(new[] { two }, new[] { one.Id }, library, exe);
            Expect(!Has(one.Id) && Has(two.Id) && Entries(config).Count == 2, "one is removed and another added");
            Expect(Raw(Entries(config)[0]).AsSpan().SequenceEqual(Raw(before)), "another program's entry is kept as it was");
            var bytes = File.ReadAllBytes(file);
            Apply(new[] { two }, Array.Empty<Guid>(), library, exe);
            Expect(File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes), "adding it again changes nothing");

            var newer = Path.Combine(root, "newer", "KestrelLab.exe");
            File.Delete(exe);
            Expect(Stale(), "an entry whose build is gone is noticed");
            Apply(Array.Empty<Game>(), Array.Empty<Guid>(), library, newer);
            Expect(Entries(config)[1].Get("Exe")?.Text == $"\"{newer}\"" && Id(Entries(config)[1]) == AppId(two.Id), "and starts the newer one, under the same number");

            File.WriteAllText(Path.Combine(root, "running"), "");
            bytes = File.ReadAllBytes(file);
            var refused = false;
            try { Apply(new[] { one }, Array.Empty<Guid>(), library, exe); } catch (InvalidOperationException) { refused = true; }
            Expect(refused && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes), "nothing is written while Steam is open");
            File.Delete(Path.Combine(root, "running"));

            File.WriteAllBytes(file, bytes[..^20]);
            refused = false;
            try { Apply(new[] { one }, Array.Empty<Guid>(), library, exe); } catch (InvalidDataException) { refused = true; }
            Expect(refused && new FileInfo(file).Length == bytes.Length - 20, "a list that can't be read is left alone");
        }
        catch (Exception error) { lines.Add("FAIL  " + error); failed = true; }
        lines.Add(failed ? "FAIL" : "PASS");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }
}
