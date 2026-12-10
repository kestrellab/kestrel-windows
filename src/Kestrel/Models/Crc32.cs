namespace Kestrel.Models;

/// CRC-32 (IEEE, as zip and 7z record it), so a loose game file can be matched with a zipped copy.
public static class Crc32
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Of(Stream stream)
    {
        var crc = 0xFFFFFFFFu;
        var buffer = new byte[1 << 16];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            for (var i = 0; i < read; i++) crc = Table[(crc ^ buffer[i]) & 0xff] ^ (crc >> 8);
        return ~crc;
    }
}
