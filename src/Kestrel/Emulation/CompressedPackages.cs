using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Kestrel.Models;
using SharpCompress.Compressors.ZStandard;

namespace Kestrel.Emulation;

/// Compressed Switch packages (.nsz and .xcz, made by the nsz tool), for Ryujinx, which only opens .nsp and .xci. A
/// package is unpacked once into an .nsp in the data folder's Cache\Packages (reused while the file is unchanged, the
/// least recently used removed first when the disk runs short), the library keeps the compressed file. Lichii opens
/// them as they are.
///
/// The format (nsz's NCZ): each content file (.ncz) keeps its first 0x4000 bytes (the NCA header) as they are, then
/// "NCZSECTN", the section count and 0x40 bytes a section (offset, size, crypto type, key, counter), then optionally
/// "NCZBLOCK" (block size and each block's compressed size), then the zstd-compressed body: the NCA from 0x4000 on,
/// decrypted. Unpacking compresses nothing back: the sections with crypto type 3 or 4 are encrypted again with AES-CTR
/// under the key and counter the file carries (counter's high 8 bytes, the offset / 16 below), so no keys are needed.
/// An .xcz is an XCI whose secure partition holds .ncz files; its contents become an .nsp the same way.
public static class CompressedPackages
{
    private const long HeaderSize = 0x4000;
    private const int Chunk = 1 << 20;
    private const int MaxSections = 64;

    public static bool IsCompressed(string path) =>
        path.EndsWith(".nsz", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".xcz", StringComparison.OrdinalIgnoreCase);

    private static string Folder => AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "Packages"));

    /// The file to hand Ryujinx: the package unpacked into an .nsp (once), or the path as it is.
    public static string Playable(string path, IReadOnlySet<string>? keep = null)
    {
        if (!IsCompressed(path)) return path;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())))[..16];
        var folder = Path.Combine(Folder, key);
        var target = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".nsp");
        var source = new FileInfo(path);
        if (!File.Exists(target) || File.GetLastWriteTimeUtc(target) < source.LastWriteTimeUtc)
        {
            var entries = Contents(path);
            var size = entries.Sum(e => e.UnpackedSize) + (1L << 20);
            MakeRoom(size, keep, folder);
            Directory.CreateDirectory(folder);
            var started = DateTime.UtcNow;
            Log.Write($"packages: unpacking {Path.GetFileName(path)} ({source.Length >> 20} MB) into {size >> 20} MB");
            try { Write(path, entries, target + ".tmp"); }
            catch { try { File.Delete(target + ".tmp"); } catch (IOException) { } throw; }
            File.Move(target + ".tmp", target, overwrite: true);
            Log.Write($"packages: unpacked {Path.GetFileName(path)} in {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
        }
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow);
        return target;
    }

    /// Frees space for an unpacked package: the least recently used ones go first, never one this game needs now.
    private static void MakeRoom(long size, IReadOnlySet<string>? keep, string own)
    {
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Folder))!);
        const long spare = 2L << 30;
        var old = new DirectoryInfo(Folder).GetDirectories().Where(d => !string.Equals(d.FullName, own, StringComparison.OrdinalIgnoreCase)
            && !(keep?.Any(k => k.StartsWith(d.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) ?? false))
            .OrderBy(d => d.LastWriteTimeUtc).ToList();
        foreach (var dir in old)
        {
            if (drive.AvailableFreeSpace >= size + spare) break;
            try { dir.Delete(recursive: true); Log.Write($"packages: removed {dir.Name} for room"); } catch (IOException) { }
        }
        if (drive.AvailableFreeSpace < size + spare)
            throw new IOException($"This compressed game needs {Math.Ceiling(size / 1e9):0} GB free on {drive.Name} to be unpacked for playing.");
    }

    /// One file of the package: where it is, its name in the .nsp, and its size there.
    private sealed record Entry(string Name, long Offset, long Size, bool Compressed, long UnpackedSize);

    /// The files an .nsz (a PFS0) or .xcz (its secure partition) holds.
    private static List<Entry> Contents(string path)
    {
        using var file = File.OpenRead(path);
        var magic = new byte[4];
        file.ReadExactly(magic);
        List<(string name, long offset, long size)> raw;
        if (magic.AsSpan().SequenceEqual("PFS0"u8))
        {
            raw = ReadPartition(file, 0, 0x18, out var data);
            raw = raw.Select(e => (e.name, data + e.offset, e.size)).ToList();
        }
        else
        {
            var head = Read(file, 0x100, 0x40);
            if (!head.AsSpan(0, 4).SequenceEqual("HEAD"u8)) throw new InvalidDataException("This file isn't a compressed Switch package.");
            var rootOffset = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(0x30));
            var root = ReadPartition(file, rootOffset, 0x40, out var rootData);
            var secure = root.FirstOrDefault(e => e.name == "secure");
            if (secure.name == null) throw new InvalidDataException("This package has no game partition.");
            raw = ReadPartition(file, rootData + secure.offset, 0x40, out var secureData);
            raw = raw.Select(e => (e.name, secureData + e.offset, e.size)).ToList();
        }
        var list = new List<Entry>();
        foreach (var (name, offset, size) in raw)
        {
            if (!name.EndsWith(".ncz", StringComparison.OrdinalIgnoreCase)) { list.Add(new Entry(name, offset, size, false, size)); continue; }
            var (sections, _, _) = Sections(file, offset, size);
            var end = Math.Max(HeaderSize, sections.Max(s => s.Offset + s.Size));
            list.Add(new Entry(Path.ChangeExtension(name, ".nca"), offset, size, true, end));
        }
        return list;
    }

    private static byte[] Read(Stream file, long at, int count)
    {
        var bytes = new byte[count];
        file.Position = at;
        file.ReadExactly(bytes);
        return bytes;
    }

    /// A PFS0 (0x18-byte entries) or HFS0 (0x40-byte entries): names, offsets from the data start, sizes.
    private static List<(string name, long offset, long size)> ReadPartition(Stream file, long at, int entrySize, out long dataStart)
    {
        var head = Read(file, at, 16);
        var count = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
        var names = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(8));
        if (count is <= 0 or > 4096 || names is < 0 or > 1 << 20) throw new InvalidDataException("This package's file list couldn't be read.");
        var table = Read(file, at + 16, count * entrySize + names);
        dataStart = at + 16 + table.Length;
        var list = new List<(string, long, long)>();
        for (var i = 0; i < count; i++)
        {
            var e = table.AsSpan(i * entrySize);
            var nameAt = count * entrySize + BinaryPrimitives.ReadInt32LittleEndian(e[16..]);
            var nameEnd = Array.IndexOf(table, (byte)0, nameAt);
            list.Add((Encoding.UTF8.GetString(table, nameAt, (nameEnd < 0 ? table.Length : nameEnd) - nameAt),
                BinaryPrimitives.ReadInt64LittleEndian(e), BinaryPrimitives.ReadInt64LittleEndian(e[8..])));
        }
        return list;
    }

    private sealed record Section(long Offset, long Size, long Crypto, byte[] Key, byte[] Counter)
    {
        public bool Ctr => Crypto is 3 or 4;
    }

    private sealed record Blocks(int Exponent, long Size, uint[] Sizes);

    /// An .ncz's sections, its block table if it has one, and where the compressed body starts.
    private static (List<Section> sections, Blocks? blocks, long body) Sections(Stream file, long at, long size)
    {
        var head = Read(file, at + HeaderSize, 16);
        if (!head.AsSpan(0, 8).SequenceEqual("NCZSECTN"u8)) throw new InvalidDataException("A file in this package isn't compressed the way Kestrel Lab reads.");
        var count = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(8));
        if (count is <= 0 or > MaxSections) throw new InvalidDataException("A file in this package has a bad section list.");
        var table = Read(file, at + HeaderSize + 16, (int)count * 0x40);
        var sections = new List<Section>();
        for (var i = 0; i < count; i++)
        {
            var e = table.AsSpan(i * 0x40, 0x40);
            var s = new Section(BinaryPrimitives.ReadInt64LittleEndian(e), BinaryPrimitives.ReadInt64LittleEndian(e[8..]),
                BinaryPrimitives.ReadInt64LittleEndian(e[16..]), e.Slice(32, 16).ToArray(), e.Slice(48, 16).ToArray());
            if (s.Offset < 0 || s.Size < 0 || s.Crypto is not (0 or 1 or 3 or 4)) throw new InvalidDataException("A file in this package has a section Kestrel Lab can't unpack.");
            sections.Add(s);
        }
        var blockAt = at + HeaderSize + 16 + count * 0x40;
        Blocks? blocks = null;
        var body = blockAt;
        if (blockAt + 0x18 <= at + size)
        {
            var fixedPart = Read(file, blockAt, 0x18);
            if (fixedPart.AsSpan(0, 8).SequenceEqual("NCZBLOCK"u8))
            {
                var exponent = fixedPart[11];
                var n = BinaryPrimitives.ReadInt32LittleEndian(fixedPart.AsSpan(12));
                var total = BinaryPrimitives.ReadInt64LittleEndian(fixedPart.AsSpan(16));
                if (exponent is < 14 or > 30 || n <= 0 || n != (total + (1L << exponent) - 1) >> exponent)
                    throw new InvalidDataException("A file in this package has a bad block table.");
                var sizes = Read(file, blockAt + 0x18, n * 4);
                blocks = new Blocks(exponent, total, Enumerable.Range(0, n).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(sizes.AsSpan(i * 4))).ToArray());
                body = blockAt + 0x18 + n * 4L;
            }
        }
        return (sections, blocks, body);
    }

    /// Writes the .nsp: a PFS0 of every file, .ncz files decompressed back into .nca.
    private static void Write(string path, List<Entry> entries, string target)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        var names = new MemoryStream();
        var nameOffsets = new List<int>();
        foreach (var entry in entries)
        {
            nameOffsets.Add((int)names.Length);
            names.Write(Encoding.UTF8.GetBytes(entry.Name));
            names.WriteByte(0);
        }
        // The header is padded to 0x20, as the nsz tool and others write it.
        while ((16 + entries.Count * 0x18 + names.Length) % 0x20 != 0) names.WriteByte(0);
        var header = new byte[16 + entries.Count * 0x18];
        "PFS0"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), entries.Count);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), (int)names.Length);
        long offset = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var e = header.AsSpan(16 + i * 0x18);
            BinaryPrimitives.WriteInt64LittleEndian(e, offset);
            BinaryPrimitives.WriteInt64LittleEndian(e[8..], entries[i].UnpackedSize);
            BinaryPrimitives.WriteInt32LittleEndian(e[16..], nameOffsets[i]);
            offset += entries[i].UnpackedSize;
        }
        output.Write(header);
        names.Position = 0;
        names.CopyTo(output);
        foreach (var entry in entries)
        {
            var start = output.Position;
            if (entry.Compressed) Decompress(input, entry, output);
            else Copy(input, entry.Offset, entry.Size, output);
            if (output.Position - start != entry.UnpackedSize) throw new InvalidDataException($"{entry.Name} unpacked to the wrong size.");
        }
    }

    private static void Copy(Stream input, long at, long size, Stream output)
    {
        input.Position = at;
        var buffer = new byte[Chunk];
        while (size > 0)
        {
            var n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, size));
            if (n <= 0) throw new EndOfStreamException("This package ends early.");
            output.Write(buffer, 0, n);
            size -= n;
        }
    }

    private static void Decompress(Stream input, Entry entry, Stream output)
    {
        var (sections, blocks, bodyAt) = Sections(input, entry.Offset, entry.Size);
        Copy(input, entry.Offset, HeaderSize, output);
        using var body = blocks == null
            ? (Stream)new DecompressionStream(new Window(input, bodyAt, entry.Offset + entry.Size - bodyAt))
            : new BlockReader(input, bodyAt, blocks);
        using var aes = Aes.Create();
        var buffer = new byte[Chunk];
        var counterBuffer = new byte[Chunk];
        var padBuffer = new byte[Chunk];
        for (var position = HeaderSize; position < entry.UnpackedSize;)
        {
            var n = (int)Math.Min(Chunk, entry.UnpackedSize - position);
            body.ReadExactly(buffer, 0, n);
            foreach (var s in sections.Where(s => s.Ctr && s.Offset < position + n && s.Offset + s.Size > position))
            {
                var from = Math.Max(s.Offset, position);
                var to = Math.Min(s.Offset + s.Size, position + n);
                // CTR from the 16-byte block that holds `from`; sections start on 0x200 boundaries.
                var blockStart = from & ~15L;
                var length = (int)(((to + 15) & ~15L) - blockStart);
                var counters = counterBuffer.AsSpan(0, length);
                for (var i = 0; i < length / 16; i++)
                {
                    var block = counters.Slice(i * 16, 16);
                    s.Counter.AsSpan(0, 8).CopyTo(block);
                    BinaryPrimitives.WriteUInt64BigEndian(block[8..], (ulong)((blockStart >> 4) + i));
                }
                aes.Key = s.Key;
                var pads = padBuffer.AsSpan(0, length);
                aes.EncryptEcb(counters, pads, PaddingMode.None);
                var data = buffer.AsSpan((int)(from - position), (int)(to - from));
                var pad = pads.Slice((int)(from - blockStart), data.Length);
                for (var i = 0; i < data.Length; i++) data[i] ^= pad[i];
            }
            output.Write(buffer, 0, n);
            position += n;
        }
    }

    /// Part of a file as a stream of its own (the compressed body, for the zstd decoder).
    private sealed class Window(Stream file, long start, long length) : Stream
    {
        private long _done;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _done; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            count = (int)Math.Min(count, length - _done);
            if (count <= 0) return 0;
            file.Position = start + _done;
            var n = file.Read(buffer, offset, count);
            _done += n;
            return n;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// The body of a block-compressed .ncz, read in order: each block zstd-compressed on its own, or stored as it is
    /// when compressing didn't make it smaller.
    private sealed class BlockReader(Stream file, long start, Blocks blocks) : Stream
    {
        private readonly byte[] _block = new byte[1 << blocks.Exponent];
        private int _index = -1, _length, _used;
        private long _next = start;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => blocks.Size;
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_used == _length)
            {
                if (_index + 1 >= blocks.Sizes.Length) return 0;
                _index++;
                var want = (int)Math.Min(_block.Length, blocks.Size - ((long)_index << blocks.Exponent));
                var stored = blocks.Sizes[_index];
                var packed = new byte[stored];
                file.Position = _next;
                file.ReadExactly(packed);
                _next += stored;
                if (stored < want)
                {
                    using var z = new DecompressionStream(new MemoryStream(packed));
                    z.ReadExactly(_block, 0, want);
                }
                else Buffer.BlockCopy(packed, 0, _block, 0, want);
                _length = want;
                _used = 0;
            }
            var n = Math.Min(count, _length - _used);
            Buffer.BlockCopy(_block, _used, buffer, offset, n);
            _used += n;
            return n;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// `--package-check <report>`: an .nsz made here (solid and block bodies, plain and encrypted sections) unpacks to
    /// the very bytes it was made from. With a package (`--package-check <report> <file>`), unpacks that one into the
    /// cache instead and lists what it holds, with each file's SHA-256, to compare with the original.
    public static int SelfCheck(string report, string? package = null)
    {
        var lines = new List<string>();
        if (package != null)
        {
            try
            {
                var started = DateTime.UtcNow;
                var made = Playable(package);
                lines.Add($"unpacked: {made} ({new FileInfo(made).Length} bytes, {(DateTime.UtcNow - started).TotalSeconds:0.0} s)");
                lines.Add($"title ID: {SwitchContent.TitleId(package)?.ToString("X16") ?? "none"}, add-on: {SwitchContent.IsAddOn(package)}");
                using var file = File.OpenRead(made);
                foreach (var (name, offset, size) in ReadPartition(file, 0, 0x18, out var data))
                {
                    using var part = new Window(file, data + offset, size);
                    lines.Add($"{name} {size} {Convert.ToHexString(SHA256.HashData(part))}");
                }
                File.WriteAllLines(report, lines);
                return 0;
            }
            catch (Exception error) { lines.Add("failed: " + error); File.WriteAllLines(report, lines); return 1; }
        }
        var ok = true;
        void Check(bool good, string what) { ok &= good; lines.Add((good ? "ok    " : "FAIL  ") + what); }
        var folder = Path.Combine(Path.GetTempPath(), "kestrel-package-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var random = new Random(7);
            var nca = new byte[HeaderSize + 0x30000];
            random.NextBytes(nca);
            // Half of each 8 KB zeroed, so zstd can shrink it, as it does a real game's.
            for (var at = (int)HeaderSize; at < nca.Length; at += 0x2000) Array.Clear(nca, at, 0x1000);
            var key = new byte[16]; random.NextBytes(key);
            var counter = new byte[16]; random.NextBytes(counter);
            // The plain NCA body: section 1 (0x4000-0x10000) unencrypted, section 2 (0x10000-end) under CTR.
            var plain = (byte[])nca.Clone();
            var encrypted = (byte[])plain.Clone();
            using (var aes = Aes.Create())
            {
                aes.Key = key;
                for (long at = 0x10000; at < encrypted.Length; at += 16)
                {
                    var block = new byte[16];
                    counter.AsSpan(0, 8).CopyTo(block);
                    BinaryPrimitives.WriteUInt64BigEndian(block.AsSpan(8), (ulong)(at >> 4));
                    var pad = aes.EncryptEcb(block, PaddingMode.None);
                    for (var i = 0; i < 16; i++) encrypted[at + i] ^= pad[i];
                }
            }
            byte[] Ncz(bool blocked)
            {
                var ms = new MemoryStream();
                ms.Write(plain, 0, (int)HeaderSize);
                ms.Write("NCZSECTN"u8);
                ms.Write(BitConverter.GetBytes(2L));
                void SectionEntry(long offset, long size, long crypto)
                {
                    ms.Write(BitConverter.GetBytes(offset)); ms.Write(BitConverter.GetBytes(size));
                    ms.Write(BitConverter.GetBytes(crypto)); ms.Write(new byte[8]); ms.Write(key); ms.Write(counter);
                }
                SectionEntry(HeaderSize, 0x10000 - HeaderSize, 1);
                SectionEntry(0x10000, plain.Length - 0x10000, 3);
                var body = plain.AsSpan((int)HeaderSize).ToArray();
                if (!blocked)
                {
                    using var z = new CompressionStream(ms);
                    z.Write(body);
                }
                else
                {
                    const int exponent = 14;
                    var count = (body.Length + (1 << exponent) - 1) >> exponent;
                    ms.Write("NCZBLOCK"u8); ms.Write(new byte[] { 2, 1, 0, exponent }); ms.Write(BitConverter.GetBytes(count));
                    ms.Write(BitConverter.GetBytes((long)body.Length));
                    var packed = new List<byte[]>();
                    for (var i = 0; i < count; i++)
                    {
                        var piece = body.AsSpan(i << exponent, Math.Min(1 << exponent, body.Length - (i << exponent))).ToArray();
                        // Every other block stored as it is, as nsz does when compressing doesn't help.
                        if (i % 2 == 1) { packed.Add(piece); continue; }
                        var one = new MemoryStream();
                        using (var z = new CompressionStream(one)) z.Write(piece);
                        if (one.Length >= piece.Length) throw new InvalidDataException("the test block didn't compress");
                        packed.Add(one.ToArray());
                    }
                    foreach (var p in packed) ms.Write(BitConverter.GetBytes((uint)p.Length));
                    foreach (var p in packed) ms.Write(p);
                }
                return ms.ToArray();
            }
            byte[] Pfs(params (string name, byte[] data)[] files)
            {
                var ms = new MemoryStream();
                var names = new MemoryStream();
                var offsets = new List<int>();
                foreach (var f in files) { offsets.Add((int)names.Length); names.Write(Encoding.UTF8.GetBytes(f.name)); names.WriteByte(0); }
                ms.Write("PFS0"u8); ms.Write(BitConverter.GetBytes(files.Length)); ms.Write(BitConverter.GetBytes((int)names.Length)); ms.Write(new byte[4]);
                long at = 0;
                for (var i = 0; i < files.Length; i++)
                {
                    ms.Write(BitConverter.GetBytes(at)); ms.Write(BitConverter.GetBytes((long)files[i].data.Length));
                    ms.Write(BitConverter.GetBytes(offsets[i])); ms.Write(new byte[4]);
                    at += files[i].data.Length;
                }
                names.Position = 0; names.CopyTo(ms);
                foreach (var f in files) ms.Write(f.data);
                return ms.ToArray();
            }
            var ticket = Encoding.ASCII.GetBytes("ticket");
            foreach (var blocked in new[] { false, true })
            {
                var path = Path.Combine(folder, blocked ? "block.nsz" : "solid.nsz");
                File.WriteAllBytes(path, Pfs(("0123456789abcdef0123456789abcdef.ncz", Ncz(blocked)), ("01000000000000000000000000000000.tik", ticket)));
                var made = Path.Combine(folder, blocked ? "block.nsp" : "solid.nsp");
                Write(path, Contents(path), made);
                var names = SwitchContent.Entries(made);
                Check(names.SequenceEqual(new[] { "0123456789abcdef0123456789abcdef.nca", "01000000000000000000000000000000.tik" }),
                    $"{(blocked ? "a block" : "a solid")} .nsz lists its files as an .nsp ({string.Join(", ", names)})");
                var bytes = File.ReadAllBytes(made);
                var parts = ReadPartition(new MemoryStream(bytes), 0, 0x18, out var data);
                var ncaPart = bytes.AsSpan((int)(data + parts[0].offset), (int)parts[0].size);
                Check(ncaPart.SequenceEqual(encrypted), $"{(blocked ? "block" : "solid")}: the content file is the original, encrypted section and all");
                Check(bytes.AsSpan((int)(data + parts[1].offset), (int)parts[1].size).SequenceEqual(ticket), $"{(blocked ? "block" : "solid")}: other files are copied as they are");
            }
        }
        catch (Exception error) { Check(false, "threw " + error); }
        finally { try { Directory.Delete(folder, recursive: true); } catch (IOException) { } }
        lines.Add(ok ? "PASS" : "FAIL");
        File.WriteAllLines(report, lines);
        return ok ? 0 : 1;
    }
}
