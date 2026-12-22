namespace Kestrel.Emulation;

/// Apple's LZ4 stream (NSData.compressed(using: .lz4)), which the iPhone app writes after "TXL4" for large save states
/// and Kestrel for Windows now writes too: blocks "bv41" (decoded size, encoded size, an LZ4 block), "bv4-" (size, raw
/// bytes), ending with "bv4$". Decoding keeps one output buffer, so a block may refer back into the one before it
/// (Apple's encoder does); blocks this encoder writes stand alone.
public static class AppleLz4
{
    // MARK: Decoding

    public static byte[]? Decode(ReadOnlySpan<byte> input)
    {
        // First pass: the decoded size, so the output is one array.
        long total = 0;
        var position = 0;
        var ended = false;
        while (position + 4 <= input.Length && !ended)
        {
            var magic = input.Slice(position, 4);
            position += 4;
            if (magic.SequenceEqual("bv4$"u8)) { ended = true; break; }
            if (magic.SequenceEqual("bv4-"u8))
            {
                if (position + 4 > input.Length) return null;
                var size = BitConverter.ToInt32(input.Slice(position, 4));
                if (size < 0) return null;
                total += size;
                position += 4 + size;
                continue;
            }
            if (!magic.SequenceEqual("bv41"u8) || position + 8 > input.Length) return null;
            var decoded = BitConverter.ToInt32(input.Slice(position, 4));
            var encoded = BitConverter.ToInt32(input.Slice(position + 4, 4));
            if (decoded < 0 || encoded < 0) return null;
            total += decoded;
            position += 8 + encoded;
        }
        if (!ended || total > Array.MaxLength) return null;

        var output = new byte[total];
        var written = 0;
        position = 0;
        while (position + 4 <= input.Length)
        {
            var magic = input.Slice(position, 4);
            position += 4;
            if (magic.SequenceEqual("bv4$"u8)) return written == output.Length ? output : null;
            if (magic.SequenceEqual("bv4-"u8))
            {
                var size = BitConverter.ToInt32(input.Slice(position, 4));
                position += 4;
                if (position + size > input.Length) return null;
                input.Slice(position, size).CopyTo(output.AsSpan(written));
                written += size;
                position += size;
                continue;
            }
            var decoded = BitConverter.ToInt32(input.Slice(position, 4));
            var encoded = BitConverter.ToInt32(input.Slice(position + 4, 4));
            position += 8;
            if (position + encoded > input.Length) return null;
            var end = written + decoded;
            if (!DecodeBlock(input.Slice(position, encoded), output, ref written, end) || written != end) return null;
            position += encoded;
        }
        return null;
    }

    private static bool DecodeBlock(ReadOnlySpan<byte> block, byte[] output, ref int written, int end)
    {
        var i = 0;
        while (i < block.Length)
        {
            var token = block[i++];
            var literals = token >> 4;
            if (literals == 15)
            {
                byte more;
                do { if (i >= block.Length) return false; more = block[i++]; literals += more; } while (more == 255);
            }
            if (i + literals > block.Length || written + literals > end) return false;
            block.Slice(i, literals).CopyTo(output.AsSpan(written));
            written += literals;
            i += literals;
            if (i >= block.Length) return true; // the last sequence has literals only
            if (i + 2 > block.Length) return false;
            var offset = block[i] | block[i + 1] << 8;
            i += 2;
            if (offset == 0 || offset > written) return false;
            var length = (token & 15) + 4;
            if ((token & 15) == 15)
            {
                byte more;
                do { if (i >= block.Length) return false; more = block[i++]; length += more; } while (more == 255);
            }
            if (written + length > end) return false;
            var from = written - offset;
            if (offset >= length) output.AsSpan(from, length).CopyTo(output.AsSpan(written));
            else for (var k = 0; k < length; k++) output[written + k] = output[from + k]; // overlapping: repeats, as LZ4 means
            written += length;
        }
        return true;
    }

    // MARK: Encoding

    /// Apple's decoder refuses a block over 64 KB, and its encoder writes 64 KB ones. (Builds up to 612 wrote 1 MB blocks,
    /// which `Decode` still reads, as it does any size.)
    private const int BlockSize = 1 << 16;
    /// Cleared for every block, so it is sized for a 64 KB one.
    private const int HashBits = 14;

    /// The stream for `data`, or null when it doesn't get smaller.
    public static byte[]? Encode(ReadOnlySpan<byte> data)
    {
        using var stream = new MemoryStream(data.Length / 3 + 64);
        var buffer = new byte[BlockSize + BlockSize / 255 + 64];
        var table = new int[1 << HashBits];
        Span<byte> header = stackalloc byte[12];
        for (var start = 0; start < data.Length; start += BlockSize)
        {
            var block = data.Slice(start, Math.Min(BlockSize, data.Length - start));
            var size = EncodeBlock(block, buffer, table);
            if (size > 0 && size < block.Length)
            {
                "bv41"u8.CopyTo(header);
                BitConverter.TryWriteBytes(header[4..], block.Length);
                BitConverter.TryWriteBytes(header[8..], size);
                stream.Write(header);
                stream.Write(buffer, 0, size);
            }
            else
            {
                "bv4-"u8.CopyTo(header);
                BitConverter.TryWriteBytes(header[4..], block.Length);
                stream.Write(header[..8]);
                stream.Write(block);
            }
        }
        stream.Write("bv4$"u8);
        return stream.Length < data.Length ? stream.ToArray() : null;
    }

    /// One LZ4 block (greedy, 4-byte hash, skipping ahead through data that doesn't match); its length.
    private static int EncodeBlock(ReadOnlySpan<byte> source, byte[] target, int[] table)
    {
        const int MinMatch = 4, LastLiterals = 5, MatchLimit = 12;
        Array.Fill(table, -1);
        int anchor = 0, ip = 0, op = 0, misses = 0;
        var limit = source.Length - MatchLimit;
        while (ip < limit)
        {
            var sequence = BitConverter.ToUInt32(source.Slice(ip, 4));
            var hash = (int)((sequence * 2654435761u) >> (32 - HashBits));
            var candidate = table[hash];
            table[hash] = ip;
            if (candidate < 0 || ip - candidate > 65535 || BitConverter.ToUInt32(source.Slice(candidate, 4)) != sequence)
            {
                ip += 1 + (misses++ >> 6);
                continue;
            }
            misses = 0;
            while (ip > anchor && candidate > 0 && source[ip - 1] == source[candidate - 1]) { ip--; candidate--; }
            var most = source.Length - LastLiterals - ip;
            var length = MinMatch + source.Slice(ip + MinMatch, most - MinMatch).CommonPrefixLength(source.Slice(candidate + MinMatch, most - MinMatch));

            var literals = ip - anchor;
            var token = op++;
            target[token] = (byte)(Math.Min(literals, 15) << 4);
            if (literals >= 15) op = WriteLength(target, op, literals - 15);
            source.Slice(anchor, literals).CopyTo(target.AsSpan(op));
            op += literals;
            var offset = ip - candidate;
            target[op++] = (byte)offset;
            target[op++] = (byte)(offset >> 8);
            var extra = length - MinMatch;
            target[token] |= (byte)Math.Min(extra, 15);
            if (extra >= 15) op = WriteLength(target, op, extra - 15);
            ip += length;
            anchor = ip;
        }
        var last = source.Length - anchor;
        target[op++] = (byte)(Math.Min(last, 15) << 4);
        if (last >= 15) op = WriteLength(target, op, last - 15);
        source.Slice(anchor, last).CopyTo(target.AsSpan(op));
        return op + last;
    }

    private static int WriteLength(byte[] target, int op, int length)
    {
        while (length >= 255) { target[op++] = 255; length -= 255; }
        target[op++] = (byte)length;
        return op;
    }
}
