using System.Text;
using System.Text.Json;
using System.Threading;
using Kestrel.Models;

namespace Kestrel.Sync;

/// `KestrelLab.exe --sync-check <report.txt>` (CI): two made-up phones and this PC sync one made-up game's save through a
/// folder, then one phone is forgotten. Its data folder must be a throwaway one (KESTREL_DATA_FOLDER).
public static class SyncCheck
{
    public static int Run(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Expect(bool ok, string what) { lines.Add((ok ? "ok    " : "FAIL  ") + what); failed |= !ok; }
        var work = Path.Combine(AppPaths.Root, "sync-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (Environment.GetEnvironmentVariable("KESTREL_DATA_FOLDER") is not { Length: > 0 }) throw new InvalidOperationException("needs KESTREL_DATA_FOLDER");
            var root = Path.Combine(work, SyncLibrary.FolderName);
            Directory.CreateDirectory(root);
            Guid pc = Guid.NewGuid(), keeps = Guid.NewGuid(), leaves = Guid.NewGuid();

            var rom = Path.Combine(work, "Made up.nes");
            File.WriteAllText(rom, "a made-up game");
            var romBlob = SyncEngine.Hash(rom);
            var game = new Game { Title = "Made up", System = GameSystem.nes, Path = rom, SizeBytes = romBlob.Size };
            var key = SyncLibrary.SingleFileKey("nes", romBlob.Hash);
            var entry = new SyncedGame("Made up", "nes", "Made up.nes", new() { ["Made up.nes"] = romBlob }, null);

            SyncBlob Save(string text)
            {
                var temp = Path.Combine(work, "save.tmp");
                File.WriteAllText(temp, text);
                var blob = SyncEngine.Hash(temp);
                var place = Path.Combine(root, "Saves", "NES", "Made up", $"Save [{blob.Hash}].sav");
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                File.Move(temp, place, overwrite: true);
                return blob;
            }
            string ListOf(Guid device) => Path.Combine(root, "Devices", $"Phone [{device.ToString().ToUpperInvariant()}]", "catalog.json");
            void Write(Guid device, ulong generation, SaveRevision save, Dictionary<string, ulong>? forgotten = null)
            {
                var catalog = new SyncCatalog(SyncLibrary.CurrentFormat, generation, device, new() { [key] = entry }, new() { [key] = new() { ["battery"] = save } })
                { Forgotten = forgotten ?? new() };
                Directory.CreateDirectory(Path.GetDirectoryName(ListOf(device))!);
                File.WriteAllBytes(ListOf(device), SyncWire.Catalog(catalog));
            }
            var twins = SyncDevice.Read(root, Array.Empty<WifiSyncServer.Phone>(), true);
            Expect(twins.Count == 0, "an empty folder has no devices");
            SyncEngine.Result Sync() => new SyncEngine(work, pc, "PC", CancellationToken.None).Run(new[] { game }, new HashSet<Guid>(), null, _ => { });
            SyncCatalog? Mine()
            {
                var file = SyncLibrary.CatalogFiles(root).Where(f => f.id == pc).Select(f => f.path).FirstOrDefault();
                return file == null ? null : SyncLibrary.ParseCatalog(JsonDocument.Parse(File.ReadAllBytes(file)).RootElement);
            }
            var battery = Path.Combine(AppPaths.Saves, game.Id.ToString().ToUpperInvariant() + ".sav");
            string Here() => File.Exists(battery) ? File.ReadAllText(battery) : "";

            var old = new SaveRevision(Guid.NewGuid(), keeps, "Phone", new() { [keeps] = 1 }, DateTime.UtcNow.AddDays(-2), new() { ["sav"] = Save("older save") });
            var newer = new SaveRevision(Guid.NewGuid(), leaves, "Phone", new() { [keeps] = 1, [leaves] = 1 }, DateTime.UtcNow.AddDays(-1), new() { ["sav"] = Save("newer save") });
            Write(keeps, 1, old);
            Write(leaves, 5, newer);
            twins = SyncDevice.Read(root, new[] { new WifiSyncServer.Phone(leaves.ToString().ToUpperInvariant(), "iPhone", "", DateTime.UtcNow.AddDays(-9)) { LastSync = DateTime.UtcNow.AddDays(1) } }, true);
            Expect(twins.Count == 2 && twins[leaves].Paired == true && twins[keeps].Paired == false, "a phone that is paired and has a list is one device");
            Expect(twins[leaves].Name == "Phone (1)" && twins[keeps].Name == "Phone (2)", "two devices with one name are numbered, the first added first");
            Expect(twins[leaves].Synced > DateTime.UtcNow && twins[keeps].Synced != null, "a device's last sync is the newer of its list and its latest visit");
            Sync();
            Expect(Here() == "newer save", "the newest save is installed");

            File.Delete(ListOf(leaves));
            var waited = false;
            try { Sync(); } catch (SyncException) { waited = true; }
            Expect(waited, "a missing list nobody forgot is still waited for");
            Write(keeps, 2, old, new() { [leaves.ToString().ToUpperInvariant()] = 4 });
            waited = false;
            try { Sync(); } catch (SyncException) { waited = true; }
            Expect(waited, "a list newer than the one forgotten is still waited for");

            Write(keeps, 3, old, new() { [leaves.ToString().ToUpperInvariant()] = 5 });
            var result = Sync();
            Expect(Here() == "newer save", "forgetting a phone keeps the newest save, not the older one still listed");
            Expect(result.Conflicts.Count == 0 && result.Restored == 0, "no conflict, nothing replaced");
            var mine = Mine();
            Expect(mine != null && mine.Saves.TryGetValue(key, out var slots) && slots.TryGetValue("battery", out var listed)
                && listed.Files["sav"] == newer.Files["sav"] && listed.Clock.GetValueOrDefault(leaves) == 1 && listed.Clock.GetValueOrDefault(pc) == 1, "this PC lists that save again");
            result = Sync();
            Expect(result.Uploaded == 0 && Mine()?.Generation == mine?.Generation, "the next sync has nothing to do");

            var again = SyncLibrary.ParseCatalog(JsonDocument.Parse(SyncWire.Catalog(new SyncCatalog(2, 1, pc, new(), new()) { Forgotten = new() { ["X"] = 7 } })).RootElement);
            Expect(again.Forgotten.GetValueOrDefault("X") == 7, "forgotten devices in this PC's own list are kept");
            Expect(!Encoding.UTF8.GetString(SyncWire.Catalog(new SyncCatalog(2, 1, pc, new(), new()))).Contains("forgotten"), "nothing is written when none were");
            // A save written here while a sync is already bringing another device's is kept, and recorded by the next pass.
            var mineNow = Mine()!.Saves[key]["battery"];
            var busyPhone = Guid.NewGuid();
            SaveRevision Next(string text, ulong tick) => new(Guid.NewGuid(), busyPhone, "Phone", new(mineNow.Clock) { [busyPhone] = tick }, DateTime.UtcNow.AddHours(-2), new() { ["sav"] = Save(text) });
            Write(busyPhone, 1, Next("phone's next save", 1));
            SyncEngine.Result SyncWhile(Action during, Guid? playing = null) => new SyncEngine(work, pc, "PC", CancellationToken.None) { PlayingNow = () => playing }
                .Run(new[] { game }, new HashSet<Guid>(), null, text => { if (text.StartsWith("Restoring Battery", StringComparison.Ordinal)) during(); });
            result = SyncWhile(() => { }, game.Id);
            Expect(Here() == "newer save" && result.Restored == 0 && !result.Again, "a game started during a sync keeps its save while it is played");
            result = SyncWhile(() => File.WriteAllText(battery, "saved here during the sync"));
            Expect(Here() == "saved here during the sync" && result.Restored == 0 && result.Again, "a save written during a sync isn't replaced, and another pass is asked for");
            result = Sync();
            Expect(Here() == "saved here during the sync" && result.Conflicts.Count == 1 && !result.Again, "the next pass records it and offers both versions");
            result = new SyncEngine(work, pc, "PC", CancellationToken.None).Run(new[] { game }, new HashSet<Guid>(),
                new SyncChoice(result.Conflicts[0], result.Conflicts[0].Versions.First(v => v.Writer != pc).Id), _ => { });
            Expect(Here() == "phone's next save" && result.Conflicts.Count == 0, "choosing the phone's version puts it in place");

            var name = SyncLayout.Save("nes", new string('漢', 200), "battery", "sav", string.Concat(Enumerable.Repeat("👩‍👩‍👧‍👦", 60)), DateTime.UtcNow, romBlob.Hash);
            Expect(name.Split('/').All(part => Encoding.UTF8.GetByteCount(part) <= 255) && !name.Contains('�'), "long titles and device names fit in 255 bytes");

            // Console storage (P4): a phone's PSP save comes here, this PC's Wii save goes there, Dolphin's clock stays.
            var phone = Guid.NewGuid();
            SyncBlob Blob(string text, string file)
            {
                var temp = Path.Combine(work, "blob.tmp");
                File.WriteAllText(temp, text);
                var blob = SyncEngine.Hash(temp);
                var place = Path.Combine(root, "Saves", "Console storage", $"{file} [{blob.Hash}]");
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                File.Move(temp, place, overwrite: true);
                return blob;
            }
            const string psp = "psp/ULUS10041DATA00";
            var pspSave = new SaveRevision(Guid.NewGuid(), phone, "Phone", new() { [phone] = 1 }, DateTime.UtcNow.AddHours(-1),
                new() { ["DATA.BIN"] = Blob("phone progress", "data"), ["sce_sys/ICON0.PNG"] = Blob("icon", "icon") });
            var phoneList = Path.Combine(root, "Devices", $"Phone [{phone.ToString().ToUpperInvariant()}]", "catalog.json");
            Directory.CreateDirectory(Path.GetDirectoryName(phoneList)!);
            File.WriteAllBytes(phoneList, SyncWire.Catalog(new SyncCatalog(SyncLibrary.CurrentFormat, 1, phone, new(), new() { [SyncCatalog.ConsoleKey] = new() { [psp] = pspSave } })));
            var wiiData = Path.Combine(AppPaths.Saves, "User", "Wii", "title", "00010000", "524d4345", "data");
            Directory.CreateDirectory(wiiData);
            File.WriteAllText(Path.Combine(wiiData, "rksys.dat"), "pc progress");
            Directory.CreateDirectory(Path.Combine(AppPaths.Saves, "User", "GC"));
            File.WriteAllText(Path.Combine(AppPaths.Saves, "User", "GC", "SRAM.raw"), "clock");
            result = Sync();
            var pspFolder = Path.Combine(AppPaths.Saves, "PSP", "SAVEDATA", "ULUS10041DATA00");
            string Text(string path) => File.Exists(path) ? File.ReadAllText(path) : "";
            Expect(Text(Path.Combine(pspFolder, "DATA.BIN")) == "phone progress" && Text(Path.Combine(pspFolder, "sce_sys", "ICON0.PNG")) == "icon",
                "a phone's PSP save is put in PPSSPP's SAVEDATA folder");
            var console = Mine()?.Saves.GetValueOrDefault(SyncCatalog.ConsoleKey);
            Expect(console != null && console.TryGetValue("wii/00010000/524d4345/data", out var wii) && wii.Files.Keys.SequenceEqual(new[] { "rksys.dat" })
                && Directory.EnumerateFiles(Path.Combine(root, "Saves", "Console storage")).Any(f => f.Contains(wii.Files["rksys.dat"].Hash)),
                "this PC's Wii save is listed under console-saves and its file is in the folder");
            Expect(console != null && !console.Keys.Any(k => k.Contains("SRAM", StringComparison.OrdinalIgnoreCase)), "Dolphin's clock file isn't a save");
            File.WriteAllText(Path.Combine(pspFolder, "DATA.BIN"), "pc progress on the PSP game");
            result = Sync();
            var pspHere = Mine()?.Saves.GetValueOrDefault(SyncCatalog.ConsoleKey)?.GetValueOrDefault(psp);
            Expect(pspHere != null && pspHere.Clock.GetValueOrDefault(phone) == 1 && pspHere.Clock.GetValueOrDefault(pc) >= 1 && result.Conflicts.Count == 0,
                "playing it here follows the phone's version, with no conflict");

            // System files come only when marked (SyncConsoles). Made-up contents: no real BIOS is involved.
            var other = Guid.NewGuid();
            var list = new SyncCatalog(SyncLibrary.CurrentFormat, 1, other, new(), new())
            { Extras = new() { ["bios"] = new() { ["gba_bios.bin"] = Blob("made-up one", "one"), ["scph5501.bin"] = Blob("made-up two", "two") } } };
            var otherList = Path.Combine(root, "Devices", $"Phone [{other.ToString().ToUpperInvariant()}]", "catalog.json");
            Directory.CreateDirectory(Path.GetDirectoryName(otherList)!);
            File.WriteAllBytes(otherList, SyncWire.Catalog(list));
            Sync();
            var one = SyncBios.LocalPath("gba_bios.bin")!;
            var two = SyncBios.LocalPath("scph5501.bin")!;
            Expect(!File.Exists(one) && !File.Exists(two), "a sync brings no system file nobody marked");
            var offered = SyncConsoles.Files(SyncLibrary.Read(work), pc, SyncLibrary.Pieces(work));
            Expect(offered.Count == 2 && offered.All(f => f.Arrived && !f.Here) && offered.Any(f => f.System == "gba") && offered.Any(f => f.System == "ps1"),
                "they are listed under their consoles");
            new SyncEngine(work, pc, "PC", CancellationToken.None).DownloadSystemFiles(new HashSet<string> { "gba_bios.bin" }, _ => { });
            Expect(Text(one) == "made-up one" && !File.Exists(two), "the marked one comes, the other doesn't");
            new SyncEngine(work, pc, "PC", CancellationToken.None) { AllSystemFiles = true }.Run(new[] { game }, new HashSet<Guid>(), null, _ => { });
            Expect(Text(two) == "made-up two", "with every system file wanted, a sync brings the rest");
            SyncBios.RememberRemoval(() => File.Delete(two));
            Expect(SyncBios.Removed().Contains("scph5501.bin"), "a system file removed here is remembered");
            new SyncEngine(work, pc, "PC", CancellationToken.None) { AllSystemFiles = true }.Run(new[] { game }, new HashSet<Guid>(), null, _ => { });
            Expect(!File.Exists(two), "a removed system file doesn't come back with the next sync");
            new SyncEngine(work, pc, "PC", CancellationToken.None).DownloadSystemFiles(new HashSet<string> { "scph5501.bin" }, _ => { });
            Expect(Text(two) == "made-up two" && !SyncBios.Removed().Contains("scph5501.bin"), "downloading it on purpose brings it back");
            Expect(SyncConsoles.Of("pcsx2/bios/x.bin") == "ps2" && SyncConsoles.Of("Switch/system/prod.keys") == "nintendoSwitch"
                && SyncConsoles.Of("vice/C64/anything.bin") is var c64 && c64 == SyncConsoles.Other && SyncConsoles.Of("colecovision.rom") == "colecoVision"
                && SyncConsoles.Group("Switch/bis/system/Contents/registered/a.nca/00") == SyncBios.FirmwarePrefix, "system files are matched to their consoles");
            OnRequestCheck.Run(work, Expect);
            ConsoleCatalogs(Path.Combine(work, "consoles"), Expect);
        }
        catch (Exception error) { lines.Add("FAIL  " + error); failed = true; }
        finally { try { Directory.Delete(work, recursive: true); } catch (Exception) { } }
        lines.Add(failed ? "FAIL" : "PASS");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }

    /// Wii Miis and 3DS extra data in catalogs of their own, a 3DS title save and a Switch save matched by its owner, a
    /// Dreamcast VMU in the game's own save folder, and a device forgotten here, through a folder of their own.
    private static void ConsoleCatalogs(string work, Action<bool, string> Expect)
    {
        var root = Path.Combine(work, SyncLibrary.FolderName);
        Directory.CreateDirectory(root);
        Guid pc = Guid.NewGuid(), phone = Guid.NewGuid(), gone = Guid.NewGuid();
        string Up(Guid id) => id.ToString().ToUpperInvariant();
        string Folder(Guid id) => Path.Combine(root, "Devices", $"Phone [{Up(id)}]");
        SyncBlob Blob(string text)
        {
            var temp = Path.Combine(work, "blob.tmp");
            File.WriteAllText(temp, text);
            var blob = SyncEngine.Hash(temp);
            var place = Path.Combine(root, "Saves", "Console storage", $"made up [{blob.Hash}]");
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            File.Move(temp, place, overwrite: true);
            return blob;
        }
        SaveRevision Revision(Guid writer, ulong tick, Dictionary<string, SyncBlob> files) =>
            new(Guid.NewGuid(), writer, "Phone", new() { [writer] = tick }, DateTime.UtcNow.AddHours(-1), files);
        void Write(Guid device, string file, SyncCatalog catalog, bool side = false)
        {
            Directory.CreateDirectory(Folder(device));
            File.WriteAllBytes(Path.Combine(Folder(device), file), SyncWire.Catalog(catalog, side));
        }
        string Text(string path) => File.Exists(path) ? File.ReadAllText(path) : "";

        var rom = Path.Combine(work, "Sonic.gdi");
        File.WriteAllText(rom, "a made-up disc");
        var romBlob = SyncEngine.Hash(rom);
        var game = new Game { Title = "Sonic", System = GameSystem.dreamcast, Path = rom, SizeBytes = romBlob.Size };
        var key = SyncLibrary.SingleFileKey("dreamcast", romBlob.Hash);
        var entry = new SyncedGame("Sonic", "dreamcast", "Sonic.gdi", new() { ["Sonic.gdi"] = romBlob }, null);

        // The phone: Miis in miis.json, a 3DS title save and a Switch save under console-saves, a VMU under the game.
        const string id0 = "0123456789abcdef0123456789abcdef", id1 = "fedcba9876543210fedcba9876543210";
        var title3ds = $"3ds/{id0}/{id1}/title/00040000/0012ab00/data";
        const string switchSlot = "switch/0100000000010000-1-0", lonely = "switch/0100000000020000-1-0";
        var miis = Revision(phone, 3, new() { ["save"] = Blob("phone miis") });
        var phoneSaves = new Dictionary<string, Dictionary<string, SaveRevision>>
        {
            [SyncCatalog.ConsoleKey] = new()
            {
                [title3ds] = Revision(phone, 1, new() { ["00000001/save.bin"] = Blob("3ds progress") }),
                [switchSlot] = Revision(phone, 1, new() { ["save.dat"] = Blob("switch progress") }),
                [lonely] = Revision(phone, 1, new() { ["save.dat"] = Blob("not played here") }),
            },
            [key] = new() { ["dc-vmu/Sonic.A1.bin"] = Revision(phone, 1, new() { ["save"] = Blob("vmu from the phone") }) },
        };
        Write(phone, "catalog.json", new SyncCatalog(SyncLibrary.CurrentFormat, 1, phone, new() { [key] = entry }, phoneSaves));
        Write(phone, "miis.json", new SyncCatalog(SyncLibrary.CurrentFormat, 3, phone, new(), new() { [SyncCatalog.ConsoleKey] = new() { [ConsoleStorage.Miis] = miis } }), side: true);
        Write(gone, "catalog.json", new SyncCatalog(SyncLibrary.CurrentFormat, 1, gone, new(), new()));

        // This PC: a Switch save folder the game made, still empty (owner in ExtraData0), and 3DS extra data with a file of the game's own beside it.
        var ryujinx = Path.Combine(AppPaths.Root, "Emulators", "Ryujinx", "bis", "user", "save", "0000000000000007");
        Directory.CreateDirectory(Path.Combine(ryujinx, "0"));
        Directory.CreateDirectory(Path.Combine(ryujinx, "1"));
        var extra = new byte[0x40];
        BitConverter.GetBytes(0x0100000000010000UL).CopyTo(extra, 0);
        extra[0x20] = 1;
        File.WriteAllBytes(Path.Combine(ryujinx, "ExtraData0"), extra);
        var extdata = Path.Combine(AppPaths.Saves, "Azahar", "sdmc", "Nintendo 3DS", id0, id1, "extdata", "00000000", "0000abcd");
        Directory.CreateDirectory(Path.Combine(extdata, "user"));
        File.WriteAllText(Path.Combine(extdata, "user", "data"), "extra data");
        File.WriteAllText(Path.Combine(extdata, "other"), "not the archive's");
        Directory.CreateDirectory(CoreSaveFoldersCheck(game));
        File.WriteAllText(Path.Combine(CoreSaveFoldersCheck(game), "Sonic.A2.bin"), "vmu from the pc");

        SyncEngine Engine(params Guid[] forget) => new(work, pc, "PC", CancellationToken.None) { Forget = forget.ToHashSet() };
        var engine = Engine();
        var result = engine.Run(new[] { game }, new HashSet<Guid>(), null, _ => { });
        var miiFile = Path.Combine(AppPaths.Saves, "User", "Wii", "shared2", "menu", "FaceLib", "RFL_DB.dat");
        Expect(Text(miiFile) == "phone miis", "a phone's Miis come from its miis.json");
        Expect(Text(Path.Combine(AppPaths.Saves, "Azahar", "sdmc", "Nintendo 3DS", id0, id1, "title", "00040000", "0012ab00", "data", "00000001", "save.bin")) == "3ds progress",
            "a phone's 3DS save is put in Azahar's folder");
        Expect(Text(Path.Combine(ryujinx, "0", "save.dat")) == "switch progress" && !Directory.Exists(Path.Combine(ryujinx, "1")),
            "a phone's Switch save goes in the folder of the game that owns it, and the working copy goes");
        Expect(engine.Warnings.Count == 1 && result.Conflicts.Count == 0, "a Switch save of a game that hasn't saved here waits, with a note");
        Expect(Text(Path.Combine(CoreSaveFoldersCheck(game), "Sonic.A1.bin")) == "vmu from the phone", "a phone's VMU goes in the game's own save folder");

        SyncCatalog Read(string file) => SyncLibrary.ParseCatalog(JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "Devices", $"PC [{Up(pc)}]", file))).RootElement);
        var main = Read("catalog.json");
        var mainText = File.ReadAllText(Path.Combine(root, "Devices", $"PC [{Up(pc)}]", "catalog.json"));
        Expect(main.Saves.GetValueOrDefault(key)?.ContainsKey("dc-vmu/Sonic.A2.bin") == true, "this PC's VMU is listed under the game");
        Expect(!mainText.Contains("wiiMiis") && !mainText.Contains("3ds-extdata/"), "the main list holds no Miis or 3DS extra data");
        var side = Read("3ds-extdata.json");
        var slot = $"3ds-extdata/{id0}/{id1}/extdata/00000000/0000abcd";
        Expect(side.Generation == 1 && side.Saves[SyncCatalog.ConsoleKey].TryGetValue(slot, out var ext) && ext.Files.Keys.SequenceEqual(new[] { "user/data" }),
            "this PC's 3DS extra data is in 3ds-extdata.json, the archive's own files only");

        File.WriteAllText(miiFile, "pc miis");
        Engine().Run(new[] { game }, new HashSet<Guid>(), null, _ => { });
        var mine = Read("miis.json");
        var listed = mine.Saves[SyncCatalog.ConsoleKey][ConsoleStorage.Miis];
        Expect(mine.Generation == listed.Clock[pc] && listed.Clock.GetValueOrDefault(phone) == 3, "a Mii change here goes in this PC's miis.json, following the phone's");
        Expect(Read("3ds-extdata.json").Generation == 1, "unchanged extra data isn't written again");

        Directory.Delete(Folder(gone), recursive: true);
        string? missing = null;
        try { Engine().Run(new[] { game }, new HashSet<Guid>(), null, _ => { }); }
        catch (SyncMissingException error) { missing = error.Device == gone ? error.DeviceName : "another device"; }
        Expect(missing == "Phone", "a device whose list went is named, to carry on without it");
        var forgetting = Engine(gone);
        forgetting.Run(new[] { game }, new HashSet<Guid>(), null, _ => { });
        Expect(forgetting.Forgot.Contains(gone) && Read("catalog.json").Forgotten.ContainsKey(Up(gone)), "carrying on without it notes it as forgotten");
        var forgetPhone = Engine(phone);
        forgetPhone.Run(new[] { game }, new HashSet<Guid>(), null, _ => { });
        Expect(!Directory.Exists(Folder(phone)) && Read("catalog.json").Forgotten.ContainsKey(Up(phone)), "forgetting a device takes its lists out of the folder");
        Expect(Engine().Run(new[] { game }, new HashSet<Guid>(), null, _ => { }).Conflicts.Count == 0, "the next sync doesn't wait for it");
    }

    private static string CoreSaveFoldersCheck(Game game) => Emulation.CoreSaveFolders.Folder("flycast_libretro", game.Id);
}
