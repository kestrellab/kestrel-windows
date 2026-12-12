using System.Threading.Tasks;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// The rewind timeline's side of the game (iOS QuickRewindView's snapshot). The checkpoints keep no pictures, so play
/// costs nothing extra: while the paused player looks at the timeline, each moment is loaded, run for its picture and
/// left again, and the game goes back to where it was when the timeline closes.
public sealed partial class EmulatorSession
{
    public sealed record RewindPicture(long Frame, uint[] Pixels, int Width, int Height);

    private const int PictureEdge = 400, MostMoments = 120;

    /// Where the game was when the timeline opened; null while it is closed.
    private byte[]? _timelineNow;
    private IEnumerator<(long Frame, Func<byte[]> State)>? _timelineWalk;
    private Queue<long> _timelineWanted = new();

    /// Opens the timeline: the moments to show as (frame, seconds back), newest first, or null when there are none.
    public Task<List<(long Frame, double Back)>?> OpenTimelineAsync() => Invoke(() =>
    {
        if (!CanRewind || Netplay is { Active: true } || _timelineNow != null) return null;
        _historyWork.Wait();
        var fps = Core.AvInfo.Timing.Fps > 0 ? Core.AvInfo.Timing.Fps : 60;
        var frames = (LargeRewind ? _large.Frames() : _history.Frames()).Where(f => f < _frame).OrderByDescending(f => f).ToList();
        if (frames.Count == 0 || Core.Serialize() is not { } now) return null;
        // Half a second apart, or further when the history is long; the oldest is always there.
        var apart = Math.Max(fps / 2, (_frame - frames[^1]) / (double)MostMoments) - 1;
        var moments = new List<(long, double)>();
        var last = long.MaxValue;
        foreach (var frame in frames)
        {
            if (last != long.MaxValue && last - frame < apart && frame != frames[^1]) continue;
            moments.Add((frame, (_frame - frame) / fps));
            last = frame;
        }
        _timelineNow = now;
        _timelineWanted = new Queue<long>(moments.Select(m => m.Item1));
        _timelineWalk = (LargeRewind ? _large.Newest() : _history.Newest()).GetEnumerator();
        return (List<(long, double)>?)moments;
    });

    /// The next moment's picture, newest first; null after the last one.
    public Task<RewindPicture?> NextTimelinePictureAsync() => Invoke(() =>
    {
        while (_timelineNow != null && _timelineWanted.Count > 0 && _timelineWalk!.MoveNext())
        {
            var (frame, state) = _timelineWalk.Current;
            if (frame != _timelineWanted.Peek()) continue;
            _timelineWanted.Dequeue();
            if (!Core.Unserialize(state())) continue;
            var ran = RunForPicture();
            if (ran > 2 && _timelineWanted.Count % 10 == 0) Log.Write($"rewind timeline: {ran} frames for a picture");
            return Shrunk(frame);
        }
        return null;
    });

    /// Closes the timeline: plays on from `frame`, or from where the game was (null). Returns the state it was in
    /// before, for Undo load, or null when the moment couldn't be loaded (the game is then where it was).
    public Task<byte[]?> CloseTimelineAsync(long? frame) => Invoke(() =>
    {
        if (_timelineNow is not { } now) return null;
        _timelineWalk?.Dispose();
        _timelineWalk = null;
        if (frame is long target && GoBackTo(target)) { _timelineNow = null; return now; }
        LeaveTimeline(picture: true);
        return null;
    });

    /// Back to where the game was when the timeline opened.
    private void LeaveTimeline(bool picture)
    {
        if (_timelineNow is not { } now) return;
        _timelineNow = null;
        Core.Unserialize(now);
        if (!picture) return;
        var ran = RunForPicture();
        // Loaded once more, so no time has passed; on GameCube and Wii that would lose the picture again.
        if (DrawsAnew) _frame += ran;
        else Core.Unserialize(now);
    }

    /// GameCube and Wii states don't hold the picture on the display, which is a flat purple until the game has drawn anew.
    private bool DrawsAnew => Game.System is GameSystem.gamecube or GameSystem.wii;

    /// Runs, without sound, until a loaded state has its picture: two frames (a game at half the console's rate only
    /// draws in one of them), or as many more as Dolphin needs. Returns the frames run.
    private int RunForPicture()
    {
        var ran = 0;
        while (ran < 2 || (DrawsAnew && ran < 10 && ShowsNothing()))
        {
            Core.Run();
            Core.TakeAudio(Span<short>.Empty);
            ran++;
        }
        _resamplePosition = 0;
        return ran;
    }

    /// The picture is one flat colour.
    private bool ShowsNothing()
    {
        Core.CaptureGpuFrame();
        lock (Core.FrameLock)
        {
            int width = Core.FrameWidth, height = Core.FrameHeight;
            if (width <= 0 || height <= 0 || Core.Frame.Length < width * height) return true;
            var first = Core.Frame[height / 2 * width + width / 2];
            for (var y = 1; y < 16; y++)
                for (var x = 1; x < 16; x++)
                    if (Core.Frame[y * height / 16 * width + x * width / 16] != first) return false;
            return true;
        }
    }

    private RewindPicture? Shrunk(long frame)
    {
        Core.CaptureGpuFrame();
        lock (Core.FrameLock)
        {
            int width = Core.FrameWidth, height = Core.FrameHeight;
            if (width <= 0 || height <= 0 || Core.Frame.Length < width * height) return null;
            var scale = Math.Min(1, PictureEdge / (double)Math.Max(width, height));
            int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
            var pixels = new uint[w * h];
            for (var y = 0; y < h; y++)
            {
                var row = (int)((y + 0.5) * height / h) * width;
                for (var x = 0; x < w; x++) pixels[y * w + x] = Core.Frame[row + (int)((x + 0.5) * width / w)] | 0xFF000000;
            }
            return new RewindPicture(frame, pixels, w, h);
        }
    }
}
