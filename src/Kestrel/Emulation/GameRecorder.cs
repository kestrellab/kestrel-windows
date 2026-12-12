using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Records a game to an MP4 (H.264 picture, AAC sound) with Windows' own encoders (Media Foundation; the graphics
/// card's encoder when there is one). The game's thread only copies each picture and its sound into a queue; a
/// thread of its own scales, encodes and writes, so recording doesn't slow the game. Small pictures are enlarged by a
/// whole number (sharp pixels, at least about 1080 lines) and stretched to the game's shape.
public sealed unsafe class GameRecorder : IDisposable
{
    public string Path { get; }
    public DateTime Started { get; } = DateTime.Now;
    public int Width { get; }
    public int Height { get; }

    private readonly double _fps;
    private readonly BlockingCollection<Item> _queue = new(new ConcurrentQueue<Item>());
    private readonly Thread _thread;
    private readonly TaskCompletionSource<string?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentBag<uint[]> _spare = new();
    private int _pendingFrames;
    private volatile bool _failed;
    private long _framesQueued, _framesDropped;

    /// Space a recording needs to start, and below which it stops by itself (keeping what it recorded).
    private const long StartSpace = 2L << 30, StopSpace = 1L << 30;

    /// The drive ran low on space: the recording wants ending (StopAsync), which keeps the video.
    public bool StoppedItself => _lowSpace;
    private volatile bool _lowSpace;

    private static long FreeSpace(string path)
    {
        try { return new System.IO.DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path))!).AvailableFreeSpace; }
        catch (Exception) { return long.MaxValue; }
    }

    private sealed record Item(uint[]? Pixels, int Width, int Height, short[]? Sound, int Count, double Rate);

    private const int AudioRate = 48000;

    private GameRecorder(string path, int width, int height, double fps)
    {
        Path = path;
        Width = width;
        Height = height;
        _fps = fps;
        _thread = new Thread(Work) { IsBackground = true, Name = "Recorder", Priority = ThreadPriority.BelowNormal };
    }

    /// Starts a recording of pictures like this one (width × height shown at `aspect`), at the game's frame rate.
    public static GameRecorder Start(string path, int width, int height, float aspect, double fps)
    {
        if (width <= 0 || height <= 0) throw new InvalidOperationException("there's no picture to record yet");
        if (FreeSpace(path) < StartSpace) throw new InvalidOperationException($"{System.IO.Path.GetPathRoot(path)} has less than 2 GB free");
        var scale = Math.Max(1, 1080 / height);
        var outHeight = Math.Min(2160, height * scale);
        var shape = aspect > 0 ? aspect : width / (double)height;
        var outWidth = (int)Math.Round(outHeight * shape);
        if (outWidth > 3840) { outHeight = (int)(outHeight * 3840.0 / outWidth); outWidth = 3840; }
        var recorder = new GameRecorder(path, outWidth & ~1, outHeight & ~1, fps > 1 ? fps : 60);
        recorder._thread.Start();
        return recorder;
    }

    /// From the game's thread after a frame: the picture (copied) and the sound that went with it.
    public void Add(uint[] pixels, int width, int height, ReadOnlySpan<short> sound, double rate)
    {
        if (_failed || _queue.IsAddingCompleted) return;
        uint[]? copy = null;
        if (width > 0 && height > 0 && pixels.Length >= width * height)
        {
            // Too far behind (a slow PC): the picture is skipped (the one before stays on screen longer); the sound isn't.
            if (Volatile.Read(ref _pendingFrames) > 45) _framesDropped++;
            else
            {
                copy = _spare.TryTake(out var spare) && spare.Length == width * height ? spare : new uint[width * height];
                Array.Copy(pixels, copy, width * height);
                Interlocked.Increment(ref _pendingFrames);
            }
        }
        _framesQueued++;
        try { _queue.Add(new Item(copy, width, height, sound.Length > 0 ? sound.ToArray() : null, sound.Length, rate)); }
        catch (InvalidOperationException) { }
    }

    /// Ends the recording: the file's path once it is written and closed, or null if it failed.
    public Task<string?> StopAsync()
    {
        _queue.CompleteAdding();
        return _done.Task;
    }

    public void Dispose() => _queue.CompleteAdding();

    // MARK: Encoding thread

    private void Work()
    {
        string? result = null;
        IntPtr writer = IntPtr.Zero;
        var started = false;
        try
        {
            CoInitializeEx(IntPtr.Zero, 0);
            Check(MFStartup(0x20070, 0), "MFStartup");
            started = true;
            writer = CreateWriter(hardware: true, out var video, out var audio, out var how);
            Log.Write($"record: {System.IO.Path.GetFileName(Path)} at {Width}x{Height}, {_fps:0.##} fps, {how}");
            Encode(writer, video, audio);
            Check(Call(writer, 11), "Finalize");
            result = Path;
            Log.Write($"record: finished, {_framesQueued} frames ({_framesDropped} skipped), {new System.IO.FileInfo(Path).Length / 1048576.0:0.0} MB");
        }
        catch (Exception error)
        {
            _failed = true;
            Log.Write("record: " + error.Message);
            while (_queue.TryTake(out _)) { }
        }
        finally
        {
            if (writer != IntPtr.Zero) Release(writer);
            if (started) MFShutdown();
            if (result == null) try { System.IO.File.Delete(Path); } catch (Exception) { }
            _done.TrySetResult(result);
        }
    }

    private IntPtr CreateWriter(bool hardware, out int video, out int audio, out string how)
    {
        try
        {
            var writer = OpenWriter(hardware, out video, out audio);
            how = hardware ? "graphics card encoder allowed" : "Windows' software encoder";
            return writer;
        }
        catch (Exception error) when (hardware)
        {
            Log.Write("record: the graphics card's encoder didn't start (" + error.Message + "); Windows' own instead");
            try { System.IO.File.Delete(Path); } catch (Exception) { }
            return CreateWriter(false, out video, out audio, out how);
        }
    }

    private IntPtr OpenWriter(bool hardware, out int video, out int audio)
    {
        IntPtr attributes = IntPtr.Zero, writer = IntPtr.Zero;
        Check(MFCreateAttributes(out attributes, 2), "MFCreateAttributes");
        try
        {
            SetUInt32(attributes, ReadWriteEnableHardwareTransforms, hardware ? 1u : 0u);
            Check(MFCreateSinkWriterFromURL(Path, IntPtr.Zero, attributes, out writer), "MFCreateSinkWriterFromURL");
        }
        finally { Release(attributes); }
        try { Configure(writer, out video, out audio); }
        catch (Exception) { Release(writer); throw; }
        return writer;
    }

    private void Configure(IntPtr writer, out int video, out int audio)
    {

        var frameRate = ((ulong)Math.Round(_fps * 1000) << 32) | 1000u;
        var frameSize = ((ulong)(uint)Width << 32) | (uint)Height;
        var bitrate = (uint)Math.Clamp(Width * (double)Height * _fps * 0.12, 2_000_000, 40_000_000);

        var output = MediaType();
        SetGuid(output, MajorType, MediaTypeVideo);
        SetGuid(output, SubType, VideoFormatH264);
        SetUInt32(output, AverageBitrate, bitrate);
        SetUInt32(output, InterlaceMode, 2);
        SetUInt32(output, Mpeg2Profile, 100);
        SetUInt64(output, FrameSize, frameSize);
        SetUInt64(output, FrameRate, frameRate);
        SetUInt64(output, PixelAspectRatio, (1UL << 32) | 1);
        int stream;
        try { Check(CallOut(writer, 3, output, out stream), "AddStream (H.264)"); }
        finally { Release(output); }
        video = stream;

        var input = MediaType();
        SetGuid(input, MajorType, MediaTypeVideo);
        SetGuid(input, SubType, VideoFormatRgb32);
        SetUInt32(input, InterlaceMode, 2);
        SetUInt32(input, DefaultStride, (uint)(Width * 4));
        SetUInt64(input, FrameSize, frameSize);
        SetUInt64(input, FrameRate, frameRate);
        SetUInt64(input, PixelAspectRatio, (1UL << 32) | 1);
        try { Check(Call(writer, 4, (IntPtr)video, input, IntPtr.Zero), "SetInputMediaType (picture)"); }
        finally { Release(input); }

        var aac = MediaType();
        SetGuid(aac, MajorType, MediaTypeAudio);
        SetGuid(aac, SubType, AudioFormatAac);
        SetUInt32(aac, AudioBitsPerSample, 16);
        SetUInt32(aac, AudioSamplesPerSecond, AudioRate);
        SetUInt32(aac, AudioNumChannels, 2);
        SetUInt32(aac, AudioAvgBytesPerSecond, 24000);
        try { Check(CallOut(writer, 3, aac, out stream), "AddStream (AAC)"); }
        finally { Release(aac); }
        audio = stream;

        var pcm = MediaType();
        SetGuid(pcm, MajorType, MediaTypeAudio);
        SetGuid(pcm, SubType, AudioFormatPcm);
        SetUInt32(pcm, AudioBitsPerSample, 16);
        SetUInt32(pcm, AudioSamplesPerSecond, AudioRate);
        SetUInt32(pcm, AudioNumChannels, 2);
        SetUInt32(pcm, AudioBlockAlignment, 4);
        SetUInt32(pcm, AudioAvgBytesPerSecond, AudioRate * 4);
        try { Check(Call(writer, 4, (IntPtr)audio, pcm, IntPtr.Zero), "SetInputMediaType (sound)"); }
        finally { Release(pcm); }

        Check(Call(writer, 5), "BeginWriting");
    }

    private void Encode(IntPtr writer, int video, int audio)
    {
        long frames = 0, samples = 0;
        var frameTicks = 10_000_000 / _fps;
        // Nearest-pixel scaling: which source column and row each output one takes (rebuilt when the size changes).
        int[] columns = Array.Empty<int>(), rows = Array.Empty<int>();
        int mappedWidth = 0, mappedHeight = 0;
        // The sound, from the game's rate to 48 kHz: the position between the last two input samples.
        double position = 0;
        short lastLeft = 0, lastRight = 0;
        var resampled = new List<short>(4096);

        foreach (var item in _queue.GetConsumingEnumerable())
        {
            if (item.Pixels is { } pixels)
            {
                if (item.Width != mappedWidth || item.Height != mappedHeight)
                {
                    mappedWidth = item.Width;
                    mappedHeight = item.Height;
                    columns = Enumerable.Range(0, Width).Select(x => Math.Min(mappedWidth - 1, (int)((x + 0.5) * mappedWidth / Width))).ToArray();
                    rows = Enumerable.Range(0, Height).Select(y => Math.Min(mappedHeight - 1, (int)((y + 0.5) * mappedHeight / Height))).ToArray();
                }
                var sample = NewSample(Width * Height * 4, out var data);
                try
                {
                    var target = (uint*)data;
                    fixed (uint* source = pixels)
                        for (var y = 0; y < Height; y++)
                        {
                            var row = source + rows[y] * mappedWidth;
                            var line = target + y * Width;
                            for (var x = 0; x < Width; x++) line[x] = row[columns[x]];
                        }
                    Unlock(sample, Width * Height * 4);
                    Check(Call(sample, 36, (IntPtr)(long)Math.Round(frames * frameTicks)), "SetSampleTime");
                    Check(Call(sample, 38, (IntPtr)(long)Math.Round(frameTicks)), "SetSampleDuration");
                    Check(Call(writer, 6, (IntPtr)video, sample), "WriteSample (picture)");
                }
                finally { Release(sample); }
                Interlocked.Decrement(ref _pendingFrames);
                _spare.Add(pixels);
            }
            if (item.Width > 0) frames++; // a skipped picture still takes its place in time
            if (frames % 120 == 0 && !_lowSpace && FreeSpace(Path) < StopSpace)
            {
                Log.Write("record: the drive is almost full; stopping, the video so far is kept");
                _lowSpace = true;
            }

            if (item.Sound is { } sound && item.Count >= 2 && item.Rate > 0)
            {
                resampled.Clear();
                var step = item.Rate / AudioRate;
                var count = item.Count / 2;
                // Linear between samples; `position` runs from -1 (between the last block's end and this one's start).
                while (position < count - 1)
                {
                    var index = (int)Math.Floor(position);
                    var t = position - index;
                    short l0, r0;
                    if (index < 0) { l0 = lastLeft; r0 = lastRight; }
                    else { l0 = sound[index * 2]; r0 = sound[index * 2 + 1]; }
                    var l1 = sound[(index + 1) * 2];
                    var r1 = sound[(index + 1) * 2 + 1];
                    resampled.Add((short)(l0 + (l1 - l0) * t));
                    resampled.Add((short)(r0 + (r1 - r0) * t));
                    position += step;
                }
                position -= count;
                lastLeft = sound[(count - 1) * 2];
                lastRight = sound[(count - 1) * 2 + 1];
                if (resampled.Count > 0)
                {
                    var bytes = resampled.Count * 2;
                    var sample = NewSample(bytes, out var data);
                    try
                    {
                        var target = (short*)data;
                        for (var i = 0; i < resampled.Count; i++) target[i] = resampled[i];
                        Unlock(sample, bytes);
                        var n = resampled.Count / 2;
                        Check(Call(sample, 36, (IntPtr)(samples * 10_000_000L / AudioRate)), "SetSampleTime");
                        Check(Call(sample, 38, (IntPtr)(n * 10_000_000L / AudioRate)), "SetSampleDuration");
                        Check(Call(writer, 6, (IntPtr)audio, sample), "WriteSample (sound)");
                        samples += n;
                    }
                    finally { Release(sample); }
                }
            }
        }
    }

    private IntPtr _lockedBuffer;

    /// A sample with one memory buffer of `bytes`, locked for writing (Unlock sets its length and unlocks it).
    private IntPtr NewSample(int bytes, out IntPtr data)
    {
        Check(MFCreateSample(out var sample), "MFCreateSample");
        Check(MFCreateMemoryBuffer((uint)bytes, out var buffer), "MFCreateMemoryBuffer");
        Check(Call(sample, 42, buffer), "AddBuffer");
        IntPtr pointer;
        uint max, current;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, uint*, uint*, int>)VTable(buffer, 3))(buffer, &pointer, &max, &current), "Lock");
        _lockedBuffer = buffer;
        data = pointer;
        return sample;
    }

    private void Unlock(IntPtr sample, int bytes)
    {
        var buffer = _lockedBuffer;
        Call(buffer, 4);
        Check(Call(buffer, 6, (IntPtr)bytes), "SetCurrentLength");
        Release(buffer);
        _lockedBuffer = IntPtr.Zero;
    }

    // MARK: Media Foundation, by its function table

    private static IntPtr MediaType()
    {
        Check(MFCreateMediaType(out var type), "MFCreateMediaType");
        return type;
    }

    private static IntPtr VTable(IntPtr obj, int slot) => (*(IntPtr**)obj)[slot];
    private static int Call(IntPtr obj, int slot) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)VTable(obj, slot))(obj);
    private static int Call(IntPtr obj, int slot, IntPtr a) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)VTable(obj, slot))(obj, a);
    private static int Call(IntPtr obj, int slot, IntPtr a, IntPtr b) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)VTable(obj, slot))(obj, a, b);
    private static int Call(IntPtr obj, int slot, IntPtr a, IntPtr b, IntPtr c) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr, int>)VTable(obj, slot))(obj, a, b, c);
    private static int CallOut(IntPtr obj, int slot, IntPtr a, out int result)
    {
        int value;
        var code = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int*, int>)VTable(obj, slot))(obj, a, &value);
        result = value;
        return code;
    }
    private static void Release(IntPtr obj) { if (obj != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)VTable(obj, 2))(obj); }

    private static void SetUInt32(IntPtr attributes, Guid key, uint value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)VTable(attributes, 21))(attributes, &key, value), "SetUINT32");
    private static void SetUInt64(IntPtr attributes, Guid key, ulong value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)VTable(attributes, 22))(attributes, &key, value), "SetUINT64");
    private static void SetGuid(IntPtr attributes, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)VTable(attributes, 24))(attributes, &key, &value), "SetGUID");

    private static void Check(int code, string what)
    {
        if (code < 0) throw new InvalidOperationException($"{what} failed (0x{code:X8})");
    }

    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid AverageBitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid InterlaceMode = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid PixelAspectRatio = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid Mpeg2Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    private static readonly Guid AudioNumChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid AudioSamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid AudioBitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid AudioAvgBytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    private static readonly Guid AudioBlockAlignment = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    private static readonly Guid ReadWriteEnableHardwareTransforms = new("a634a91c-822b-41b9-a494-4de4643612b0");
    private static readonly Guid MediaTypeVideo = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MediaTypeAudio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid VideoFormatH264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid VideoFormatRgb32 = new("00000016-0000-0010-8000-00aa00389b71");
    private static readonly Guid AudioFormatAac = new("00001610-0000-0010-8000-00aa00389b71");
    private static readonly Guid AudioFormatPcm = new("00000001-0000-0010-8000-00aa00389b71");

    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint model);
    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr attributes, uint size);
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint length, out IntPtr buffer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    private static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr writer);
}
