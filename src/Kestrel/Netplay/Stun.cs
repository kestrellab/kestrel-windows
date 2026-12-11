using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Kestrel.Netplay;

/// STUN (RFC 5389) and TURN (RFC 5766) messages: enough to learn this PC's internet address and to keep a relay on the
/// owner's TURN server for players whose routers won't let a direct connection through.
internal static class Stun
{
    public const uint Magic = 0x2112A442;
    public const ushort BindingRequest = 0x0001, AllocateRequest = 0x0003, RefreshRequest = 0x0004,
        CreatePermissionRequest = 0x0008, SendIndication = 0x0016, DataIndication = 0x0017;
    public const ushort AttrMapped = 0x0001, AttrUsername = 0x0006, AttrIntegrity = 0x0008, AttrError = 0x0009,
        AttrLifetime = 0x000D, AttrPeer = 0x0012, AttrData = 0x0013, AttrRealm = 0x0014, AttrNonce = 0x0015,
        AttrRelayed = 0x0016, AttrTransport = 0x0019, AttrXorMapped = 0x0020;

    /// A STUN message: the first two bits are 0 and the magic cookie sits at 4.
    public static bool IsStun(ReadOnlySpan<byte> data) =>
        data.Length >= 20 && (data[0] & 0xC0) == 0 && BinaryPrimitives.ReadUInt32BigEndian(data[4..]) == Magic;

    public static ushort Type(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16BigEndian(data);
    public static string Transaction(ReadOnlySpan<byte> data) => Convert.ToHexString(data.Slice(8, 12));

    public sealed class Builder
    {
        private readonly List<byte> _bytes = new();
        public readonly byte[] TransactionId = RandomNumberGenerator.GetBytes(12);

        public Builder(ushort type)
        {
            Span<byte> header = stackalloc byte[20];
            BinaryPrimitives.WriteUInt16BigEndian(header, type);
            BinaryPrimitives.WriteUInt32BigEndian(header[4..], Magic);
            TransactionId.CopyTo(header[8..]);
            _bytes.AddRange(header.ToArray());
        }

        public Builder Add(ushort attribute, ReadOnlySpan<byte> value)
        {
            Span<byte> head = stackalloc byte[4];
            BinaryPrimitives.WriteUInt16BigEndian(head, attribute);
            BinaryPrimitives.WriteUInt16BigEndian(head[2..], (ushort)value.Length);
            _bytes.AddRange(head.ToArray());
            _bytes.AddRange(value.ToArray());
            while (_bytes.Count % 4 != 0) _bytes.Add(0);
            return this;
        }

        public Builder Add(ushort attribute, string value) => Add(attribute, Encoding.UTF8.GetBytes(value));

        public Builder AddAddress(ushort attribute, IPEndPoint endpoint) => Add(attribute, XorAddress(endpoint, TransactionId));

        /// MESSAGE-INTEGRITY with TURN's long-term key, MD5(username:realm:password).
        public byte[] Build(byte[]? key = null)
        {
            if (key != null)
            {
                SetLength(_bytes.Count - 20 + 24);
                var mac = HMACSHA1.HashData(key, _bytes.ToArray());
                Add(AttrIntegrity, mac);
            }
            SetLength(_bytes.Count - 20);
            return _bytes.ToArray();
        }

        private void SetLength(int length)
        {
            _bytes[2] = (byte)(length >> 8);
            _bytes[3] = (byte)length;
        }
    }

    public static byte[] LongTermKey(string username, string realm, string password) =>
        MD5.HashData(Encoding.UTF8.GetBytes($"{username}:{realm}:{password}"));

    /// The attributes of a message, by type (the first of each).
    public static Dictionary<ushort, byte[]> Attributes(ReadOnlySpan<byte> data)
    {
        var found = new Dictionary<ushort, byte[]>();
        var length = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(data[2..]) + 20, data.Length);
        var at = 20;
        while (at + 4 <= length)
        {
            var type = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
            var size = BinaryPrimitives.ReadUInt16BigEndian(data[(at + 2)..]);
            if (at + 4 + size > length) break;
            found.TryAdd(type, data.Slice(at + 4, size).ToArray());
            at += 4 + (size + 3) / 4 * 4;
        }
        return found;
    }

    public static int ErrorCode(Dictionary<ushort, byte[]> attributes) =>
        attributes.TryGetValue(AttrError, out var error) && error.Length >= 4 ? error[2] * 100 + error[3] : 0;

    public static byte[] XorAddress(IPEndPoint endpoint, byte[] transaction)
    {
        var value = new byte[8];
        value[1] = 1; // IPv4
        BinaryPrimitives.WriteUInt16BigEndian(value.AsSpan(2), (ushort)(endpoint.Port ^ (Magic >> 16)));
        var address = endpoint.Address.GetAddressBytes();
        Span<byte> magic = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(magic, Magic);
        for (var i = 0; i < 4; i++) value[4 + i] = (byte)(address[i] ^ magic[i]);
        return value;
    }

    public static IPEndPoint? ReadXorAddress(byte[]? value)
    {
        if (value == null || value.Length < 8 || value[1] != 1) return null;
        var port = BinaryPrimitives.ReadUInt16BigEndian(value.AsSpan(2)) ^ (int)(Magic >> 16);
        Span<byte> magic = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(magic, Magic);
        var address = new byte[4];
        for (var i = 0; i < 4; i++) address[i] = (byte)(value[4 + i] ^ magic[i]);
        return new IPEndPoint(new IPAddress(address), port);
    }

    public static IPEndPoint? ReadPlainAddress(byte[]? value)
    {
        if (value == null || value.Length < 8 || value[1] != 1) return null;
        return new IPEndPoint(new IPAddress(value.AsSpan(4, 4)), BinaryPrimitives.ReadUInt16BigEndian(value.AsSpan(2)));
    }

    public static byte[] Transport() => new byte[] { 17, 0, 0, 0 }; // UDP

    public static byte[] Lifetime(uint seconds)
    {
        var value = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(value, seconds);
        return value;
    }
}
