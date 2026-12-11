using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// `KestrelLab.exe --nand-check <report.txt>` (CI only): builds a tiny Wii NAND in memory with made-up keys and a few
/// files, encrypts it as a BootMii backup would, and checks that WiiNand decrypts and merges it as Dolphin expects.
/// No real NAND, keys or system software is involved.
public static partial class WiiNand
{
    /// A NAND image kept in memory as the parts that were written (the rest reads as zeros).
    private sealed class SparseImage : IImage
    {
        private const int Chunk = 0x10000;
        private readonly Dictionary<long, byte[]> _chunks = new();
        public SparseImage(long length) => Length = length;
        public long Length { get; }

        public void Write(long offset, ReadOnlySpan<byte> bytes)
        {
            while (bytes.Length > 0)
            {
                var index = offset / Chunk;
                var within = (int)(offset % Chunk);
                if (!_chunks.TryGetValue(index, out var chunk)) _chunks[index] = chunk = new byte[Chunk];
                var length = Math.Min(Chunk - within, bytes.Length);
                bytes[..length].CopyTo(chunk.AsSpan(within));
                bytes = bytes[length..];
                offset += length;
            }
        }

        public void Read(long offset, Span<byte> into)
        {
            while (into.Length > 0)
            {
                var index = offset / Chunk;
                var within = (int)(offset % Chunk);
                var length = Math.Min(Chunk - within, into.Length);
                if (_chunks.TryGetValue(index, out var chunk)) chunk.AsSpan(within, length).CopyTo(into);
                else into[..length].Clear();
                into = into[length..];
                offset += length;
            }
        }

        /// Writes `bytes` at a plain (ECC-free) NAND offset: with ECC, each 0x800-byte page is followed by 0x40 spare bytes.
        public void WritePlain(long offset, ReadOnlySpan<byte> bytes, bool ecc)
        {
            if (!ecc) { Write(offset, bytes); return; }
            while (bytes.Length > 0)
            {
                var page = offset / 0x800;
                var within = (int)(offset % 0x800);
                var length = Math.Min(0x800 - within, bytes.Length);
                Write(page * 0x840 + within, bytes[..length]);
                bytes = bytes[length..];
                offset += length;
            }
        }

        public void SaveTo(string path)
        {
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
            file.SetLength(Length);
            foreach (var (index, chunk) in _chunks.OrderBy(pair => pair.Key))
            {
                file.Position = index * Chunk;
                file.Write(chunk, 0, (int)Math.Min(Chunk, Length - index * Chunk));
            }
        }
    }

    private sealed record FakeFile(string Path, byte[] Data);

    /// The made-up console's files (NAND paths). The title.tmd is a TMD's start: signature type 0x00010001 and the
    /// Mii Channel's title id at 0x18C, longer than one cluster so its cluster chain is followed.
    private static List<FakeFile> FakeFiles(Random random)
    {
        byte[] Bytes(int count) { var data = new byte[count]; random.NextBytes(data); return data; }
        var tmd = Bytes(0x4000 + 0x123);
        tmd[0] = 0; tmd[1] = 1; tmd[2] = 0; tmd[3] = 1;
        BinaryPrimitives.WriteUInt64BigEndian(tmd.AsSpan(0x18C), 0x0001000248414341);
        return new List<FakeFile>
        {
            new("/title/00010002/48414341/content/title.tmd", tmd),
            new("/title/00010002/48414341/content/00000001.app", Bytes(0x8000 + 7)),
            new("/title/00010000/52535045/data/banner.bin", Bytes(0x60A0)),
            new("/title/00010000/52535045/data/rs.dat", Bytes(100)),
            new("/ticket/00010002/48414341.tik", Bytes(0x2A4)),
            new("/shared2/menu/FaceLib/RFL_DB.dat", Bytes(0x1000)),
            new("/shared2/sys/SYSCONF", Bytes(0x4000)),
            new("/shared2/a:b__c", Bytes(12)),
            new("/sys/uid.sys", Bytes(0x60)),
            new("/tmp/left-out.bin", Bytes(64)),
        };
    }

    /// Builds the BootMii image of `files` (encrypted with `key`): an older superblock with an empty file table at a
    /// later slot and the current one at an earlier slot, so the newest is the one read.
    private static SparseImage BuildImage(List<FakeFile> files, byte[] key, bool ecc, byte[]? appendKeys)
    {
        const int clusterSize = 0x4000;
        var plainLength = ecc ? BootMii.EccSize : BootMii.PlainSize;
        var image = new SparseImage(plainLength + (appendKeys?.Length ?? 0));
        if (appendKeys != null) image.Write(plainLength, appendKeys);

        // The file table: directories and files as SFFS entries (name[12], mode, attr, sub, sib, size...).
        var entries = new List<(string name, int mode, int sub, int sib, int size)> { ("/", 2, 0xFFFF, 0xFFFF, 0) };
        var children = new Dictionary<int, List<int>> { [0] = new() };
        var fat = new ushort[0x8000];
        var nextCluster = 0x40;
        using var aes = Aes.Create();
        aes.Key = key;

        int FolderFor(string[] parts)
        {
            var parent = 0;
            foreach (var part in parts)
            {
                var found = children[parent].FirstOrDefault(i => entries[i].name == part && entries[i].mode == 2, -1);
                if (found < 0)
                {
                    entries.Add((part, 2, 0xFFFF, 0xFFFF, 0));
                    found = entries.Count - 1;
                    children[found] = new();
                    children[parent].Add(found);
                }
                parent = found;
            }
            return parent;
        }

        foreach (var file in files)
        {
            var parts = file.Path.Trim('/').Split('/');
            var folder = FolderFor(parts[..^1]);
            // Clusters three apart, so the chain (not the order on the chip) is what's followed.
            var count = (file.Data.Length + clusterSize - 1) / clusterSize;
            var clusters = Enumerable.Range(0, count).Select(i => nextCluster + i * 3).ToList();
            nextCluster += count * 3 + 1;
            for (var i = 0; i < count; i++)
            {
                fat[clusters[i]] = (ushort)(i + 1 < count ? clusters[i + 1] : 0xFFFB);
                var plain = new byte[clusterSize];
                file.Data.AsSpan(i * clusterSize, Math.Min(clusterSize, file.Data.Length - i * clusterSize)).CopyTo(plain);
                var encrypted = aes.EncryptCbc(plain, new byte[16], PaddingMode.None);
                image.WritePlain((long)clusters[i] * clusterSize, encrypted, ecc);
            }
            entries.Add((parts[^1], 1, count > 0 ? clusters[0] : 0xFFFF, 0xFFFF, file.Data.Length));
            children[folder].Add(entries.Count - 1);
        }
        // Links: each folder's sub is its first child, each child's sib the next.
        for (var parent = 0; parent < entries.Count; parent++)
        {
            if (!children.TryGetValue(parent, out var list) || list.Count == 0) continue;
            var folderEntry = entries[parent];
            folderEntry.sub = list[0];
            entries[parent] = folderEntry;
            for (var i = 0; i + 1 < list.Count; i++)
            {
                var child = entries[list[i]];
                child.sib = list[i + 1];
                entries[list[i]] = child;
            }
        }

        byte[] Superblock(uint version, bool withFiles)
        {
            var block = new byte[0x40000];
            "SFFS"u8.CopyTo(block);
            BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(4), version);
            for (var i = 0; i < fat.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(0x0C + i * 2), fat[i]);
            var list = withFiles ? entries : new List<(string name, int mode, int sub, int sib, int size)> { ("/", 2, 0xFFFF, 0xFFFF, 0) };
            for (var i = 0; i < list.Count; i++)
            {
                var at = 0x1000C + i * 0x20;
                Encoding.UTF8.GetBytes(list[i].name == "/" ? "" : list[i].name).CopyTo(block.AsSpan(at, 12));
                block[at + 12] = (byte)list[i].mode;
                BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(at + 14), (ushort)list[i].sub);
                BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(at + 16), (ushort)list[i].sib);
                BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(at + 18), (uint)list[i].size);
            }
            return block;
        }
        image.WritePlain(0x1FC0_0000 + 3L * 0x40000, Superblock(9, withFiles: true), ecc);
        image.WritePlain(0x1FC0_0000 + 15L * 0x40000, Superblock(5, withFiles: false), ecc);
        return image;
    }

    /// The host path Dolphin uses for a NAND path (each name escaped as Common::EscapeFileName does).
    private static string HostPath(string root, string nandPath) =>
        Path.Combine(new[] { root }.Concat(nandPath.Trim('/').Split('/').Select(n => EscapedName(Encoding.UTF8.GetBytes(n)))).ToArray());

    /// Runs the check and writes its report. Returns 0 when everything held.
    public static int SelfCheck(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Check(bool ok, string what)
        {
            lines.Add((ok ? "ok   " : "FAIL ") + what);
            failed |= !ok;
        }

        var work = Path.Combine(AppPaths.Root, "nand-check");
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            Directory.CreateDirectory(work);
            var random = new Random(1234);
            var files = FakeFiles(random);
            var key = new byte[16];
            random.NextBytes(key);
            var keys = new byte[BootMii.KeysSize];
            random.NextBytes(keys);
            key.CopyTo(keys, 0x158);
            var included = files.Where(f => !f.Path.StartsWith("/tmp/")).ToList();

            bool Matches(string root, out string detail)
            {
                foreach (var file in included)
                {
                    var host = HostPath(root, file.Path);
                    if (!File.Exists(host)) { detail = $"missing {file.Path}"; return false; }
                    if (!File.ReadAllBytes(host).AsSpan().SequenceEqual(file.Data)) { detail = $"wrong bytes in {file.Path}"; return false; }
                }
                if (Directory.Exists(Path.Combine(root, "tmp"))) { detail = "tmp was taken"; return false; }
                detail = "";
                return true;
            }

            // 1. Plain image, keys.bin beside it.
            var plainOut = Path.Combine(work, "plain");
            var (written, writeFailed) = BootMii.Extract(BuildImage(files, key, ecc: false, appendKeys: null), keys, plainOut, CancellationToken.None);
            var plainMatches = Matches(plainOut, out var plainDetail);
            Check(written == included.Count && writeFailed == 0 && plainMatches,
                $"plain nand.bin + keys.bin: {written} files written, {writeFailed} failed {plainDetail}");
            Check(File.Exists(Path.Combine(plainOut, "shared2", "a__3a__b__5f____5f__c")), "names escaped as Dolphin does (a:b__c -> a__3a__b__5f____5f__c)");

            // 2. ECC image with the keys at its end.
            var eccOut = Path.Combine(work, "ecc");
            (written, writeFailed) = BootMii.Extract(BuildImage(files, key, ecc: true, appendKeys: keys), null, eccOut, CancellationToken.None);
            var eccMatches = Matches(eccOut, out var eccDetail);
            Check(written == included.Count && writeFailed == 0 && eccMatches,
                $"ECC nand.bin with keys appended: {written} files written {eccDetail}");

            // 3. Another Wii's keys.
            var otherKeys = (byte[])keys.Clone();
            otherKeys[0x158] ^= 0xFF;
            string? refused = null;
            try { BootMii.Extract(BuildImage(files, key, ecc: false, appendKeys: null), otherKeys, Path.Combine(work, "wrong"), CancellationToken.None); }
            catch (Problem problem) { refused = problem.Message; }
            Check(refused?.Contains("don't belong") == true, $"keys from another Wii refused: {refused ?? "not refused"}");

            // 4. A size that isn't a NAND.
            refused = null;
            try { BootMii.Extract(new SparseImage(12345), keys, Path.Combine(work, "small"), CancellationToken.None); }
            catch (Problem problem) { refused = problem.Message; }
            Check(refused != null, $"a file of the wrong size refused: {refused ?? "not refused"}");

            // 5. The whole import from files on disk (nand.bin and keys.bin picked together) into an empty NAND.
            var nandFile = Path.Combine(work, "backup", "nand.bin");
            var keysFile = Path.Combine(work, "backup", "keys.bin");
            Directory.CreateDirectory(Path.GetDirectoryName(nandFile)!);
            BuildImage(files, key, ecc: false, appendKeys: null).SaveTo(nandFile);
            File.WriteAllBytes(keysFile, keys);
            var nand = Path.Combine(work, "Saves", "User", "Wii");
            var backups = Path.Combine(work, "Wii import backups");
            var scratch = Path.Combine(work, "unpacking");
            var first = ImportInto(new[] { keysFile, nandFile }, new WiiNandImportOptions(), nand, backups, scratch, null, CancellationToken.None);
            var firstMatches = Matches(nand, out var firstDetail);
            Check(first.Succeeded && first.Added == included.Count && first.Replaced == 0 && first.HasMiiChannel && firstMatches,
                $"import into an empty NAND: {first.Summary} {string.Join(" ", first.Problems)} {firstDetail}");
            Check(!Directory.Exists(scratch), "the decrypted copy is removed afterwards");
            Check(File.Exists(nandFile), "the player's nand.bin is left where it was");
            var tmd = MiiChannelTmdIn(nand);
            Check(RomIdentifier.Classify(tmd) == GameSystem.wii, $"the Mii Channel's title.tmd is a Wii title ({RomIdentifier.Classify(tmd)?.ToString() ?? "none"})");

            // 6. Kestrel Lab's own save, Miis and uid.sys differ: kept unless asked, and the replaced ones backed up.
            var ownSave = Path.Combine(nand, "title", "00010000", "52535045", "data", "banner.bin");
            File.Delete(Path.Combine(nand, "title", "00010000", "52535045", "data", "rs.dat"));
            File.WriteAllBytes(ownSave, new byte[] { 1, 2, 3 });
            File.WriteAllBytes(Path.Combine(nand, "shared2", "menu", "FaceLib", "RFL_DB.dat"), new byte[] { 4, 5, 6 });
            File.WriteAllBytes(Path.Combine(nand, "sys", "uid.sys"), new byte[] { 7, 8, 9 });
            File.Delete(Path.Combine(nand, "shared2", "sys", "SYSCONF"));
            var source = Path.Combine(work, "folder", "User", "Wii");
            BootMii.Extract(BuildImage(files, key, ecc: false, appendKeys: null), keys, source, CancellationToken.None);
            var kept = ImportInto(new[] { Path.Combine(work, "folder") }, new WiiNandImportOptions(), nand, backups, scratch, null, CancellationToken.None);
            Check(kept.Succeeded && kept.Added == 1 && kept.Replaced == 0 && kept.Kept.Count == 2
                  && File.ReadAllBytes(ownSave).Length == 3 && File.ReadAllBytes(Path.Combine(nand, "sys", "uid.sys")).Length == 3,
                $"an extracted folder (a Dolphin user folder): {kept.Summary}");
            Check(Directory.Exists(source) && File.Exists(Path.Combine(source, "sys", "uid.sys")), "the player's folder is copied, not moved");

            var replaced = ImportInto(new[] { source }, new WiiNandImportOptions(ReplaceSaves: true, ReplaceMiis: true), nand, backups, scratch, null, CancellationToken.None);
            var backedUpSave = replaced.BackupFolder is string folder ? Path.Combine(folder, "title", "00010000", "52535045", "data", "banner.bin") : "";
            var backedUpMiis = replaced.BackupFolder is string folder2 ? Path.Combine(folder2, "shared2", "menu", "FaceLib", "RFL_DB.dat") : "";
            Check(replaced.Succeeded && replaced.Replaced == 3 && replaced.Kept.Count == 0
                  && File.ReadAllBytes(ownSave).Length == 0x60A0 && File.Exists(backedUpSave) && File.ReadAllBytes(backedUpSave).Length == 3
                  && File.Exists(backedUpMiis) && File.ReadAllBytes(Path.Combine(nand, "sys", "uid.sys")).Length == 3,
                $"saves and Miis replaced when asked, Kestrel Lab's kept in the backups: {replaced.Summary}");

            // 7. Kestrel Lab's own NAND picked as the source.
            var self = ImportInto(new[] { nand }, new WiiNandImportOptions(), nand, backups, scratch, null, CancellationToken.None);
            Check(!self.Succeeded, $"its own Wii storage refused as a source: {self.Summary}");
        }
        catch (Exception error)
        {
            Check(false, "unexpected: " + error);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); } catch (Exception) { }
        }

        // Report only: the copy's Dolphin core and its NAND-title export.
        var dll = Path.Combine(AppPaths.Cores, "dolphin_libretro.dll");
        lines.Add(File.Exists(dll)
            ? $"info dolphin_libretro.dll {(CoreBootsNandTitlesIn(dll) ? "has" : "LACKS")} {NandTitleExport}"
            : "info no dolphin_libretro.dll in this copy");
        lines.Add($"info NAND folder: {Root}");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }
}
