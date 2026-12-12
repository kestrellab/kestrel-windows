using System.IO.Compression;

namespace Kestrel.Emulation;

/// Frame-aligned checkpoints for rewinding (iOS RewindHistory): a save state every Interval frames, compressed when
/// that pays, within a memory budget. A PC gives it more room than an iPhone (256 MB against 160 MB).
public sealed class RewindHistory
{
    public sealed record Entry(long Frame, byte[] Bytes, bool Compressed)
    {
        public int Cost => Bytes.Length;

        public byte[] RestoreData()
        {
            if (!Compressed) return Bytes;
            using var input = new MemoryStream(Bytes);
            using var inflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            inflate.CopyTo(output);
            return output.ToArray();
        }
    }

    public const int Interval = 15;
    private const long Budget = 256L << 20;
    /// Mupen64Plus asks for a fixed buffer a little over 16 MiB.
    private const int LargestState = 20 << 20;
    private const int MaximumEntries = 240;

    private readonly object _lock = new();
    private readonly List<Entry> _entries = new();
    private long _bytesUsed;

    /// The core's states are too large (or it has none): no rewinding for this game.
    public bool Unavailable { get; private set; }

    public int Count { get { lock (_lock) return _entries.Count; } }

    public void Append(byte[] state, long frame)
    {
        if (state.Length > LargestState) { Unavailable = true; return; }
        var bytes = state;
        var compressed = false;
        if (state.Length >= 65536)
        {
            using var output = new MemoryStream(state.Length / 2);
            using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true)) deflate.Write(state);
            if (output.Length < state.Length) { bytes = output.ToArray(); compressed = true; }
        }
        var entry = new Entry(frame, bytes, compressed);
        lock (_lock)
        {
            _entries.Add(entry);
            _bytesUsed += entry.Cost;
            while (_entries.Count > 1 && (_bytesUsed > Budget || _entries.Count > MaximumEntries))
            {
                _bytesUsed -= _entries[0].Cost;
                _entries.RemoveAt(0);
            }
        }
    }

    /// The newest checkpoint before `frame`, removed with everything after it: rewinding past it starts from there.
    public Entry? TakeBefore(long frame)
    {
        lock (_lock)
        {
            while (_entries.Count > 0)
            {
                var last = _entries[^1];
                _entries.RemoveAt(_entries.Count - 1);
                _bytesUsed -= last.Cost;
                if (last.Frame < frame) return last;
            }
            return null;
        }
    }

    /// The frames kept, and the checkpoints newest first, for the rewind timeline; nothing is removed.
    public List<long> Frames() { lock (_lock) return _entries.Select(e => e.Frame).ToList(); }

    public IEnumerable<(long Frame, Func<byte[]> State)> Newest()
    {
        List<Entry> entries;
        lock (_lock) entries = _entries.ToList();
        for (var i = entries.Count - 1; i >= 0; i--) yield return (entries[i].Frame, entries[i].RestoreData);
    }

    public void Clear()
    {
        lock (_lock) { _entries.Clear(); _bytesUsed = 0; Unavailable = false; }
    }
}
