using System.Runtime.InteropServices;
using System.Text.Json;
using Kestrel.Models;

namespace Kestrel.Controller;

/// A song the player added for the menus (iOS UserMusicTrack). The file is copied into the data folder, so it keeps
/// working when the original is moved or deleted.
public sealed record UserSong(Guid Id, string Name, string File)
{
    /// What the MenuTrack setting holds when this song is chosen.
    public string Choice => UserMusic.Prefix + Id.ToString().ToUpperInvariant();
}

/// The player's own menu music (iOS UserMusicStore): at most three songs in the data folder's MenuMusic, with a small
/// index. Windows' own Media Foundation reads them; nothing is played from outside the data folder.
public static unsafe class UserMusic
{
    public const int Limit = 3;
    public const string Prefix = "user:";
    public const int Rate = 48000;
    /// Longer songs play their first twelve minutes, so a mistaken two-hour file doesn't fill the memory.
    private const int LongestFrames = Rate * 60 * 12;
    public static readonly string[] Extensions = { "mp3", "m4a", "aac", "wav", "wma", "flac" };

    private static string Folder => Path.Combine(AppPaths.Root, "MenuMusic");
    private static string Index => Path.Combine(Folder, "tracks.json");

    public static List<UserSong> All()
    {
        try
        {
            if (!File.Exists(Index)) return new();
            return (JsonSerializer.Deserialize<List<UserSong>>(File.ReadAllText(Index)) ?? new()).Where(song => File.Exists(PathOf(song))).ToList();
        }
        catch (Exception error) { Log.Write("menu music: " + error.Message); return new(); }
    }

    private static void Save(List<UserSong> songs)
    {
        Directory.CreateDirectory(Folder);
        AtomicFile.Write(Index, JsonSerializer.SerializeToUtf8Bytes(songs));
    }

    private static string PathOf(UserSong song) => Path.Combine(Folder, Path.GetFileName(song.File));

    public static UserSong? Find(string choice) => All().FirstOrDefault(song => song.Choice == choice);

    /// Copies a picked song in, once it's known to play. Throws with a sentence for the player. Not on the window's thread.
    public static UserSong Add(string path)
    {
        var name = Path.GetFileName(path);
        var songs = All();
        if (songs.Count >= Limit) throw new InvalidDataException($"You can keep up to {Limit} songs. Remove one first.");
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (!Extensions.Contains(ext)) throw new InvalidDataException($"{name} isn't a song Kestrel Lab can play. Use MP3, M4A, AAC, WAV, WMA or FLAC.");
        short[] heard;
        try { heard = Decode(path, Rate); }
        catch (Exception error)
        {
            Log.Write($"menu music: {name}: {error.Message}");
            throw new InvalidDataException($"{name} couldn't be read. Songs with copy protection can't be used.");
        }
        if (heard.Length < Rate) throw new InvalidDataException($"{name} is too short to use as music.");
        var id = Guid.NewGuid();
        var song = new UserSong(id, Path.GetFileNameWithoutExtension(path), id.ToString().ToUpperInvariant() + "." + ext);
        Directory.CreateDirectory(Folder);
        File.Copy(path, PathOf(song));
        songs.Add(song);
        Save(songs);
        return song;
    }

    /// A new name for a song (iOS MenuAudio.renameSong): trimmed, at most 60 characters; an empty name changes nothing.
    public static void Rename(UserSong song, string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length > 60) trimmed = trimmed[..60];
        if (trimmed.Length == 0) return;
        Save(All().Select(other => other.Id == song.Id ? other with { Name = trimmed } : other).ToList());
    }

    public static void Remove(UserSong song)
    {
        Save(All().Where(other => other.Id != song.Id).ToList());
        try { File.Delete(PathOf(song)); } catch (IOException) { }
    }

    /// The song as 48 kHz stereo, and the frame it goes back to from its end. Its last two seconds (a quarter of a short
    /// song) are faded into its opening, so it repeats without a gap: the next pass starts after that opening.
    public static (short[] samples, int from) Load(UserSong song) => Loop(Decode(PathOf(song), LongestFrames));

    public static (short[] samples, int from) Loop(short[] samples)
    {
        var frames = samples.Length / 2;
        var fade = Math.Min(Rate * 2, frames / 4);
        for (var i = 0; i < fade; i++)
        {
            var mix = (float)i / fade;
            for (var side = 0; side < 2; side++)
            {
                var at = (frames - fade + i) * 2 + side;
                samples[at] = (short)(samples[at] * (1 - mix) + samples[i * 2 + side] * mix);
            }
        }
        return (samples, fade);
    }

    /// `KestrelLab.exe --music-check <report.txt> [songs...]`: a made-up 44.1 kHz stereo WAV added, read back, looped and
    /// removed, then any songs named are read. Needs KESTREL_DATA_FOLDER set to a throwaway folder.
    public static int SelfCheck(string report, IEnumerable<string> files)
    {
        var lines = new List<string>();
        var failed = false;
        void Expect(bool passed, string what) { lines.Add((passed ? "ok    " : "FAIL  ") + what); failed |= !passed; }
        var wav = Path.Combine(AppPaths.Root, "check tone.wav");
        try
        {
            // Four seconds: 441 Hz on the left, silence on the right.
            const int from = 44100, frames = from * 4;
            using (var writer = new BinaryWriter(File.Create(wav)))
            {
                writer.Write("RIFF"u8); writer.Write(36 + frames * 4); writer.Write("WAVEfmt "u8); writer.Write(16);
                writer.Write((short)1); writer.Write((short)2); writer.Write(from); writer.Write(from * 4); writer.Write((short)4); writer.Write((short)16);
                writer.Write("data"u8); writer.Write(frames * 4);
                for (var i = 0; i < frames; i++) { writer.Write((short)(Math.Sin(2 * Math.PI * 441 * i / from) * 16000)); writer.Write((short)0); }
            }
            var song = Add(wav);
            Expect(song.Name == "check tone" && Find(song.Choice) != null, "a song is added and found by its choice");
            var heard = Decode(PathOf(song), LongestFrames);
            Expect(Math.Abs(heard.Length / 2 - Rate * 4) < 100, $"it has its four seconds at 48 kHz ({heard.Length / 2} frames)");
            var rises = Enumerable.Range(1, heard.Length / 2 - 1).Count(i => heard[(i - 1) * 2] < 0 && heard[i * 2] >= 0);
            Expect(Math.Abs(rises - 441 * 4) < 4, $"at the same pitch ({rises / 4.0:0.#} Hz)");
            Expect(Enumerable.Range(0, heard.Length / 2).Max(i => Math.Abs((int)heard[i * 2])) is > 15500 and < 16500
                && Enumerable.Range(0, heard.Length / 2).All(i => heard[i * 2 + 1] == 0), "with its left and right sides apart");
            var (samples, start) = Load(song);
            Expect(start == samples.Length / 2 / 4, "it goes back to the end of its fade");
            Expect(Math.Abs(samples[^2] - heard[(start - 1) * 2]) < 200, "where the sound carries straight on");
            Remove(song);
            Expect(All().Count == 0 && !File.Exists(PathOf(song)), "removing it deletes its copy");
            foreach (var file in files) lines.Add($"{Path.GetFileName(file)}: {Decode(file, LongestFrames).Length / 2 / (double)Rate:0.0} s");
        }
        catch (Exception error) { Expect(false, error.ToString()); }
        finally { File.Delete(wav); }
        lines.Add(failed ? "FAILED" : "PASSED");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }

    // MARK: Media Foundation

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] private static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);

    private const uint FirstAudioStream = 0xFFFFFFFD;
    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid Audio = new("73647561-0000-0010-8000-00aa00389b71"), Float = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), SampleRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");

    private static void* Method(IntPtr target, int slot) => (*(void***)target)[slot];
    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    /// A song file as 48 kHz stereo, at most `longest` frames of it.
    private static short[] Decode(string path, int longest)
    {
        Check(MFStartup(0x00020070, 1));
        IntPtr reader = default, wanted = default;
        try
        {
            Check(MFCreateSourceReaderFromURL(path, default, out reader));
            Check(MFCreateMediaType(out wanted));
            SetGuid(wanted, MajorType, Audio);
            SetGuid(wanted, Subtype, Float);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Method(reader, 7))(reader, FirstAudioStream, default, wanted));
            var output = new List<short>(Rate * 60);
            int channels = 0, rate = 0;
            // Between blocks: where the next output frame falls, counted from the last block's final frame.
            double at = 1;
            float lastLeft = 0, lastRight = 0;
            while (output.Count / 2 < longest)
            {
                uint flags = 0;
                IntPtr sample = default;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Method(reader, 9))(reader, FirstAudioStream, 0, null, &flags, null, &sample));
                try
                {
                    // An error, or the end.
                    if ((flags & 1) != 0) throw new InvalidDataException("the song stops in an error");
                    if (sample != default)
                    {
                        // The decoder's own format (its rate can change on the way, as HE-AAC's does).
                        if (channels == 0 || (flags & 0x20) != 0) (channels, rate) = Format(reader);
                        IntPtr buffer = default;
                        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Method(sample, 41))(sample, &buffer));
                        try
                        {
                            float* data;
                            uint bytes;
                            Check(((delegate* unmanaged[Stdcall]<IntPtr, float**, uint*, uint*, int>)Method(buffer, 3))(buffer, &data, null, &bytes));
                            try
                            {
                                var frames = (int)(bytes / 4 / channels);
                                var block = data;
                                var (wide, other) = (channels, channels > 1 ? 1 : 0);
                                // Frame 0 is the last block's final one.
                                float Left(int frame) => frame == 0 ? lastLeft : block[(frame - 1) * wide];
                                float Right(int frame) => frame == 0 ? lastRight : block[(frame - 1) * wide + other];
                                for (; at < frames; at += (double)rate / Rate)
                                {
                                    var whole = (int)at;
                                    var part = (float)(at - whole);
                                    output.Add(Sample(Left(whole) * (1 - part) + Left(whole + 1) * part));
                                    output.Add(Sample(Right(whole) * (1 - part) + Right(whole + 1) * part));
                                }
                                if (frames > 0) { (lastLeft, lastRight) = (Left(frames), Right(frames)); at -= frames; }
                            }
                            finally { ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(buffer, 4))(buffer); }
                        }
                        finally { Marshal.Release(buffer); }
                    }
                    if ((flags & 2) != 0) break;
                }
                finally { if (sample != default) Marshal.Release(sample); }
            }
            return output.ToArray();
        }
        finally
        {
            if (wanted != default) Marshal.Release(wanted);
            if (reader != default) Marshal.Release(reader);
            MFShutdown();
        }
    }

    private static short Sample(float value) => (short)(Math.Clamp(value, -1f, 1f) * 32767);

    private static void SetGuid(IntPtr type, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Method(type, 24))(type, &key, &value));

    private static int Number(IntPtr type, Guid key)
    {
        uint value = 0;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)Method(type, 7))(type, &key, &value));
        return (int)value;
    }

    private static (int channels, int rate) Format(IntPtr reader)
    {
        IntPtr type = default;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Method(reader, 6))(reader, FirstAudioStream, &type));
        try
        {
            var (channels, rate) = (Number(type, Channels), Number(type, SampleRate));
            return channels > 0 && rate > 0 ? (channels, rate) : throw new InvalidDataException("the song has no sound in it");
        }
        finally { Marshal.Release(type); }
    }
}
