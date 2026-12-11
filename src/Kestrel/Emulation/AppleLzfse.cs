using System.Numerics;

namespace Kestrel.Emulation;

/// Apple's LZFSE stream (NSData.compressed(using: .lzfse)), which older iPhone builds wrote after "TXLZ" for large save
/// states (step 15 of the plan; the iPhone writes only TXL4 now). A port of the reference decoder (lzfse/lzfse,
/// BSD-3-Clause): blocks "bvx2" (FSE-coded literals and literal/match/distance triples, frequency tables packed),
/// "bvx1" (the same with plain tables), "bvxn" (LZVN, for small inputs), "bvx-" (raw bytes), ending with "bvx$".
/// Matches may reach back into earlier blocks, so the whole output is one buffer. Checked in CI against the reference
/// encoder built from source (the app job's LZFSE check).
public static class AppleLzfse
{
    public static byte[]? Decode(ReadOnlySpan<byte> input)
    {
        try { return DecodeChecked(input.ToArray()); }
        catch (IndexOutOfRangeException) { return null; }
        catch (ArgumentException) { return null; }
        catch (OverflowException) { return null; }
    }

    private static bool Is(byte[] d, int at, string magic) =>
        at + 4 <= d.Length && d[at] == magic[0] && d[at + 1] == magic[1] && d[at + 2] == magic[2] && d[at + 3] == magic[3];

    private static uint U32(byte[] d, int at) => BitConverter.ToUInt32(d, at);
    private static ulong U64(byte[] d, int at) => BitConverter.ToUInt64(d, at);
    private static int Field(ulong value, int offset, int bits) => (int)((value >> offset) & ((1UL << bits) - 1));

    // Seven counts, literal bits, four literal states, LMD bits, three states, the tables, padded to four bytes (772).
    private const int V1HeaderSize = 7 * 4 + 4 + 4 * 2 + 4 + 3 * 2 + (LSymbols + MSymbols + DSymbols + LiteralSymbols) * 2 + 2;

    private static byte[]? DecodeChecked(byte[] d)
    {
        // First pass: every block's size, so the output is one array.
        long total = 0;
        var position = 0;
        var ended = false;
        while (position + 4 <= d.Length)
        {
            if (Is(d, position, "bvx$")) { ended = true; break; }
            if (position + 8 > d.Length) return null;
            long raw = U32(d, position + 4);
            long size;
            if (Is(d, position, "bvx-")) size = 8 + raw;
            else if (Is(d, position, "bvxn")) size = position + 12 <= d.Length ? 12 + (long)U32(d, position + 8) : -1;
            else if (Is(d, position, "bvx1")) size = position + 12 <= d.Length ? V1HeaderSize + (long)U32(d, position + 8) : -1;
            else if (Is(d, position, "bvx2"))
            {
                if (position + 32 > d.Length) return null;
                ulong v0 = U64(d, position + 8), v1 = U64(d, position + 16), v2 = U64(d, position + 24);
                size = (long)Field(v2, 0, 32) + Field(v0, 20, 20) + Field(v1, 40, 20);
            }
            else return null;
            if (size < 0 || position + size > d.Length) return null;
            total += raw;
            position += (int)size;
        }
        if (!ended || total > Array.MaxLength) return null;

        var output = new byte[total];
        var at = 0;
        position = 0;
        while (!Is(d, position, "bvx$"))
        {
            var raw = (int)U32(d, position + 4);
            var end = at + raw;
            if (Is(d, position, "bvx-"))
            {
                Buffer.BlockCopy(d, position + 8, output, at, raw);
                at = end;
                position += 8 + raw;
            }
            else if (Is(d, position, "bvxn"))
            {
                var payload = (int)U32(d, position + 8);
                if (!DecodeLzvn(d, position + 12, position + 12 + payload, output, ref at, end)) return null;
                position += 12 + payload;
            }
            else
            {
                var block = Is(d, position, "bvx2") ? ReadV2(d, position) : ReadV1(d, position);
                if (block == null || !DecodeLzfse(d, block, output, ref at, end)) return null;
                position = block.PayloadEnd;
            }
            if (at != end) return null;
        }
        return output;
    }

    // MARK: LZFSE blocks

    private const int LSymbols = 20, MSymbols = 20, DSymbols = 64, LiteralSymbols = 256;
    private const int LStates = 64, MStates = 64, DStates = 256, LiteralStates = 1024;

    private static readonly byte[] LExtraBits = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 3, 5, 8 };
    private static readonly byte[] MExtraBits = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 5, 8, 11 };
    private static readonly byte[] DExtraBits =
    {
        0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 6, 6, 6, 6, 7, 7, 7, 7,
        8, 8, 8, 8, 9, 9, 9, 9, 10, 10, 10, 10, 11, 11, 11, 11, 12, 12, 12, 12, 13, 13, 13, 13, 14, 14, 14, 14, 15, 15, 15, 15,
    };
    private static readonly int[] LBase = Bases(LExtraBits), MBase = Bases(MExtraBits), DBase = Bases(DExtraBits);

    /// Each symbol's base value: the one before it plus the values its extra bits cover (0, 1, 2, 3, 4, 6, 8...).
    private static int[] Bases(byte[] extra)
    {
        var bases = new int[extra.Length];
        for (var i = 1; i < extra.Length; i++) bases[i] = bases[i - 1] + (1 << extra[i - 1]);
        return bases;
    }

    private sealed class Block
    {
        public int NLiterals, NMatches, NLiteralPayload, NLmdPayload, LiteralBits, LmdBits;
        public readonly int[] LiteralState = new int[4];
        public int LState, MState, DState;
        public readonly ushort[] Freq = new ushort[LSymbols + MSymbols + DSymbols + LiteralSymbols];
        public int PayloadStart, PayloadEnd;
    }

    private static Block? ReadV2(byte[] d, int at)
    {
        ulong v0 = U64(d, at + 8), v1 = U64(d, at + 16), v2 = U64(d, at + 24);
        var block = new Block
        {
            NLiterals = Field(v0, 0, 20), NLiteralPayload = Field(v0, 20, 20), NMatches = Field(v0, 40, 20), LiteralBits = Field(v0, 60, 3) - 7,
            NLmdPayload = Field(v1, 40, 20), LmdBits = Field(v1, 60, 3) - 7,
            LState = Field(v2, 32, 10), MState = Field(v2, 42, 10), DState = Field(v2, 52, 10),
        };
        for (var i = 0; i < 4; i++) block.LiteralState[i] = Field(v1, 10 * i, 10);
        var headerSize = Field(v2, 0, 32);
        if (headerSize < 32) return null;
        block.PayloadStart = at + headerSize;
        block.PayloadEnd = block.PayloadStart + block.NLiteralPayload + block.NLmdPayload;
        // The frequency tables, each value in a variable number of bits (none at all when the header is only 32 bytes).
        var src = at + 32;
        var srcEnd = at + headerSize;
        if (src == srcEnd) return block;
        uint accum = 0;
        var accumBits = 0;
        for (var i = 0; i < block.Freq.Length; i++)
        {
            while (src < srcEnd && accumBits + 8 <= 32)
            {
                accum |= (uint)d[src] << accumBits;
                accumBits += 8;
                src++;
            }
            block.Freq[i] = FreqValue(accum, out var bits);
            if (bits > accumBits) return null;
            accum >>= bits;
            accumBits -= bits;
        }
        return accumBits >= 8 || src != srcEnd ? null : block;
    }

    private static readonly byte[] FreqBits = { 2, 3, 2, 5, 2, 3, 2, 8, 2, 3, 2, 5, 2, 3, 2, 14, 2, 3, 2, 5, 2, 3, 2, 8, 2, 3, 2, 5, 2, 3, 2, 14 };
    private static readonly sbyte[] FreqValues = { 0, 2, 1, 4, 0, 3, 1, -1, 0, 2, 1, 5, 0, 3, 1, -1, 0, 2, 1, 6, 0, 3, 1, -1, 0, 2, 1, 7, 0, 3, 1, -1 };

    private static ushort FreqValue(uint bits, out int count)
    {
        var b = (int)(bits & 31);
        count = FreqBits[b];
        if (count == 8) return (ushort)(8 + ((bits >> 4) & 0xf));
        if (count == 14) return (ushort)(24 + ((bits >> 4) & 0x3ff));
        return (ushort)FreqValues[b];
    }

    /// The older header with plain tables: seven counts, the bit offsets and states, then 360 frequencies.
    private static Block? ReadV1(byte[] d, int at)
    {
        if (at + V1HeaderSize > d.Length) return null;
        var block = new Block
        {
            NLiterals = (int)U32(d, at + 12), NMatches = (int)U32(d, at + 16),
            NLiteralPayload = (int)U32(d, at + 20), NLmdPayload = (int)U32(d, at + 24),
            LiteralBits = BitConverter.ToInt32(d, at + 28),
        };
        for (var i = 0; i < 4; i++) block.LiteralState[i] = BitConverter.ToUInt16(d, at + 32 + 2 * i);
        block.LmdBits = BitConverter.ToInt32(d, at + 40);
        block.LState = BitConverter.ToUInt16(d, at + 44);
        block.MState = BitConverter.ToUInt16(d, at + 46);
        block.DState = BitConverter.ToUInt16(d, at + 48);
        for (var i = 0; i < block.Freq.Length; i++) block.Freq[i] = BitConverter.ToUInt16(d, at + 50 + 2 * i);
        block.PayloadStart = at + V1HeaderSize;
        block.PayloadEnd = block.PayloadStart + block.NLiteralPayload + block.NLmdPayload;
        return block;
    }

    /// The backward bit reader: starts at the payload's end and reads towards its start, 64 bits held. As in the
    /// reference, the lower bound is the start of the whole input, not the payload's: a refill near the payload's start
    /// (or the first read of a payload under 8 bytes) takes bytes from before it, whose bits are never used.
    private struct BitIn
    {
        private ulong _accum;
        private int _bits, _position, _start;
        private byte[]? _d;

        public bool Init(byte[] d, int end, int n)
        {
            _d = d;
            const int start = 0;
            _start = start;
            if (n != 0)
            {
                if (end - 8 < start) return false;
                _position = end - 8;
                _accum = U64(d, _position);
                _bits = n + 64;
            }
            else
            {
                if (end - 7 < start) return false;
                _position = end - 7;
                _accum = U64Partial(d, _position, 7);
                _bits = 56;
            }
            return _bits is >= 56 and < 64 && _accum >> _bits == 0;
        }

        private static ulong U64Partial(byte[] d, int at, int bytes)
        {
            ulong value = 0;
            for (var i = 0; i < bytes; i++) value |= (ulong)d[at + i] << (8 * i);
            return value;
        }

        public bool Flush()
        {
            var bits = (63 - _bits) & -8;
            var bytes = bits >> 3;
            var at = _position - bytes;
            if (at < _start) return false;
            _position = at;
            if (bits > 0)
            {
                _accum = (_accum << bits) | U64Partial(_d!, at, bytes);
                _bits += bits;
            }
            return true;
        }

        public ulong Pull(int n)
        {
            _bits -= n;
            var result = _accum >> _bits;
            _accum &= _bits == 0 ? 0 : (1UL << _bits) - 1;
            return result;
        }
    }

    /// FSE decoding tables: for literals (symbol and next-state step), and for L, M and D (with the extra-bits value).
    private sealed class SymbolTable
    {
        public readonly byte[] K, Symbol;
        public readonly short[] Delta;
        public SymbolTable(int states) { K = new byte[states]; Symbol = new byte[states]; Delta = new short[states]; }
    }

    private sealed class ValueTable
    {
        public readonly byte[] TotalBits, ValueBits;
        public readonly short[] Delta;
        public readonly int[] Base;
        public ValueTable(int states) { TotalBits = new byte[states]; ValueBits = new byte[states]; Delta = new short[states]; Base = new int[states]; }
    }

    private static SymbolTable? LiteralTable(ReadOnlySpan<ushort> freq, int states)
    {
        var table = new SymbolTable(states);
        var clz = BitOperations.LeadingZeroCount((uint)states);
        var sum = 0;
        var t = 0;
        for (var i = 0; i < freq.Length; i++)
        {
            int f = freq[i];
            if (f == 0) continue;
            sum += f;
            if (sum > states) return null;
            var k = BitOperations.LeadingZeroCount((uint)f) - clz;
            var j0 = ((2 * states) >> k) - f;
            for (var j = 0; j < f; j++, t++)
            {
                table.Symbol[t] = (byte)i;
                if (j < j0) { table.K[t] = (byte)k; table.Delta[t] = (short)(((f + j) << k) - states); }
                else { table.K[t] = (byte)(k - 1); table.Delta[t] = (short)((j - j0) << (k - 1)); }
            }
        }
        return table;
    }

    private static ValueTable? ValueDecoder(ReadOnlySpan<ushort> freq, int states, byte[] extraBits, int[] bases)
    {
        var table = new ValueTable(states);
        var clz = BitOperations.LeadingZeroCount((uint)states);
        var sum = 0;
        var t = 0;
        for (var i = 0; i < freq.Length; i++)
        {
            int f = freq[i];
            if (f == 0) continue;
            sum += f;
            if (sum > states) return null;
            var k = BitOperations.LeadingZeroCount((uint)f) - clz;
            var j0 = ((2 * states) >> k) - f;
            for (var j = 0; j < f; j++, t++)
            {
                table.ValueBits[t] = extraBits[i];
                table.Base[t] = bases[i];
                if (j < j0) { table.TotalBits[t] = (byte)(k + extraBits[i]); table.Delta[t] = (short)(((f + j) << k) - states); }
                else { table.TotalBits[t] = (byte)(k - 1 + extraBits[i]); table.Delta[t] = (short)((j - j0) << (k - 1)); }
            }
        }
        return table;
    }

    private static byte DecodeSymbol(ref int state, SymbolTable table, ref BitIn bits)
    {
        var e = state;
        state = table.Delta[e] + (int)bits.Pull(table.K[e]);
        return table.Symbol[e];
    }

    private static int DecodeValue(ref int state, ValueTable table, ref BitIn bits)
    {
        var e = state;
        var valueBits = table.ValueBits[e];
        var stateAndValue = bits.Pull(table.TotalBits[e]);
        state = table.Delta[e] + (int)(stateAndValue >> valueBits);
        return table.Base[e] + (int)(stateAndValue & ((1UL << valueBits) - 1));
    }

    private static bool DecodeLzfse(byte[] d, Block block, byte[] output, ref int at, int end)
    {
        if (block.PayloadEnd > d.Length) return false;
        var freq = block.Freq.AsSpan();
        var lTable = ValueDecoder(freq[..LSymbols], LStates, LExtraBits, LBase);
        var mTable = ValueDecoder(freq.Slice(LSymbols, MSymbols), MStates, MExtraBits, MBase);
        var dTable = ValueDecoder(freq.Slice(LSymbols + MSymbols, DSymbols), DStates, DExtraBits, DBase);
        var literalTable = LiteralTable(freq.Slice(LSymbols + MSymbols + DSymbols, LiteralSymbols), LiteralStates);
        if (lTable == null || mTable == null || dTable == null || literalTable == null) return false;

        // Literals: four interleaved states, four symbols per refill.
        var literals = new byte[block.NLiterals + 4];
        var literalStart = block.PayloadStart;
        var bits = new BitIn();
        if (!bits.Init(d, literalStart + block.NLiteralPayload, block.LiteralBits)) return false;
        int s0 = block.LiteralState[0], s1 = block.LiteralState[1], s2 = block.LiteralState[2], s3 = block.LiteralState[3];
        for (var i = 0; i < block.NLiterals; i += 4)
        {
            if (!bits.Flush()) return false;
            literals[i] = DecodeSymbol(ref s0, literalTable, ref bits);
            literals[i + 1] = DecodeSymbol(ref s1, literalTable, ref bits);
            literals[i + 2] = DecodeSymbol(ref s2, literalTable, ref bits);
            literals[i + 3] = DecodeSymbol(ref s3, literalTable, ref bits);
        }

        // Literal runs, match lengths and distances: copy L literals, then M bytes from D back (D 0: the last one).
        var lmdStart = literalStart + block.NLiteralPayload;
        bits = new BitIn();
        if (!bits.Init(d, lmdStart + block.NLmdPayload, block.LmdBits)) return false;
        int lState = block.LState, mState = block.MState, dState = block.DState;
        var distance = -1;
        var literalAt = 0;
        for (var n = 0; n < block.NMatches; n++)
        {
            if (!bits.Flush()) return false;
            var l = DecodeValue(ref lState, lTable, ref bits);
            var m = DecodeValue(ref mState, mTable, ref bits);
            var newDistance = DecodeValue(ref dState, dTable, ref bits);
            if (newDistance != 0) distance = newDistance;
            if (literalAt + l > block.NLiterals || at + l + m > end) return false;
            Buffer.BlockCopy(literals, literalAt, output, at, l);
            literalAt += l;
            at += l;
            if (m == 0) continue;
            if (distance <= 0 || distance > at) return false;
            CopyMatch(output, ref at, distance, m);
        }
        return true;
    }

    /// Copies a match byte by byte, so one that overlaps itself repeats its pattern.
    private static void CopyMatch(byte[] output, ref int at, int distance, int length)
    {
        if (distance >= length) Buffer.BlockCopy(output, at - distance, output, at, length);
        else for (var i = 0; i < length; i++) output[at + i] = output[at + i - distance];
        at += length;
    }

    // MARK: LZVN blocks

    private static bool DecodeLzvn(byte[] d, int src, int srcEnd, byte[] output, ref int at, int end)
    {
        if (srcEnd > d.Length) return false;
        var distance = 0;
        while (src < srcEnd)
        {
            int opc = d[src];
            int l = 0, m = 0, length;
            byte Next(int offset) => src + offset < srcEnd ? d[src + offset] : throw new IndexOutOfRangeException();
            if (opc >= 0xF0)
            {
                if (opc == 0xF0) { m = Next(1) + 16; length = 2; } else { m = opc & 0xF; length = 1; }
            }
            else if (opc >= 0xE0)
            {
                if (opc == 0xE0) { l = Next(1) + 16; length = 2; } else { l = opc & 0xF; length = 1; }
            }
            else if (opc >= 0xD0 || opc is >= 0x70 and < 0x80) return false;
            else if (opc is >= 0xA0 and < 0xC0)
            {
                var w = Next(1) | (Next(2) << 8);
                l = (opc >> 3) & 3;
                m = (((opc & 7) << 2) | (w & 3)) + 3;
                distance = w >> 2;
                length = 3;
            }
            else if ((opc & 7) == 7)
            {
                l = opc >> 6; m = ((opc >> 3) & 7) + 3;
                distance = Next(1) | (Next(2) << 8);
                length = 3;
            }
            else if ((opc & 7) == 6)
            {
                if (opc == 0x06) return at == end;          // end of stream
                if (opc is 0x0E or 0x16) { src++; continue; } // no-op
                if (opc < 0x40) return false;
                l = opc >> 6; m = ((opc >> 3) & 7) + 3;      // the previous distance
                length = 1;
            }
            else
            {
                l = opc >> 6; m = ((opc >> 3) & 7) + 3;
                distance = ((opc & 7) << 8) | Next(1);
                length = 2;
            }
            src += length;
            if (src + l > srcEnd || at + l + m > end) return false;
            Buffer.BlockCopy(d, src, output, at, l);
            src += l;
            at += l;
            if (m == 0) continue;
            if (distance <= 0 || distance > at) return false;
            CopyMatch(output, ref at, distance, m);
        }
        return at == end;
    }
}
