using System.IO.Compression;

namespace Kestrel.Models;

/// The opening bytes of a sector of a CD image kept as a CHD (version 5), read without libchdr (the iPhone's
/// CHDFirstSector). Sega CD and Saturn discs both start with a Mode 1 data track, so the track list can't tell them
/// apart; their boot headers can ("SEGADISCSYSTEM" against "SEGA SEGASATURN "). A PC-FX disc is told from a PC Engine
/// CD by the mark at the start of its first data track ("PC-FX:Hu_CD-ROM"), which is further in. Only the hunk holding
/// the wanted frame is decoded, and only as far as that frame. Hunks compressed with zlib (cdzl, zlib), LZMA (cdlz,
/// lzma), zstd (cdzs, zstd), stored as they are, or copied from another hunk of the same file are read; anything else
/// (FLAC, Huffman, a parent CHD) gives null, and the caller falls back to its guess from the track list.
public static class ChdSector
{
    private const int FrameBytes = 2448, SectorBytes = 2352;

    public static byte[]? Bytes(string path, int count = 48) => Sector(path, 0, count);

    /// The first `count` bytes of one frame's 2352-byte sector (frames counted from the start of the CHD, as chdman
    /// stores them: every track padded to a multiple of four frames).
    public static byte[]? Sector(string path, int frame, int count)
    {
        if (count <= 0 || count > SectorBytes || frame < 0) return null;
        try
        {
            using var file = File.OpenRead(path);
            byte[]? Read(ulong offset, int length)
            {
                if (length < 0 || offset > (ulong)file.Length) return null;
                file.Position = (long)offset;
                var buffer = new byte[length];
                var got = 0;
                while (got < length)
                {
                    var n = file.Read(buffer, got, length - got);
                    if (n <= 0) break;
                    got += n;
                }
                return got == length ? buffer : null;
            }
            if (Read(0, 124) is not { } header || System.Text.Encoding.ASCII.GetString(header, 0, 8) != "MComprHD" || Number(header, 12, 4) != 5) return null;
            var compressors = Enumerable.Range(0, 4).Select(i => (uint)Number(header, 16 + i * 4, 4)).ToArray();
            var logicalBytes = Number(header, 32, 8);
            var mapOffset = Number(header, 40, 8);
            var hunkBytes = (int)Number(header, 56, 4);
            var unitBytes = (int)Number(header, 60, 4);
            if (hunkBytes < FrameBytes || hunkBytes > 1 << 20 || unitBytes <= 0) return null;
            var framesPerHunk = hunkBytes / FrameBytes;
            var hunkCount = (int)((logicalBytes + (ulong)hunkBytes - 1) / (ulong)hunkBytes);
            var hunk = frame / framesPerHunk;
            var index = frame % framesPerHunk;
            if (hunk >= hunkCount) return null;

            // Where the hunk is, and how it is stored: a codec tag, or 0 for a hunk stored as it is. A hunk that repeats
            // an earlier one names that hunk instead.
            (ulong offset, int length, uint codec)? located = null;
            if (compressors[0] == 0)
            {
                // An uncompressed CHD's map is one big-endian hunk index per hunk.
                if (Read(mapOffset + (ulong)hunk * 4, 4) is not { } entry) return null;
                located = (Number(entry, 0, 4) * (ulong)hunkBytes, hunkBytes, 0);
            }
            else
            {
                if (Read(mapOffset, 16) is not { } mapHeader) return null;
                var mapBytes = (int)Number(mapHeader, 0, 4);
                if (mapBytes <= 0 || mapBytes > 16 << 20 || Read(mapOffset + 16, mapBytes) is not { } stream) return null;
                var map = new CompressedMap(stream, Number(mapHeader, 4, 6), mapHeader[12], mapHeader[13], mapHeader[14], hunkBytes, unitBytes, hunkCount);
                if (mapHeader[12] > 32 || mapHeader[13] > 32 || mapHeader[14] > 32) return null;
                for (var tries = 0; tries < 8 && located == null; tries++)
                {
                    if (map.Entry(hunk) is not { } entry) return null;
                    switch (entry.kind)
                    {
                        case >= 0 and <= 3: located = (entry.offset, entry.length, compressors[entry.kind]); break;
                        case 4: located = (entry.offset, hunkBytes, 0); break;
                        case 5:
                            // A copy of an earlier hunk of this file.
                            if (entry.offset >= (ulong)hunk) return null;
                            hunk = (int)entry.offset;
                            break;
                        default: return null;
                    }
                }
            }
            if (located is not { } at || at.length <= 0 || at.length > hunkBytes * 2 || Read(at.offset, at.length) is not { } data) return null;

            switch (at.codec)
            {
                case 0:
                {
                    var start = index * FrameBytes;
                    return data.Length >= start + count ? data[start..(start + count)] : null;
                }
                case var c when c == FourCC("cdzl") || c == FourCC("cdlz") || c == FourCC("cdzs"):
                {
                    // A CD hunk: a bit per frame for regenerated ECC, the length of the compressed sector data, the sector
                    // data (every frame's 2352 bytes back to back), then the subcode, compressed apart.
                    var eccBytes = (framesPerHunk + 7) / 8;
                    var lengthBytes = hunkBytes < 65536 ? 2 : 3;
                    if (data.Length <= eccBytes + lengthBytes) return null;
                    var length = (int)Number(data, eccBytes, lengthBytes);
                    var start = eccBytes + lengthBytes;
                    var packed = data[start..Math.Min(data.Length, start + length)];
                    var wanted = index * SectorBytes + count;
                    var plain = Decode(packed, at.codec, wanted);
                    return plain.Length >= wanted ? plain[(index * SectorBytes)..wanted] : null;
                }
                case var c when c == FourCC("zlib") || c == FourCC("lzma") || c == FourCC("zstd"):
                {
                    // A plain codec over the whole hunk: frames of 2352 bytes of sector and 96 of subcode, one after another.
                    var wanted = index * FrameBytes + count;
                    var plain = Decode(data, at.codec, wanted);
                    return plain.Length >= wanted ? plain[(index * FrameBytes)..wanted] : null;
                }
                default: return null;
            }
        }
        catch (Exception) { return null; }
    }

    private static byte[] Decode(byte[] data, uint codec, int size)
    {
        if (codec == FourCC("cdzl") || codec == FourCC("zlib")) return Inflate(data, size);
        if (codec == FourCC("cdlz") || codec == FourCC("lzma")) return Lzma.Decode(data, size);
        if (codec == FourCC("cdzs") || codec == FourCC("zstd")) return Zstd(data, size);
        return Array.Empty<byte>();
    }

    private static ulong Number(byte[] bytes, int at, int length)
    {
        ulong value = 0;
        for (var i = at; i < at + length; i++) value = value << 8 | bytes[i];
        return value;
    }

    private static uint FourCC(string tag) => tag.Aggregate(0u, (value, c) => value << 8 | c);

    /// Reads up to `size` bytes from a decompressing stream; a short output is fine (only the first sectors are wanted).
    private static byte[] ReadUpTo(Stream stream, int size)
    {
        var output = new byte[size];
        var got = 0;
        try
        {
            while (got < size)
            {
                var n = stream.Read(output, got, size - got);
                if (n <= 0) break;
                got += n;
            }
        }
        catch (Exception) { }
        return got == size ? output : output[..got];
    }

    /// Raw deflate, as libchdr's zlib codec writes it.
    private static byte[] Inflate(byte[] data, int size)
    {
        if (data.Length == 0 || size <= 0) return Array.Empty<byte>();
        using var stream = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress);
        return ReadUpTo(stream, size);
    }

    /// One zstd frame, as libchdr's zstd codecs write it.
    private static byte[] Zstd(byte[] data, int size)
    {
        if (data.Length == 0 || size <= 0) return Array.Empty<byte>();
        try
        {
            using var stream = new SharpCompress.Compressors.ZStandard.DecompressionStream(new MemoryStream(data));
            return ReadUpTo(stream, size);
        }
        catch (Exception) { return Array.Empty<byte>(); }
    }

    /// libchdr's v5 map (decompress_v5_map): a canonical Huffman code over 16 hunk types of up to 8 bits, its code
    /// lengths sent 4 bits at a time with a run-length escape (1, then a length other than 1 and a count less 3); the
    /// type of every hunk, with runs of the last type; then, in the same bit stream, each hunk's length and CRC (for
    /// compressed and stored hunks) or the hunk it repeats.
    private sealed class CompressedMap
    {
        private readonly byte[] _stream;
        private readonly ulong _firstOffset;
        private readonly int _lengthBits, _selfBits, _parentBits, _hunkBytes, _unitBytes, _hunkCount;
        private int _bit;

        public CompressedMap(byte[] stream, ulong firstOffset, int lengthBits, int selfBits, int parentBits, int hunkBytes, int unitBytes, int hunkCount)
        {
            _stream = stream; _firstOffset = firstOffset; _lengthBits = lengthBits; _selfBits = selfBits; _parentBits = parentBits;
            _hunkBytes = hunkBytes; _unitBytes = unitBytes; _hunkCount = hunkCount;
        }

        private int BitAt(int at) => at / 8 < _stream.Length ? (_stream[at / 8] >> (7 - at % 8)) & 1 : 0;

        private ulong Take(int count)
        {
            ulong value = 0;
            for (var i = 0; i < count; i++) value = value << 1 | (ulong)BitAt(_bit++);
            return value;
        }

        /// The hunk's type (0-3 a compressor, 4 stored, 5 a copy of hunk `offset`, 6 from the parent) and where it is.
        public (int kind, ulong offset, int length)? Entry(int wanted)
        {
            _bit = 0;
            var lengths = new List<int>();
            while (lengths.Count < 16)
            {
                var first = (int)Take(4);
                if (first != 1) { lengths.Add(first); continue; }
                var second = (int)Take(4);
                if (second == 1) { lengths.Add(1); continue; }
                var repeats = (int)Take(4) + 3;
                if (lengths.Count + repeats > 16) return null;
                lengths.AddRange(Enumerable.Repeat(second, repeats));
            }
            if (lengths.Any(length => length > 8)) return null;
            // Codes go out longest first, as huffman_assign_canonical_codes does.
            var starts = new int[33];
            foreach (var length in lengths) if (length > 0) starts[length]++;
            var next = 0;
            for (var length = 32; length >= 1; length--)
            {
                var count = starts[length];
                starts[length] = next;
                next = (next + count) >> 1;
            }
            // A lookup on the next 8 bits: the symbol and its code length.
            var table = Enumerable.Repeat((symbol: -1, length: 0), 256).ToArray();
            for (var symbol = 0; symbol < lengths.Count; symbol++)
            {
                var length = lengths[symbol];
                if (length == 0) continue;
                var code = starts[length]++;
                var shift = 8 - length;
                if (code << shift >= 256) return null;
                for (var low = 0; low < 1 << shift; low++) table[(code << shift) | low] = (symbol, length);
            }
            int? Symbol()
            {
                var peek = 0;
                for (var i = 0; i < 8; i++) peek = peek << 1 | BitAt(_bit + i);
                var found = table[peek];
                if (found.symbol < 0) return null;
                _bit += found.length;
                return found.symbol;
            }

            // Pass 1: every hunk's type.
            var kinds = new byte[_hunkCount];
            int run = 0, last = 0;
            for (var hunk = 0; hunk < _hunkCount; hunk++)
            {
                if (run > 0) { kinds[hunk] = (byte)last; run--; continue; }
                if (Symbol() is not int value) return null;
                if (value == 7)
                {
                    // A short run of the last type.
                    if (Symbol() is not int count) return null;
                    kinds[hunk] = (byte)last;
                    run = 2 + count;
                }
                else if (value == 8)
                {
                    // A long run.
                    if (Symbol() is not int high || Symbol() is not int low) return null;
                    kinds[hunk] = (byte)last;
                    run = 2 + 16 + (high << 4) + low;
                }
                else
                {
                    kinds[hunk] = (byte)value;
                    last = value;
                }
            }
            // Pass 2: where each hunk is, up to the wanted one.
            var offset = _firstOffset;
            ulong lastSelf = 0, lastParent = 0;
            var unitsPerHunk = (ulong)(_hunkBytes / _unitBytes);
            for (var hunk = 0; hunk <= wanted; hunk++)
            {
                int kind = kinds[hunk], length = 0;
                var at = offset;
                switch (kind)
                {
                    case >= 0 and <= 3:
                        length = (int)Take(_lengthBits); offset += (ulong)length; Take(16);
                        break;
                    case 4:
                        length = _hunkBytes; offset += (ulong)length; Take(16);
                        break;
                    case 5:
                        at = Take(_selfBits); lastSelf = at;
                        break;
                    case 6:
                        at = Take(_parentBits); lastParent = at;
                        break;
                    case 9 or 10:
                        // The last copied hunk again, or the one after it.
                        if (kind == 10) lastSelf++;
                        kind = 5; at = lastSelf;
                        break;
                    case 11:
                        // The parent's hunk at the same place.
                        kind = 6; at = (ulong)hunk * (ulong)_hunkBytes / (ulong)_unitBytes; lastParent = at;
                        break;
                    case 12 or 13:
                        if (kind == 13) lastParent += unitsPerHunk;
                        kind = 6; at = lastParent;
                        break;
                    default:
                        return null;
                }
                if (hunk == wanted) return (kind, at, length);
            }
            return null;
        }
    }

    /// A raw LZMA stream with the properties chdman always uses (lc 3, lp 0, pb 2), decoded up to `size` bytes. After the
    /// reference decoder in the LZMA SDK's LzmaSpec.cpp (the iPhone's CHDFirstSector.LZMA). The whole output is the
    /// dictionary, so its size doesn't matter.
    private static class Lzma
    {
        // Offsets into one table of probabilities.
        private const int IsMatch = 0, IsRep = 192, IsRepG0 = 204, IsRepG1 = 216, IsRepG2 = 228, IsRep0Long = 240;
        private const int PosSlot = 432, PosDecoders = 688, Align = 803, Lengths = 819, RepLengths = 1333, Literals = 1847;

        public static byte[] Decode(byte[] data, int size, int lc = 3, int lp = 0, int pb = 2)
        {
            if (data.Length <= 5 || size <= 0) return Array.Empty<byte>();
            var probs = Enumerable.Repeat((ushort)1024, Literals + (0x300 << (lc + lp))).ToArray();
            var posMask = (1 << pb) - 1;
            var literalPosMask = (1 << lp) - 1;
            var input = 1; // The first byte of the range coder is always zero.
            uint range = 0xFFFF_FFFF, code = 0;
            uint NextByte()
            {
                var value = input < data.Length ? data[input] : (byte)0;
                input++;
                return value;
            }
            for (var i = 0; i < 4; i++) code = code << 8 | NextByte();
            void Normalize()
            {
                if (range < 1u << 24) { range <<= 8; code = code << 8 | NextByte(); }
            }
            int Bit(int index)
            {
                uint p = probs[index], bound = (range >> 11) * p;
                if (code < bound)
                {
                    probs[index] = (ushort)(p + ((2048 - p) >> 5)); range = bound; Normalize(); return 0;
                }
                probs[index] = (ushort)(p - (p >> 5)); code -= bound; range -= bound; Normalize(); return 1;
            }
            uint Direct(int count)
            {
                uint result = 0;
                for (var i = 0; i < count; i++)
                {
                    range >>= 1;
                    code -= range;
                    var t = 0u - (code >> 31);
                    code += range & t;
                    Normalize();
                    result = (result << 1) + (t + 1);
                }
                return result;
            }
            int Tree(int baseIndex, int bits)
            {
                var m = 1;
                for (var i = 0; i < bits; i++) m = (m << 1) + Bit(baseIndex + m);
                return m - (1 << bits);
            }
            int ReverseTree(int baseIndex, int bits)
            {
                int m = 1, symbol = 0;
                for (var i = 0; i < bits; i++)
                {
                    var b = Bit(baseIndex + m);
                    m = (m << 1) + b;
                    symbol |= b << i;
                }
                return symbol;
            }
            // Choice, second choice, eight 3-bit low trees, eight 3-bit middle trees, one 8-bit high tree.
            int Length(int baseIndex, int posState)
            {
                if (Bit(baseIndex) == 0) return Tree(baseIndex + 2 + posState * 8, 3);
                if (Bit(baseIndex + 1) == 0) return 8 + Tree(baseIndex + 2 + 128 + posState * 8, 3);
                return 16 + Tree(baseIndex + 2 + 256, 8);
            }

            var output = new List<byte>(size);
            int state = 0, rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0;
            while (output.Count < size)
            {
                var posState = output.Count & posMask;
                if (Bit(IsMatch + (state << 4) + posState) == 0)
                {
                    var previous = output.Count > 0 ? output[^1] : 0;
                    var baseIndex = Literals + 0x300 * (((output.Count & literalPosMask) << lc) + (previous >> (8 - lc)));
                    var symbol = 1;
                    if (state >= 7 && output.Count > rep0)
                    {
                        int matchByte = output[output.Count - rep0 - 1];
                        while (symbol < 0x100)
                        {
                            var matchBit = (matchByte >> 7) & 1;
                            matchByte = (matchByte << 1) & 0xFF;
                            var b = Bit(baseIndex + ((1 + matchBit) << 8) + symbol);
                            symbol = (symbol << 1) | b;
                            if (matchBit != b) break;
                        }
                    }
                    while (symbol < 0x100) symbol = (symbol << 1) | Bit(baseIndex + symbol);
                    output.Add((byte)(symbol - 0x100));
                    state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                    continue;
                }
                int count;
                if (Bit(IsRep + state) != 0)
                {
                    if (output.Count == 0) break;
                    if (Bit(IsRepG0 + state) == 0)
                    {
                        if (Bit(IsRep0Long + (state << 4) + posState) == 0)
                        {
                            state = state < 7 ? 9 : 11;
                            if (output.Count <= rep0) break;
                            output.Add(output[output.Count - rep0 - 1]);
                            continue;
                        }
                    }
                    else
                    {
                        int distance;
                        if (Bit(IsRepG1 + state) == 0) distance = rep1;
                        else
                        {
                            if (Bit(IsRepG2 + state) == 0) distance = rep2;
                            else
                            {
                                distance = rep3;
                                rep3 = rep2;
                            }
                            rep2 = rep1;
                        }
                        rep1 = rep0;
                        rep0 = distance;
                    }
                    count = Length(RepLengths, posState);
                    state = state < 7 ? 8 : 11;
                }
                else
                {
                    rep3 = rep2; rep2 = rep1; rep1 = rep0;
                    count = Length(Lengths, posState);
                    state = state < 7 ? 7 : 10;
                    var slot = Tree(PosSlot + (Math.Min(count, 3) << 6), 6);
                    uint distance;
                    if (slot < 4) distance = (uint)slot;
                    else
                    {
                        var directBits = (slot >> 1) - 1;
                        var start = (2 | (slot & 1)) << directBits;
                        distance = (uint)start;
                        if (slot < 14) distance += (uint)ReverseTree(PosDecoders + start - slot, directBits);
                        else
                        {
                            distance += Direct(directBits - 4) << 4;
                            distance += (uint)ReverseTree(Align, 4);
                        }
                    }
                    if (distance == 0xFFFF_FFFF) break; // The end marker.
                    if (distance > int.MaxValue) break;
                    rep0 = (int)distance;
                }
                if (output.Count <= rep0) break;
                for (var i = 0; i < count + 2 && output.Count < size; i++) output.Add(output[output.Count - rep0 - 1]);
            }
            return output.ToArray();
        }
    }
}
