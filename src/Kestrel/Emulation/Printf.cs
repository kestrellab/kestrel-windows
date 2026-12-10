using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Kestrel.Emulation;

/// Enough of C's printf for the cores' log lines: flags, width, precision and length modifiers, and the d i u x X o c s
/// p f F e E g G conversions. Arguments are raw 64-bit slots (see LibretroCore.CoreLog); a format asking for more than
/// there are stops there.
internal static unsafe class Printf
{
    public static string Format(string format, ReadOnlySpan<nint> args)
    {
        if (format.IndexOf('%') < 0) return format;
        var output = new StringBuilder(format.Length + 32);
        var next = 0;
        bool Take(out nint value, ReadOnlySpan<nint> slots)
        {
            if (next >= slots.Length) { value = 0; return false; }
            value = slots[next++];
            return true;
        }
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if (c != '%') { output.Append(c); continue; }
            if (++i >= format.Length) break;
            if (format[i] == '%') { output.Append('%'); continue; }
            bool left = false, zero = false, plus = false, space = false, alternate = false;
            for (; i < format.Length; i++)
            {
                var f = format[i];
                if (f == '-') left = true;
                else if (f == '0') zero = true;
                else if (f == '+') plus = true;
                else if (f == ' ') space = true;
                else if (f == '#') alternate = true;
                else break;
            }
            var width = 0;
            if (i < format.Length && format[i] == '*') { if (!Take(out var w, args)) break; width = (int)w; if (width < 0) { left = true; width = -width; } i++; }
            else while (i < format.Length && char.IsAsciiDigit(format[i])) width = width * 10 + (format[i++] - '0');
            var precision = -1;
            if (i < format.Length && format[i] == '.')
            {
                i++;
                precision = 0;
                if (i < format.Length && format[i] == '*') { if (!Take(out var p, args)) break; precision = (int)p; i++; }
                else while (i < format.Length && char.IsAsciiDigit(format[i])) precision = precision * 10 + (format[i++] - '0');
            }
            var size = 8; // bytes the value has: h 2, hh 1, plain/l 4 (Windows long is 32-bit), ll/z/j/t/I64 8
            var plain = true;
            var wide = false;
            while (i < format.Length && "hlLzjtqI".IndexOf(format[i]) >= 0)
            {
                var m = format[i];
                if (m == 'h') size = plain ? 2 : 1;
                else if (m == 'l') { size = plain ? 4 : 8; wide = true; }
                else if (m == 'I' && i + 2 < format.Length && format[i + 1] == '6' && format[i + 2] == '4') { size = 8; i += 2; }
                else if (m == 'I' && i + 2 < format.Length && format[i + 1] == '3' && format[i + 2] == '2') { size = 4; i += 2; }
                else size = 8;
                plain = false;
                i++;
            }
            if (plain) size = 4;
            if (i >= format.Length) break;
            var conversion = format[i];
            if (!Take(out var raw, args)) break;
            string body;
            var sign = "";
            switch (conversion)
            {
                case 'd' or 'i':
                {
                    long value = size switch { 1 => (sbyte)raw, 2 => (short)raw, 4 => (int)raw, _ => (long)raw };
                    body = Math.Abs((decimal)value).ToString(CultureInfo.InvariantCulture);
                    sign = value < 0 ? "-" : plus ? "+" : space ? " " : "";
                    if (precision >= 0) body = body.PadLeft(precision, '0');
                    break;
                }
                case 'u' or 'x' or 'X' or 'o':
                {
                    ulong value = size switch { 1 => (byte)raw, 2 => (ushort)raw, 4 => (uint)raw, _ => (ulong)raw };
                    body = conversion switch
                    {
                        'x' => value.ToString("x", CultureInfo.InvariantCulture),
                        'X' => value.ToString("X", CultureInfo.InvariantCulture),
                        'o' => Convert.ToString((long)value, 8),
                        _ => value.ToString(CultureInfo.InvariantCulture),
                    };
                    if (precision >= 0) body = body.PadLeft(precision, '0');
                    if (alternate && value != 0) sign = conversion switch { 'x' => "0x", 'X' => "0X", 'o' => "0", _ => "" };
                    break;
                }
                case 'c':
                    body = ((char)(byte)raw).ToString();
                    zero = false;
                    break;
                case 's':
                    if (raw == 0) body = "(null)";
                    else body = ReadString(raw, wide) ?? "(bad pointer)";
                    if (precision >= 0 && body.Length > precision) body = body[..precision];
                    zero = false;
                    break;
                case 'p':
                    body = ((ulong)raw).ToString("X16", CultureInfo.InvariantCulture);
                    break;
                case 'f' or 'F' or 'e' or 'E' or 'g' or 'G':
                {
                    var value = BitConverter.Int64BitsToDouble(raw);
                    var digits = precision < 0 ? 6 : precision;
                    body = conversion switch
                    {
                        'f' or 'F' => Math.Abs(value).ToString("F" + digits, CultureInfo.InvariantCulture),
                        'e' or 'E' => Math.Abs(value).ToString((conversion == 'e' ? "e" : "E") + digits, CultureInfo.InvariantCulture),
                        _ => Math.Abs(value).ToString("G" + Math.Max(digits, 1), CultureInfo.InvariantCulture),
                    };
                    sign = value < 0 || double.IsNegative(value) && value == 0 ? "-" : plus ? "+" : space ? " " : "";
                    break;
                }
                case 'n':
                    continue; // never write through a core's pointer
                default:
                    output.Append('%').Append(conversion);
                    continue;
            }
            var length = sign.Length + body.Length;
            if (length >= width) output.Append(sign).Append(body);
            else if (left) output.Append(sign).Append(body).Append(' ', width - length);
            else if (zero && precision < 0) output.Append(sign).Append('0', width - length).Append(body);
            else output.Append(' ', width - length).Append(sign).Append(body);
        }
        return output.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public nint BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public nint RegionSize;
        public uint State, Protect, Type;
    }

    [DllImport("kernel32.dll")] private static extern nint VirtualQuery(nint address, out MemoryInfo info, nint length);

    /// A C string, read only as far as readable memory goes (a core's wrong format can't crash the app).
    private static string? ReadString(nint pointer, bool wide)
    {
        if (VirtualQuery(pointer, out var info, sizeof(MemoryInfo)) == 0) return null;
        const uint Commit = 0x1000, NoAccess = 0x01, Guard = 0x100;
        if (info.State != Commit || (info.Protect & (NoAccess | Guard)) != 0 || info.Protect == 0) return null;
        var limit = (int)Math.Min(4096, (long)info.BaseAddress + (long)info.RegionSize - (long)pointer);
        var bytes = (byte*)pointer;
        if (wide)
        {
            var count = 0;
            while (count * 2 + 1 < limit && ((char*)bytes)[count] != 0) count++;
            return new string((char*)bytes, 0, count);
        }
        var length = 0;
        while (length < limit && bytes[length] != 0) length++;
        return Encoding.UTF8.GetString(bytes, length);
    }
}
