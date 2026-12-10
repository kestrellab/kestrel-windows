namespace Kestrel.Emulation;

/// Reads Apple's LZ4 stream (NSData.compressed(using: .lz4)), which the iPhone app writes after "TXL4" for large save
/// states: blocks "bv41" (decoded size, encoded size, an LZ4 block), "bv4-" (size, raw bytes), ending with "bv4$".
/// Output is decoded into one buffer, so a block may refer back into the one before it.
public static class AppleLz4
{
    public static byte[]? Decode(ReadOnlySpan<byte> input)
    {
        var output = new List<byte>(input.Length * 3);
        var position = 0;
        while (position + 4 <= input.Length)
        {
            var magic = input.Slice(position, 4);
            position += 4;
            if (magic.SequenceEqual("bv4$"u8)) return output.ToArray();
            if (magic.SequenceEqual("bv4-"u8))
            {
                if (position + 4 > input.Length) return null;
                var size = BitConverter.ToInt32(input.Slice(position, 4));
                position += 4;
                if (size < 0 || position + size > input.Length) return null;
                foreach (var b in input.Slice(position, size)) output.Add(b);
                position += size;
                continue;
            }
            if (!magic.SequenceEqual("bv41"u8) || position + 8 > input.Length) return null;
            var decoded = BitConverter.ToInt32(input.Slice(position, 4));
            var encoded = BitConverter.ToInt32(input.Slice(position + 4, 4));
            position += 8;
            if (decoded < 0 || encoded < 0 || position + encoded > input.Length) return null;
            var expected = output.Count + decoded;
            if (!DecodeBlock(input.Slice(position, encoded), output) || output.Count != expected) return null;
            position += encoded;
        }
        return null;
    }

    private static bool DecodeBlock(ReadOnlySpan<byte> block, List<byte> output)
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
            if (i + literals > block.Length) return false;
            foreach (var b in block.Slice(i, literals)) output.Add(b);
            i += literals;
            if (i >= block.Length) return true; // the last sequence has literals only
            if (i + 2 > block.Length) return false;
            var offset = block[i] | block[i + 1] << 8;
            i += 2;
            if (offset == 0 || offset > output.Count) return false;
            var length = (token & 15) + 4;
            if ((token & 15) == 15)
            {
                byte more;
                do { if (i >= block.Length) return false; more = block[i++]; length += more; } while (more == 255);
            }
            var from = output.Count - offset;
            for (var k = 0; k < length; k++) output.Add(output[from + k]); // overlapping copies repeat, as LZ4 means
        }
        return true;
    }
}
