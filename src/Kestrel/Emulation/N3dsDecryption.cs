using System.Runtime.InteropServices;
using System.Text;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// Decrypts an encrypted 3DS game once, with the player's own aes_keys.txt, so the 3DS core (Azahar, which refuses
/// encrypted games) can start it (iOS N3DSDecryption). The work is the iPhone app's own library, n3ds_crypto.dll, built
/// from the same source. The difference on a PC: the player's file is never changed. A cartridge image or program is
/// copied into Kestrel Lab's data folder and decrypted there (in place, with the library's journal, so a cancelled run
/// continues where it stopped); a .cia becomes a decrypted .cxi there. The game then starts from that copy.
public static unsafe class N3dsDecryption
{
    public const int Ok = 0, InvalidArgument = 1, IoError = 2, NoMemory = 3, KeysFileError = 4, MissingKey = 5, NeedsSeed = 6,
        UnsupportedFormat = 7, NoSpace = 8, Corrupt = 9, Cancelled = 10;

    /// Why a decryption stopped: the library's status and its own (technical, English) message.
    public sealed class Failure : Exception
    {
        public int Status { get; }
        public string Detail { get; }

        public Failure(int status, string detail) : base(Explain(status, detail))
        {
            Status = status;
            Detail = detail;
        }

        /// What happened and what to do, in plain words for the player (the iPhone's sentences, for a PC).
        private static string Explain(int status, string message) => status switch
        {
            MissingKey => $"Your aes_keys.txt is missing {(MissingKeyNames(message) is { Length: > 0 } names ? names : "a key this game needs")}. Add it to the file, add the file again in Settings › System files › Nintendo 3DS, then press Play.",
            KeysFileError => "Your aes_keys.txt can't be read. Add it again in Settings › System files › Nintendo 3DS.",
            NeedsSeed => "This game also needs its seed: the small .dat file named after the game's title ID (or a seeddb.bin), from your own 3DS. Add it in Settings › System files › Nintendo 3DS, then press Play.",
            UnsupportedFormat => "Kestrel Lab can't decrypt this kind of 3DS file. Add the game itself (a .3ds, .cci, .cxi or .cia), not an update, DLC or DSiWare.",
            NoSpace => NeededBytes(message) is long bytes
                ? $"There isn't enough free space for the decrypted copy. Free up at least {bytes / 1048576.0 / 1024:0.0} GB on the drive with Kestrel Lab's data folder, then press Play."
                : "There isn't enough free space for the decrypted copy. Free up some space on the drive with Kestrel Lab's data folder, then press Play.",
            Corrupt => "The decrypted game didn't match its checksums, so it wasn't used. Your aes_keys.txt may have a wrong key, or this copy of the game is damaged.",
            NoMemory => "The PC ran low on memory. Close other programs, then press Play: Kestrel Lab continues where it stopped.",
            Cancelled => "Decryption paused. Press Play to continue where it stopped.",
            _ => "Kestrel Lab couldn't read or write this game's files. Make sure there's free space, then press Play: Kestrel Lab continues where it stopped.",
        };

        /// The key names in "The keys file is missing: a, b."
        private static string MissingKeyNames(string message)
        {
            var at = message.IndexOf("missing: ", StringComparison.Ordinal);
            if (at < 0) return "";
            var rest = message[(at + 9)..];
            var end = rest.IndexOf('.');
            return (end >= 0 ? rest[..end] : rest).Trim();
        }

        /// "… (needs 812 MB free)." from the library's space check.
        private static long? NeededBytes(string message)
        {
            var at = message.IndexOf("needs ", StringComparison.Ordinal);
            if (at < 0) return null;
            var digits = new string(message[(at + 6)..].TakeWhile(char.IsDigit).ToArray());
            return long.TryParse(digits, out var megabytes) ? megabytes << 20 : null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeError
    {
        public int Code;
        public fixed byte Message[512];

        public string Text
        {
            get
            {
                fixed (byte* p = Message) return Marshal.PtrToStringUTF8((IntPtr)p) ?? "";
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo
    {
        public int Format, Encrypted, UsesSeed, PartlyDecrypted;
        public ulong TitleId;
    }

    private const int FormatCia = 3;

    // MARK: The library

    private static readonly Lazy<IntPtr> Library = new(() =>
    {
        var path = Path.Combine(AppPaths.Cores, "n3ds_crypto.dll");
        return File.Exists(path) && NativeLibrary.TryLoad(path, out var handle) ? handle : IntPtr.Zero;
    });

    /// True when this copy has the library (the full download does).
    public static bool Available => Library.Value != IntPtr.Zero;

    private static IntPtr Export(string name) => NativeLibrary.GetExport(Library.Value, name);

    private static int KeysLoad(string path, out IntPtr keys, NativeError* error)
    {
        var load = (delegate* unmanaged<byte*, IntPtr*, NativeError*, int>)Export("n3ds_keys_load_file");
        var bytes = Utf8(path);
        IntPtr result;
        fixed (byte* p = bytes) { var status = load(p, &result, error); keys = result; return status; }
    }

    private static void KeysFree(IntPtr keys) => ((delegate* unmanaged<IntPtr, void>)Export("n3ds_keys_free"))(keys);

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text.Replace('\\', '/') + "\0");

    private static FileInfo? Inspect(string path)
    {
        if (!Available) return null;
        var inspect = (delegate* unmanaged<byte*, FileInfo*, NativeError*, int>)Export("n3ds_inspect");
        FileInfo info;
        NativeError error;
        fixed (byte* p = Utf8(path)) return inspect(p, &info, &error) == Ok ? info : null;
    }

    // MARK: Files

    /// The player's keys (as on iPhone, where Azahar's own sysdata folder holds them).
    public static string KeysFile => Path.Combine(AppPaths.SystemFiles, "Azahar", "sysdata", "aes_keys.txt");
    public static string SeedsFile => Path.Combine(AppPaths.SystemFiles, "Azahar", "sysdata", "seeddb.bin");

    private static string Folder(Game game) => Path.Combine(AppPaths.Root, "Cache", "3DS", game.Id.ToString().ToUpperInvariant());

    /// Where the decrypted copy of `source` goes: the same kind of file, or a .cxi for a .cia.
    private static string CopyPath(Game game, string source, bool cia) =>
        Path.Combine(Folder(game), "game" + (cia ? ".cxi" : Path.GetExtension(source).ToLowerInvariant()));

    private static string Journal(string path) => Path.Combine(Path.GetDirectoryName(path)!, "." + Path.GetFileName(path) + ".texel-3ds-decrypt");

    /// The decrypted copy to start, when it is complete and newer than the player's file; null otherwise.
    public static string? Ready(Game game)
    {
        try
        {
            var folder = Folder(game);
            if (!Directory.Exists(folder)) return null;
            foreach (var file in Directory.EnumerateFiles(folder, "game.*"))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is ".copying" or ".texel-tmp") continue;
                if (File.Exists(Journal(file)) || !File.Exists(file + ".done")) continue;
                if (File.GetLastWriteTimeUtc(game.Path) > File.GetLastWriteTimeUtc(file + ".done")) continue;
                return file;
            }
        }
        catch (IOException) { }
        return null;
    }

    /// True when the game has to be decrypted before it can start.
    public static bool NeedsDecryption(Game game, string source) =>
        Ready(game) == null && Inspect(source) is { } info && (info.Encrypted != 0 || info.PartlyDecrypted != 0);

    /// Removes a game's decrypted copy (when the game leaves the library).
    public static void Forget(Game game)
    {
        try { if (Directory.Exists(Folder(game))) Directory.Delete(Folder(game), recursive: true); }
        catch (IOException) { }
    }

    // MARK: Decrypting

    private sealed class Progress
    {
        public required Action<double> Report;
        public required Func<bool> Cancel;
        public double Start, Share = 1;
    }

    [UnmanagedCallersOnly]
    private static int OnProgress(IntPtr context, ulong done, ulong total)
    {
        if (GCHandle.FromIntPtr(context).Target is not Progress progress) return 0;
        progress.Report(progress.Start + progress.Share * (total == 0 ? 0 : Math.Min(1, (double)done / total)));
        return progress.Cancel() ? 1 : 0;
    }

    /// Decrypts `source` (the game's file, or what was unpacked from its archive) into the data folder. Blocks, so
    /// call it off the window's thread. `report` gets 0 to 1; `cancel` is asked about every 2 MB. Returns the file to
    /// start. Throws Failure.
    public static string Run(Game game, string source, Action<double> report, Func<bool> cancel)
    {
        if (!Available) throw new Failure(UnsupportedFormat, "n3ds_crypto.dll is missing");
        if (!File.Exists(KeysFile)) throw new Failure(KeysFileError, "no keys file");
        NativeError error;
        if (KeysLoad(KeysFile, out var keys, &error) != Ok || keys == IntPtr.Zero)
            throw new Failure(error.Code == Ok ? KeysFileError : error.Code, error.Text);
        var progress = new Progress { Report = report, Cancel = cancel };
        var handle = GCHandle.Alloc(progress);
        try
        {
            var cia = Inspect(source) is { Format: FormatCia };
            var target = CopyPath(game, source, cia);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Delete(target + ".done");
            var seeds = File.Exists(SeedsFile) ? Utf8(SeedsFile) : null;
            int status;
            fixed (byte* seedPath = seeds)
            {
                if (cia)
                {
                    var decrypt = (delegate* unmanaged<byte*, byte*, int, IntPtr, byte*, delegate* unmanaged<IntPtr, ulong, ulong, int>, IntPtr, NativeError*, int>)Export("n3ds_decrypt_cia");
                    fixed (byte* from = Utf8(source)) fixed (byte* to = Utf8(target))
                        status = decrypt(from, to, 1 /* N3DS_CIA_OUTPUT_CXI */, keys, seedPath, &OnProgress, GCHandle.ToIntPtr(handle), &error);
                }
                else
                {
                    // The copy first (a third of the bar), unless a stopped run left one with its journal.
                    if (!File.Exists(target) || !File.Exists(Journal(target)))
                    {
                        progress.Share = 0.3;
                        CopyWithProgress(source, target, progress);
                        progress.Start = 0.3;
                        progress.Share = 0.7;
                    }
                    var decrypt = (delegate* unmanaged<byte*, IntPtr, byte*, delegate* unmanaged<IntPtr, ulong, ulong, int>, IntPtr, NativeError*, int>)Export("n3ds_decrypt_in_place");
                    fixed (byte* path = Utf8(target))
                        status = decrypt(path, keys, seedPath, &OnProgress, GCHandle.ToIntPtr(handle), &error);
                }
            }
            if (status != Ok) throw new Failure(status, error.Text);
            File.WriteAllText(target + ".done", Path.GetFileName(source));
            report(1);
            return target;
        }
        finally
        {
            handle.Free();
            KeysFree(keys);
        }
    }

    /// Whether the library reads this file as encrypted (null when it can't read it, or this copy has no library).
    public static bool? IsEncrypted(string path) => Inspect(path) is { } info ? info.Encrypted != 0 || info.PartlyDecrypted != 0 : null;

    /// Decrypts a whole .cia into a decrypted .cia (an update or DLC, for the 3DS core's installer: N3dsContent).
    /// Throws Failure.
    public static void DecryptCia(string source, string target)
    {
        if (!Available) throw new Failure(UnsupportedFormat, "n3ds_crypto.dll is missing");
        if (!File.Exists(KeysFile)) throw new Failure(KeysFileError, "no keys file");
        NativeError error;
        if (KeysLoad(KeysFile, out var keys, &error) != Ok || keys == IntPtr.Zero)
            throw new Failure(error.Code == Ok ? KeysFileError : error.Code, error.Text);
        try
        {
            var seeds = File.Exists(SeedsFile) ? Utf8(SeedsFile) : null;
            var decrypt = (delegate* unmanaged<byte*, byte*, int, IntPtr, byte*, delegate* unmanaged<IntPtr, ulong, ulong, int>, IntPtr, NativeError*, int>)Export("n3ds_decrypt_cia");
            int status;
            fixed (byte* seedPath = seeds) fixed (byte* from = Utf8(source)) fixed (byte* to = Utf8(target))
                status = decrypt(from, to, 0 /* N3DS_CIA_OUTPUT_CIA */, keys, seedPath, null, IntPtr.Zero, &error);
            if (status != Ok) throw new Failure(status, error.Text);
        }
        finally { KeysFree(keys); }
    }

    /// Copies the player's file into the data folder (to a .copying file, renamed at the end).
    private static void CopyWithProgress(string source, string target, Progress progress)
    {
        var partial = target + ".copying";
        var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target))!).AvailableFreeSpace;
        var size = new System.IO.FileInfo(source).Length;
        if (free < size + (64L << 20)) throw new Failure(NoSpace, $"Not enough free space (needs {(size + (64L << 20) - free + 1048575) >> 20} MB free).");
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
        using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            var buffer = new byte[4 << 20];
            long done = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
                done += read;
                progress.Report(progress.Start + progress.Share * done / Math.Max(1, size));
                if (progress.Cancel()) throw new Failure(Cancelled, "cancelled while copying");
            }
        }
        File.Move(partial, target, overwrite: true);
    }

    // MARK: Keys and seeds (Settings › System files)

    /// The names of keys encrypted games may need that the text lacks (empty when complete). Throws when the text
    /// names none of the 3DS AES keys.
    public static string[] MissingKeys(string text)
    {
        if (!Available)
            return text.Split('\n').Any(line => line.TrimStart().StartsWith("slot0x", StringComparison.OrdinalIgnoreCase) && line.Contains('='))
                ? Array.Empty<string>() : throw new InvalidDataException("That file isn't an aes_keys.txt: it names none of the 3DS AES keys.");
        var parse = (delegate* unmanaged<byte*, nuint, IntPtr*, NativeError*, int>)Export("n3ds_keys_parse");
        var count = (delegate* unmanaged<IntPtr, nuint>)Export("n3ds_keys_count");
        var missing = (delegate* unmanaged<IntPtr, int, byte*, nuint, nuint>)Export("n3ds_keys_missing");
        var bytes = Encoding.UTF8.GetBytes(text);
        IntPtr keys;
        NativeError error;
        fixed (byte* p = bytes)
            if (parse(p, (nuint)bytes.Length, &keys, &error) != Ok || keys == IntPtr.Zero) throw new InvalidDataException("That file isn't an aes_keys.txt.");
        try
        {
            if (count(keys) == 0) throw new InvalidDataException("That file isn't an aes_keys.txt: it names none of the 3DS AES keys.");
            var buffer = new byte[512];
            fixed (byte* b = buffer)
            {
                if (missing(keys, 1, b, (nuint)buffer.Length) == 0) return Array.Empty<string>();
                return (Marshal.PtrToStringUTF8((IntPtr)b) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
        }
        finally { KeysFree(keys); }
    }

    /// The title ID a single-seed file is named after, or null when it isn't one (16 bytes, named with 16 hex digits
    /// and .dat or .bin).
    public static ulong? SingleSeedTitleId(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var stem = Path.GetFileNameWithoutExtension(path);
        if (ext is not (".dat" or ".bin") || stem.Length != 16 || !ulong.TryParse(stem, System.Globalization.NumberStyles.HexNumber, null, out var id)) return null;
        return new System.IO.FileInfo(path).Length == 16 ? id : null;
    }

    /// The seeds in a seeddb.bin, by title ID. Throws when the data isn't one.
    private static Dictionary<ulong, byte[]> ParseSeeds(byte[] bytes)
    {
        if (bytes.Length < 16) throw new InvalidDataException("That file isn't a seeddb.bin.");
        var count = BitConverter.ToInt32(bytes, 0);
        if (count <= 0 || count > 1 << 20 || bytes.Length < 16 + count * 32) throw new InvalidDataException("That file isn't a seeddb.bin.");
        var seeds = new Dictionary<ulong, byte[]>();
        for (var i = 0; i < count; i++)
        {
            var at = 16 + i * 32;
            seeds[BitConverter.ToUInt64(bytes, at)] = bytes[(at + 8)..(at + 24)];
        }
        return seeds;
    }

    /// Adds the seed in a single-seed file, or every seed in a seeddb.bin, to Kestrel Lab's seeddb.bin. Returns how
    /// many it added.
    public static int AddSeeds(string path)
    {
        var incoming = SingleSeedTitleId(path) is ulong id
            ? new Dictionary<ulong, byte[]> { [id] = File.ReadAllBytes(path) }
            : ParseSeeds(File.ReadAllBytes(path));
        Dictionary<ulong, byte[]> seeds;
        try { seeds = File.Exists(SeedsFile) ? ParseSeeds(File.ReadAllBytes(SeedsFile)) : new(); }
        catch (InvalidDataException) { seeds = new(); }
        foreach (var (title, seed) in incoming) if (seed.Length == 16) seeds[title] = seed;
        using var data = new MemoryStream();
        data.Write(BitConverter.GetBytes(seeds.Count));
        data.Write(new byte[12]);
        foreach (var (title, seed) in seeds.OrderBy(pair => pair.Key))
        {
            data.Write(BitConverter.GetBytes(title));
            data.Write(seed);
            data.Write(new byte[8]);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(SeedsFile)!);
        AtomicFile.Write(SeedsFile, data.ToArray());
        return incoming.Count;
    }
}
