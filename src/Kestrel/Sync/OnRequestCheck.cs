using System.Text;
using System.Text.Json;
using System.Threading;
using Kestrel.Models;

namespace Kestrel.Sync;

/// The part of --sync-check for sending only what was chosen (docs/sync-on-request.md): this PC and a made-up phone, both
/// ways, with made-up games. The phone is played by writing its files by hand, so the PC isn't checked against itself.
internal static class OnRequestCheck
{
    public static void Run(string work, Action<bool, string> expect)
    {
        var base1 = Path.Combine(work, "request");
        var root = Path.Combine(base1, SyncLibrary.FolderName);
        Directory.CreateDirectory(root);
        Guid pc = Guid.NewGuid(), phone = Guid.NewGuid();
        string Id(Guid id) => id.ToString().ToUpperInvariant();
        (Game Game, string Key, SyncedGame Entry) Rom(string title)
        {
            var path = Path.Combine(base1, title + ".nes");
            File.WriteAllText(path, "a made-up game: " + title);
            var blob = SyncEngine.Hash(path);
            return (new Game { Title = title, System = GameSystem.nes, Path = path, SizeBytes = blob.Size }, SyncLibrary.SingleFileKey("nes", blob.Hash),
                new SyncedGame(title, "nes", title + ".nes", new() { [title + ".nes"] = blob }, null));
        }
        SyncBlob Place(string text, string relative)
        {
            var temp = Path.Combine(base1, "blob.tmp");
            File.WriteAllText(temp, text);
            var blob = SyncEngine.Hash(temp);
            var place = Path.Combine(root, $"{relative} [{blob.Hash}].bin");
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            File.Move(temp, place, overwrite: true);
            return blob;
        }
        bool InFolder(SyncBlob blob) => Directory.EnumerateFiles(root, "*" + blob.Hash + "*", SearchOption.AllDirectories).Any();

        var phoneFolder = Path.Combine(root, "Devices", $"Phone [{Id(phone)}]");
        Directory.CreateDirectory(phoneFolder);
        ulong generation = 0;
        void PhoneList(Dictionary<string, SyncedGame>? games = null, OnRequest? request = null, Dictionary<string, Dictionary<string, SaveRevision>>? saves = null, Dictionary<string, SyncBlob>? bios = null) =>
            File.WriteAllBytes(Path.Combine(phoneFolder, "catalog.json"), SyncWire.Catalog(new SyncCatalog(SyncLibrary.CurrentFormat, ++generation, phone, games ?? new(), saves ?? new())
            { OnRequest = request, Extras = bios == null ? new() : new() { ["bios"] = bios } }));
        void PhoneFile(string name, ulong number, string body) =>
            File.WriteAllText(Path.Combine(phoneFolder, name), $$"""{"format":1,"generation":{{number}},"writer":"{{Id(phone)}}",{{body}}}""");
        string Games(params (string Key, SyncedGame Entry)[] games) => "\"games\":{" + string.Join(",", games.Select(g => "\"" + g.Key + "\":" + JsonSerializer.Serialize(new
        {
            title = g.Entry.Title, system = "nes", launch = g.Entry.Launch,
            files = g.Entry.Files.ToDictionary(f => f.Key, f => new { hash = f.Value.Hash, size = f.Value.Size }),
        }))) + "}";
        const string noExtras = "\"extras\":{\"bios\":{},\"manuals\":{},\"textures\":{}}";

        JsonElement? Mine(string name)
        {
            var folder = Directory.EnumerateDirectories(Path.Combine(root, "Devices")).FirstOrDefault(d => d.EndsWith($"[{Id(pc)}]", StringComparison.Ordinal));
            var file = folder == null ? null : Path.Combine(folder, name);
            return file != null && File.Exists(file) ? JsonDocument.Parse(File.ReadAllBytes(file)).RootElement : null;
        }
        bool Lists(string file, string part, string key) => Mine(file) is { } json && json.TryGetProperty(part, out var items) && items.TryGetProperty(key, out _);
        ulong Generation(string file) => Mine(file)?.GetProperty("generation").GetUInt64() ?? 0;

        var first = Rom("First");
        var second = Rom("Second");
        var library = new List<Game> { first.Game, second.Game };
        var send = new HashSet<Guid>();
        var ask = new SyncAsk { OfferGames = true };
        SyncEngine.Result Sync() => new SyncEngine(base1, pc, "PC", CancellationToken.None).Run(library, new HashSet<Guid>(), null, _ => { }, send, ask);
        string Battery(Game game) => Path.Combine(AppPaths.Saves, Id(game.Id) + ".sav");
        Directory.CreateDirectory(AppPaths.Saves);
        File.WriteAllText(Battery(first.Game), "pc save");
        var bios = SyncBios.Local().Values.Select(SyncEngine.Hash).ToList();

        // A phone that knows all this: nothing nobody chose is uploaded.
        PhoneFile("wants.json", 1, "\"games\":[],\"bios\":{}");
        PhoneList(request: new OnRequest(1, null, null));
        Sync();
        expect(Lists("offers.json", "games", first.Key) && Lists("offers.json", "games", second.Key) && !Lists("catalog.json", "games", first.Key)
            && !InFolder(first.Entry.Files.Values.First()), "games nobody chose are offered, not uploaded");
        expect(bios.Count > 0 && bios.All(b => !InFolder(b)), "neither are this PC's system files");
        expect(Lists("saves.json", "saves", first.Key) && !Lists("catalog.json", "saves", first.Key), "an offered game's save is in saves.json and not in the catalog");
        expect(Mine("catalog.json")?.GetProperty("onRequest") is { } numbers && numbers.GetProperty("wants").GetUInt64() == Generation("wants.json")
            && numbers.GetProperty("offers").GetUInt64() == Generation("offers.json") && numbers.GetProperty("saves").GetUInt64() == Generation("saves.json"), "the catalog names the three files' generations");
        var before = (Generation("catalog.json"), Generation("offers.json"), Generation("wants.json"), Generation("saves.json"));
        var mark = WifiSyncServer.Mark(root, pc);
        Sync();
        expect(WifiSyncServer.Mark(root, pc) == mark, "a second sync leaves what /hello calls changed as it was");
        PhoneList(request: new OnRequest(1, null, null));
        Sync();
        expect(WifiSyncServer.Mark(root, pc) == mark, "a phone's new list, and the sync after it, leave it too");
        expect(before == (Generation("catalog.json"), Generation("offers.json"), Generation("wants.json"), Generation("saves.json")), "a second sync writes nothing");

        // A game was closed here: its save is newer.
        File.WriteAllText(Battery(first.Game), "pc save, played on");
        Sync();
        var newer = WifiSyncServer.Mark(root, pc);
        expect(newer != mark && newer.Length <= 64, "a save written here changes it");
        before = (Generation("catalog.json"), Generation("offers.json"), Generation("wants.json"), Generation("saves.json"));

        // A lost file of this PC's comes back with a higher number.
        var revision = Mine("saves.json")!.Value.GetProperty("saves").GetProperty(first.Key).GetProperty("battery").GetProperty("id").GetString();
        foreach (var name in SyncSides.Names)
            File.Delete(Path.Combine(root, "Devices", $"PC [{Id(pc)}]", name));
        Sync();
        expect(Generation("offers.json") > before.Item2 && Generation("saves.json") > before.Item4
            && Mine("saves.json")!.Value.GetProperty("saves").GetProperty(first.Key).GetProperty("battery").GetProperty("id").GetString() == revision,
            "lost files are written again, newer, with the same save versions");

        // The phone offers the same game with a newer save, in its own saves.json.
        File.Delete(Battery(second.Game));
        var phoneSave = Place("phone save", "Saves/NES/Second/Save");
        var wire = new MemoryStream();
        using (var w = new Utf8JsonWriter(wire))
        {
            w.WriteStartObject();
            SyncWire.Saves(w, new() { [second.Key] = new() { ["battery"] = new SaveRevision(Guid.NewGuid(), phone, "Phone", new() { [phone] = 1 }, DateTime.UtcNow, new() { ["sav"] = phoneSave }) } });
            w.WriteEndObject();
        }
        PhoneFile("offers.json", 1, Games((second.Key, second.Entry)) + "," + noExtras);
        PhoneList(request: new OnRequest(1, 1, 2));
        var savesBody = Encoding.UTF8.GetString(wire.ToArray())[1..^1];
        PhoneFile("saves.json", 1, savesBody);
        var waited = false;
        try { Sync(); } catch (SyncException) { waited = true; }
        expect(waited && !File.Exists(Battery(second.Game)), "a saves.json older than its number stops the sync");
        PhoneFile("saves.json", 2, savesBody);
        Sync();
        expect(File.Exists(Battery(second.Game)) && File.ReadAllText(Battery(second.Game)) == "phone save", "the save of a game the phone only offers arrives");

        // The phone asks: the game goes up and its save moves to the catalog as it is.
        PhoneFile("wants.json", 2, $"\"games\":[\"{first.Key}\"],\"bios\":{{}}");
        PhoneList(request: new OnRequest(2, 1, 2));
        Sync();
        expect(InFolder(first.Entry.Files.Values.First()) && Lists("catalog.json", "games", first.Key) && !Lists("offers.json", "games", first.Key), "a game the phone asks for is uploaded and listed");
        expect(Mine("catalog.json")!.Value.GetProperty("saves").TryGetProperty(first.Key, out var slots) && slots.GetProperty("battery").GetProperty("id").GetString() == revision
            && !Lists("saves.json", "saves", first.Key), "its save moved to the catalog unchanged");

        // Sent on purpose.
        send.Add(second.Game.Id);
        Sync();
        expect(InFolder(second.Entry.Files.Values.First()) && Mine("offers.json")!.Value.GetProperty("sends").GetProperty("games").EnumerateArray().Any(k => k.GetString() == second.Key),
            "a game chosen to send is uploaded and named in sends");

        // Asking the phone for one, and one the phone sends.
        var third = Rom("Third");
        var fourth = Rom("Fourth");
        var sent = new[] { third, fourth };
        PhoneFile("offers.json", 2, Games(sent.Select(r => (r.Key, r.Entry)).ToArray()) + "," + noExtras + $",\"sends\":{{\"games\":[\"{fourth.Key}\"],\"bios\":{{}}}}");
        PhoneList(request: new OnRequest(2, 2, 2));
        ask.WantGames.Add(third.Key);
        var ready = Sync().Ready;
        expect(ready.Games.Count == 0 && ready.WantGames.Contains(third.Key) && Mine("wants.json")!.Value.GetProperty("games").EnumerateArray().Any(k => k.GetString() == third.Key), "what this PC asks for is in wants.json until it comes");
        foreach (var rom in sent) Place(File.ReadAllText(rom.Game.Path), "Games/NES/" + rom.Game.Title);
        PhoneList(sent.ToDictionary(r => r.Key, r => r.Entry), new OnRequest(2, 2, 2));
        ready = Sync().Ready;
        expect(ready.Games.Count == 2, "once uploaded, the game asked for and the one sent are brought");
        library.AddRange(sent.Select(r => r.Game));
        ready = Sync().Ready;
        expect(ready.Games.Count == 0 && ready.WantGames.Count == 0 && ready.Here.Contains(fourth.Key), "once here they aren't brought again, and the want is taken back");
        library.Remove(fourth.Game);
        ask.Added.Add(fourth.Key);
        expect(Sync().Ready.Games.Count == 0, "a sent game the player removed stays removed");

        // Play time: each device writes its own, and they add up. The phone's file is as the iPhone app writes it.
        var phonePlay = Guid.NewGuid();
        ask.PlayDevice = Guid.NewGuid();
        first.Game.PlaySeconds = 100;
        first.Game.LastPlayedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var phoneDate = first.Game.LastPlayedAt.Value.AddDays(1);
        File.WriteAllText(Path.Combine(phoneFolder, $"play-{Id(phonePlay)}.json"), JsonSerializer.Serialize(new
        {
            format = 1, device = Id(phonePlay),
            games = new Dictionary<string, object> { [first.Key] = new { lastPlayed = (phoneDate - SyncLibrary.Reference).TotalSeconds, seconds = 50.5 } },
        }));
        var play = Sync().Ready.Play.GetValueOrDefault(first.Game.Id);
        expect(play is { Own: 100, Others: 50.5 } && play.LastPlayed == phoneDate, "play time from the phone comes beside this PC's own, with the latest date");
        var played = Mine($"play-{Id(ask.PlayDevice.Value)}.json");
        expect(played?.GetProperty("games").GetProperty(first.Key) is { } record && record.GetProperty("seconds").GetDouble() == 100
            && record.GetProperty("lastPlayed").GetDouble() == (first.Game.LastPlayedAt.Value - SyncLibrary.Reference).TotalSeconds, "this PC's file has only its own time and date");

        // An older version joins: this PC's system files are uploaded as before.
        File.WriteAllBytes(Path.Combine(phoneFolder, "catalog.json"), SyncWire.Catalog(new SyncCatalog(SyncLibrary.CurrentFormat, ++generation, phone, new(), new())));
        ready = Sync().Ready;
        expect(ready.Older.SequenceEqual(new[] { "Phone" }) && bios.All(InFolder), "with an older version there, system files go up as before");

        OneCopy(expect);
    }

    /// The Wi-Fi folder this PC serves keeps no second copy of what the PC has.
    private static void OneCopy(Action<bool, string> expect)
    {
        var root = WifiSyncServer.Folder;
        Directory.CreateDirectory(root);
        var pc = Guid.NewGuid();
        var path = Path.Combine(AppPaths.Root, "Two pieces.nes");
        var bytes = new byte[SyncEngine.PartSize + 1000];
        new Random(1).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        var blob = SyncEngine.Hash(path);
        var game = new Game { Title = "Two pieces", System = GameSystem.nes, Path = path, SizeBytes = blob.Size };
        var entry = new SyncedGame("Two pieces", "nes", "Two pieces.nes", new() { ["Two pieces.nes"] = blob }, null);
        List<string> Copies() => Directory.EnumerateFiles(root, "*" + blob.Hash + "*", SearchOption.AllDirectories).ToList();
        void Sync(ISet<Guid> send) => new SyncEngine(root, pc, "PC", CancellationToken.None).Run(new[] { game }, new HashSet<Guid>(), null, _ => { }, send);
        try
        {
            Sync(new HashSet<Guid> { game.Id });
            var names = SyncServed.Names().Where(n => n.Contains(blob.Hash)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            expect(Copies().Count == 0 && names.Count == 2, "a game sent over Wi-Fi is served from this PC's file, with no second copy");
            var read = new MemoryStream();
            foreach (var name in names)
            {
                using var piece = SyncServed.Open(name, out var length)!;
                var buffer = new byte[length];
                piece.ReadExactly(buffer);
                read.Write(buffer);
            }
            expect(read.ToArray().AsSpan().SequenceEqual(bytes), "its pieces put together are the game");

            // As a phone would have uploaded it: the copy in the folder goes once this PC has the game.
            foreach (var name in names) SyncServed.Remove(name);
            for (var i = 0; i < names.Count; i++)
            {
                var part = Path.Combine(root, names[i].Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(part)!);
                File.WriteAllBytes(part, bytes.Skip((int)(i * SyncEngine.PartSize)).Take((int)SyncEngine.PartSize).ToArray());
            }
            var downloaded = new SyncEngine(root, pc, "PC", CancellationToken.None).DownloadGame(entry, _ => { });
            expect(Copies().Count == 0 && SyncEngine.Hash(downloaded) == blob && SyncServed.Names().Count(n => n.Contains(blob.Hash)) == 2, "a game a phone uploaded is kept once, in this PC's games");

            File.Delete(downloaded);
            File.AppendAllText(path, "changed");
            expect(!SyncServed.Names().Any(n => n.Contains(blob.Hash)), "a file that changed or went isn't served");
            Sync(new HashSet<Guid>());
            var mine = SyncLibrary.Read(root).Catalogs.First(c => c.Catalog.Writer == pc).Catalog;
            expect(!mine.Games.Values.Any(g => g.Files.Values.Contains(blob)), "and this PC no longer lists it");
        }
        finally { File.Delete(path); }
    }
}
