using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Kestrel.Emulation;

/// Rewind for consoles whose save states run to many megabytes (N64, PSP, Dreamcast, Saturn, GameCube, Wii): the
/// newest checkpoint is kept whole, and each older one only as what changed on the way to the next (the two XORed,
/// then compressed: mostly zeros, so a few hundred kilobytes where the state is tens of megabytes). Stepping back
/// undoes one change at a time, so going back a step costs one small decompression whatever the state's size.
/// The small-state consoles keep RewindHistory, unchanged.
public sealed class DeltaRewindHistory
{
    public sealed record Point(long Frame, byte[] State);

    private sealed record Change(long Frame, byte[] Packed, int Length, bool Xor);

    /// The changes' budget; the newest state comes on top of it.
    private const long Budget = 256L << 20;
    private const int LargestState = 256 << 20;
    private const int MaximumEntries = 900;

    private readonly object _lock = new();
    private readonly List<Change> _older = new();
    private byte[]? _head;
    private long _headFrame;
    private long _bytesUsed;
    /// A state buffer nothing uses any more, for the next save (no new 30 MB array each time).
    private byte[]? _spare;

    public bool Unavailable { get; set; }

    public int Count { get { lock (_lock) return _older.Count + (_head == null ? 0 : 1); } }
    public long BytesUsed { get { lock (_lock) return _bytesUsed + (_head?.Length ?? 0); } }
    /// Checkpoints the budget holds at the changes' recent size (0 before the first).
    public double Holds { get { lock (_lock) return _changeSize > 0 ? Budget / _changeSize : 0; } }
    private double _changeSize;
    /// The changes' packing time and size, summed since the last Stats call (for KESTREL_PERF).
    private double _packSeconds;
    private long _packBytes;
    private int _packCount;

    /// A buffer of exactly `size` bytes for the core to save into, reused when one is free.
    public byte[] Rent(int size)
    {
        var spare = System.Threading.Interlocked.Exchange(ref _spare, null);
        return spare?.Length == size ? spare : GC.AllocateUninitializedArray<byte>(size);
    }

    /// Takes ownership of `state`: it becomes the newest checkpoint. Runs off the game's thread.
    public void Append(byte[] state, long frame)
    {
        if (state.Length > LargestState) { Unavailable = true; return; }
        lock (_lock)
        {
            if (_head != null)
            {
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                var xor = _head.Length == state.Length;
                // The old newest becomes what changed since it: XORed in place, then packed; its buffer is free after.
                if (xor) Xor(_head, state);
                var packed = Deflate(_head);
                _older.Add(new Change(_headFrame, packed, _head.Length, xor));
                _bytesUsed += packed.Length;
                _spare = _head;
                _packSeconds += System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
                _packBytes += packed.Length;
                _changeSize = _changeSize == 0 ? packed.Length : _changeSize * 0.9 + packed.Length * 0.1;
                _packCount++;
            }
            _head = state;
            _headFrame = frame;
            var drop = 0;
            while (drop < _older.Count && (_bytesUsed > Budget || _older.Count - drop > MaximumEntries))
                _bytesUsed -= _older[drop++].Packed.Length;
            if (drop > 0) _older.RemoveRange(0, drop);
        }
    }

    /// Goes back to the newest checkpoint before `frame`, and on to the first at or before `target` (or the oldest
    /// kept): it and everything after it leave the history, as playing on from there starts a new path.
    public Point? TakeBack(long frame, long target)
    {
        lock (_lock)
        {
            Point? found = null;
            while (_head != null)
            {
                var state = _head;
                var at = _headFrame;
                PopHead();
                if (at >= frame) continue;
                found = new Point(at, state);
                if (at <= target) break;
            }
            return found;
        }
    }

    /// The frames kept, for the rewind timeline.
    public List<long> Frames()
    {
        lock (_lock)
        {
            var frames = _older.Select(c => c.Frame).ToList();
            if (_head != null) frames.Add(_headFrame);
            return frames;
        }
    }

    /// The checkpoints newest first, rebuilt one after another beside the history, which stays as it is. A state is
    /// only good until the next one is asked for. The game must be paused (nothing appended meanwhile).
    public IEnumerable<(long Frame, Func<byte[]> State)> Newest()
    {
        List<Change> older;
        byte[]? state;
        long frame;
        lock (_lock) (older, state, frame) = (_older.ToList(), _head, _headFrame);
        if (state == null) yield break;
        yield return (frame, () => state);
        // Two buffers in turn: the one before is needed to undo the change; the history's own newest is never written.
        byte[]? free = null;
        for (var i = older.Count - 1; i >= 0; i--)
        {
            var change = older[i];
            var earlier = free?.Length == change.Length ? free : GC.AllocateUninitializedArray<byte>(change.Length);
            Inflate(change.Packed, earlier);
            if (change.Xor) Xor(earlier, state);
            free = i == older.Count - 1 ? null : state;
            state = earlier;
            yield return (change.Frame, () => earlier);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _older.Clear();
            _head = null;
            _bytesUsed = 0;
            _spare = null;
            _changeSize = 0;
            Unavailable = false;
        }
    }

    /// "N kept, X MB, changes Y KB each packed in Z ms" since the last call.
    public string Stats()
    {
        lock (_lock)
        {
            var text = $"{_older.Count + (_head == null ? 0 : 1)} kept, {(_bytesUsed + (_head?.Length ?? 0)) / 1048576.0:0.0} MB"
                + (_packCount > 0 ? $", changes {_packBytes / 1024.0 / _packCount:0} KB each, packed in {_packSeconds * 1000 / _packCount:0.0} ms" : "");
            _packSeconds = 0;
            _packBytes = 0;
            _packCount = 0;
            return text;
        }
    }

    /// The newest is gone: the one before it is rebuilt from the newest and the change between them.
    private void PopHead()
    {
        var newest = _head!;
        if (_older.Count == 0) { _head = null; return; }
        var change = _older[^1];
        _older.RemoveAt(_older.Count - 1);
        _bytesUsed -= change.Packed.Length;
        var state = Inflate(change.Packed, change.Length);
        if (change.Xor) Xor(state, newest);
        _head = state;
        _headFrame = change.Frame;
    }

    private static void Xor(Span<byte> into, ReadOnlySpan<byte> with)
    {
        var a = MemoryMarshal.Cast<byte, Vector<byte>>(into);
        var b = MemoryMarshal.Cast<byte, Vector<byte>>(with);
        for (var i = 0; i < a.Length; i++) a[i] ^= b[i];
        for (var i = a.Length * Vector<byte>.Count; i < into.Length; i++) into[i] ^= with[i];
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true)) deflate.Write(data);
        return output.ToArray();
    }

    private static byte[] Inflate(byte[] packed, int length)
    {
        var data = GC.AllocateUninitializedArray<byte>(length);
        Inflate(packed, data);
        return data;
    }

    private static void Inflate(byte[] packed, byte[] data)
    {
        using var input = new MemoryStream(packed);
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        inflate.ReadExactly(data);
    }
}
