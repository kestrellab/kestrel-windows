using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// What an import of the player's Wii system backup may replace. Files Kestrel Lab doesn't have yet are always added;
/// these say what happens to files it has that differ from the backup's. Anything replaced is kept first in
/// WiiNand.ImportBackups (one dated folder per import).
public sealed record WiiNandImportOptions(
    // Take the backup's save of a game Kestrel Lab already has a different save for (each save is taken or left whole).
    bool ReplaceSaves = false,
    // Take the backup's Miis (shared2/menu/FaceLib/RFL_DB.dat) over Kestrel Lab's.
    bool ReplaceMiis = false,
    // Take the backup's settings, installed channels and system data where they differ (the iPhone's default: on,
    // so imported channels keep working). sys/uid.sys always stays Kestrel Lab's.
    bool ReplaceSystemFiles = true);

/// How an import went. Counts are files. `Kept` names what was left as Kestrel Lab had it ("Save for RSPE", "Mii
/// characters", "Console system files (12)"); `Problems` are sentences for the player.
public sealed record WiiNandImportResult(
    bool Succeeded,
    int Added,
    int Replaced,
    int Skipped,
    int Failed,
    string? BackupFolder,
    IReadOnlyList<string> Kept,
    bool HasMiiChannel,
    IReadOnlyList<string> Problems)
{
    /// One or two sentences for the player about what happened.
    public string Summary
    {
        get
        {
            if (!Succeeded) return Problems.Count > 0 ? Problems[0] : "The Wii system backup couldn't be imported.";
            var parts = new List<string>();
            parts.Add(Added == 0 && Replaced == 0
                ? Kept.Count == 0 ? "Kestrel Lab already had everything in this backup." : "Nothing new was added."
                : $"Added {Count(Added)} from your Wii" + (Replaced > 0 ? $" and replaced {Count(Replaced)}." : "."));
            if (Replaced > 0 && BackupFolder != null) parts.Add($"Kestrel Lab's copies of what was replaced are in {BackupFolder}.");
            if (Kept.Count > 0) parts.Add("Kept Kestrel Lab's own: " + string.Join(", ", Kept) + ".");
            if (HasMiiChannel) parts.Add("The Mii Channel is installed.");
            if (Failed > 0) parts.Add($"{Count(Failed)} couldn't be written.");
            return string.Join(" ", parts);
        }
    }

    private static string Count(int files) => files == 1 ? "1 file" : $"{files:N0} files";
}

/// The Wii system storage (NAND) the Dolphin core uses: Saves\User\Wii in Kestrel Lab's data folder (Dolphin's user
/// folder is the libretro save directory plus "User", DolphinLibretro/Boot.cpp, and its Wii root is User\Wii,
/// Common/FileUtil.cpp D_WIIROOT_IDX; Dolphin's saves are not in a per-game folder, CoreCatalog.OwnSaveFolder). Game
/// saves, the Miis (shared2/menu/FaceLib/RFL_DB.dat) and installed channels all live here.
///
/// Settings › System files › Wii imports the player's own console's NAND into it (the iPhone's WiiNAND.swift): a
/// BootMii backup (nand.bin with the keys.bin from the same Wii) decrypted here, or a NAND folder already extracted
/// from their own Wii. Nothing is ever downloaded: no system software, no keys, no Nintendo servers.
public static partial class WiiNand
{
    /// The NAND root (Saves\User\Wii). Not created here: Dolphin creates it on its first run.
    public static string Root => Path.Combine(AppPaths.Saves, "User", "Wii");

    /// Kestrel Lab's copies of anything an import replaced, one dated folder per import.
    public static string ImportBackups => Path.Combine(AppPaths.Root, "Wii import backups");

    /// Where a BootMii backup is decrypted before its files move into the NAND (same drive, so they move, not copy).
    private static string Scratch => Path.Combine(AppPaths.Root, "Wii import (unpacking)");

    // MARK: Mii Channel

    /// The Mii Channel's title id (00010002-HACA).
    public const string MiiChannelTitleId = "0001000248414341";
    public static string MiiChannelTmd => MiiChannelTmdIn(Root);
    public static string MiiChannelTicket => MiiChannelTicketIn(Root);
    public static string MiiDatabase => Path.Combine(Root, "shared2", "menu", "FaceLib", "RFL_DB.dat");
    private static string MiiChannelTmdIn(string root) => Path.Combine(root, "title", "00010002", "48414341", "content", "title.tmd");
    private static string MiiChannelTicketIn(string root) => Path.Combine(root, "ticket", "00010002", "48414341.tik");

    /// The NAND holds the Mii Channel with its ticket (the core's ES refuses a title without one).
    public static bool MiiChannelInstalled => File.Exists(MiiChannelTmd) && File.Exists(MiiChannelTicket);

    /// The export the patched Dolphin core has when it boots an installed title from its title.tmd
    /// (cores/patches/dolphin-0009-texel-nand-title-boot.patch).
    public const string NandTitleExport = "texel_dolphin_boots_nand_titles";

    private static readonly object CoreCheckGate = new();
    private static (string path, DateTime written, bool boots)? _coreCheck;

    /// The Dolphin core in this copy (cores\dolphin_libretro.dll) boots installed NAND titles. The first read loads the
    /// core's DLL briefly to look for the export (call it off the UI thread); the answer is kept until the file changes.
    public static bool CoreBootsNandTitles
    {
        get
        {
            var dll = Path.Combine(AppPaths.Cores, "dolphin_libretro.dll");
            DateTime written;
            try { written = File.Exists(dll) ? File.GetLastWriteTimeUtc(dll) : DateTime.MinValue; }
            catch (Exception) { return false; }
            lock (CoreCheckGate)
            {
                if (_coreCheck is { } known && known.path == dll && known.written == written) return known.boots;
                var boots = written != DateTime.MinValue && CoreBootsNandTitlesIn(dll);
                _coreCheck = (dll, written, boots);
                return boots;
            }
        }
    }

    /// Whether the Dolphin core at `dll` has the NAND-title boot export.
    public static bool CoreBootsNandTitlesIn(string dll)
    {
        if (!File.Exists(dll) || !NativeLibrary.TryLoad(dll, out var library)) return false;
        try { return NativeLibrary.TryGetExport(library, NandTitleExport, out _); }
        finally { NativeLibrary.Free(library); }
    }

    /// The Mii Channel can be opened: it's installed and the core can boot it.
    public static bool CanOpenMiiChannel => MiiChannelInstalled && CoreBootsNandTitles;

    /// The Mii Channel's entry's fixed id (the iPhone's), so its preferences and play time stay with it.
    public static readonly Guid MiiChannelGameId = new("6B657374-7265-6C00-4D69-694368616E6E");

    /// A library-style entry that opens the Mii Channel: a Wii game whose file is the channel's title.tmd in the NAND,
    /// which EmulatorSession hands to Dolphin like any game file (the patched core boots it as the installed title).
    /// It isn't added to the library by this; check CanOpenMiiChannel before offering it.
    public static Game MiiChannelGame()
    {
        long size = 0;
        try { if (File.Exists(MiiChannelTmd)) size = new FileInfo(MiiChannelTmd).Length; }
        catch (Exception) { }
        return new Game { Id = MiiChannelGameId, Title = "Mii Channel", System = GameSystem.wii, Path = MiiChannelTmd, SizeBytes = size };
    }

    /// The file is an installed title's metadata inside Kestrel Lab's NAND (the Mii Channel's entry): not a file the
    /// player added, so it isn't hashed, moved, synced or deleted as a game file.
    public static bool IsNandTitle(string path)
    {
        if (!path.EndsWith(".tmd", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var root = Path.GetFullPath(Root).TrimEnd('\\') + "\\";
            return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    // MARK: Names

    /// Top-level NAND folders an import takes. Left out: tmp and import (in-progress work), wfs, boot2, and anything a
    /// Dolphin user folder keeps beside the NAND (fst.bin, sd.raw, certificates).
    public static readonly IReadOnlySet<string> ImportedFolders =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "title", "ticket", "shared1", "shared2", "sys", "meta" };

    /// Dolphin's escaping of NAND file names for the host file system (Common::EscapeFileName), so files land where the
    /// core looks for them. Works on the name's bytes; the result is read as UTF-8, as Dolphin's paths are.
    internal static string EscapedName(byte[] name)
    {
        if (name.Length > 0 && name.All(b => b == (byte)'.'))
            return string.Concat(Enumerable.Repeat("__2e__", name.Length));
        var doubled = new List<byte>(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            if (i + 1 < name.Length && name[i] == '_' && name[i + 1] == '_')
            {
                doubled.AddRange("__5f____5f__"u8.ToArray());
                i++;
            }
            else doubled.Add(name[i]);
        }
        var result = new List<byte>(doubled.Count);
        foreach (var b in doubled)
        {
            if (b <= 0x1F || b is 0x22 or 0x2A or 0x2F or 0x3A or 0x3C or 0x3E or 0x3F or 0x5C or 0x7C or 0x7F)
                result.AddRange(Encoding.ASCII.GetBytes($"__{b:x2}__"));
            else
                result.Add(b);
        }
        return Encoding.UTF8.GetString(result.ToArray());
    }

    /// A reason the import can't go on, worded for the player.
    internal sealed class Problem : Exception
    {
        public Problem(string message) : base(message) { }
    }

    // MARK: Import

    private static readonly SemaphoreSlim ImportGate = new(1, 1);

    /// Imports the player's own Wii system backup into Kestrel Lab's NAND: either the nand.bin of a BootMii backup with
    /// the keys.bin saved with it (picked together; a nand.bin with its keys at the end needs none), or one folder
    /// holding an already-extracted NAND (the folder with title, shared2 and sys, or a Dolphin user folder holding
    /// Wii or User\Wii). Runs in the background; never throws: what went wrong is in the result's Problems. No Wii or
    /// GameCube game should be running meanwhile (Dolphin keeps NAND files open).
    public static async Task<WiiNandImportResult> Import(IReadOnlyList<string> paths, WiiNandImportOptions? options = null,
        IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        try { await ImportGate.WaitAsync(cancel).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            return new WiiNandImportResult(false, 0, 0, 0, 0, null, Array.Empty<string>(), MiiChannelInstalled,
                new[] { "The import was stopped before it began." });
        }
        try
        {
            return await Task.Run(() => ImportInto(paths, options ?? new WiiNandImportOptions(), Root, ImportBackups, Scratch, progress, cancel),
                CancellationToken.None).ConfigureAwait(false);
        }
        finally { ImportGate.Release(); }
    }

    /// The import, with the NAND, backups and scratch folders given (the check uses folders of its own).
    internal static WiiNandImportResult ImportInto(IReadOnlyList<string> paths, WiiNandImportOptions options, string nandRoot,
        string backupsRoot, string scratch, IProgress<string>? progress, CancellationToken cancel)
    {
        var problems = new List<string>();
        var unpacked = false;
        try
        {
            if (paths.Count == 0) throw new Problem("Choose your Wii's NAND backup: the nand.bin and keys.bin from BootMii, or an extracted NAND folder.");
            string source;
            var folders = paths.Where(Directory.Exists).ToList();
            if (folders.Count > 0)
            {
                source = NandRootIn(folders[0]);
                if (SamePlace(source, nandRoot)) throw new Problem("That folder is Kestrel Lab's own Wii system storage. Choose the folder from your Wii's backup.");
            }
            else
            {
                var (nand, keys) = BootMii.Identify(paths);
                progress?.Report("Decrypting your Wii's backup…");
                if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true);
                Directory.CreateDirectory(scratch);
                unpacked = true;
                var (_, writeFailures) = BootMii.Extract(nand, keys, scratch, cancel);
                if (writeFailures > 0) problems.Add(writeFailures == 1 ? "1 file in the backup couldn't be unpacked."
                    : $"{writeFailures} files in the backup couldn't be unpacked.");
                source = scratch;
            }
            progress?.Report("Comparing with Kestrel Lab's Wii storage…");
            var plan = Plan.Make(source, movesFiles: unpacked, nandRoot, options);
            progress?.Report("Adding the files…");
            var result = plan.Apply(nandRoot, backupsRoot, cancel);
            if (result.failed > 0) problems.Add(result.failed == 1 ? "1 file couldn't be written into Kestrel Lab's Wii storage. Check that the drive has free space."
                : $"{result.failed} files couldn't be written into Kestrel Lab's Wii storage. Check that the drive has free space.");
            var hasMiiChannel = File.Exists(MiiChannelTmdIn(nandRoot)) && File.Exists(MiiChannelTicketIn(nandRoot));
            Log.Write($"wii nand import: {result.added} added, {result.replaced} replaced, {result.skipped} skipped, {result.failed} failed, mii channel {hasMiiChannel}");
            return new WiiNandImportResult(true, result.added, result.replaced, result.skipped, result.failed, result.backupFolder,
                plan.Conflicts.Where(c => !c.UseBackup).Select(c => c.Title).ToList(), hasMiiChannel, problems);
        }
        catch (Problem problem)
        {
            problems.Insert(0, problem.Message);
        }
        catch (OperationCanceledException)
        {
            problems.Insert(0, "The import was stopped. Files already added stay in Kestrel Lab.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write($"wii nand import: {error}");
            problems.Insert(0, (error as IOException)?.HResult == unchecked((int)0x80070070)
                ? "The drive Kestrel Lab keeps its data on is full. Free some space and import again."
                : "Kestrel Lab couldn't read or write the backup's files: " + error.Message);
        }
        finally
        {
            if (unpacked) try { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); } catch (Exception) { }
        }
        return new WiiNandImportResult(false, 0, 0, 0, 0, null, Array.Empty<string>(),
            File.Exists(MiiChannelTmdIn(nandRoot)) && File.Exists(MiiChannelTicketIn(nandRoot)), problems);
    }

    private static bool SamePlace(string a, string b)
    {
        try { return Path.GetFullPath(a).TrimEnd('\\').Equals(Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }

    /// Finds the NAND inside the picked folder: the folder itself, or a Dolphin user folder's Wii or User\Wii.
    internal static string NandRootIn(string folder)
    {
        foreach (var candidate in new[] { folder, Path.Combine(folder, "Wii"), Path.Combine(folder, "User", "Wii") })
            if (Directory.Exists(Path.Combine(candidate, "title"))) return candidate;
        throw new Problem("This folder isn't a Wii NAND. Choose the folder that holds title, shared2 and sys (in Dolphin, the Wii folder inside its user folder).");
    }

    // MARK: BootMii backups

    /// The bytes of a NAND image, read at plain offsets of the raw file (with its ECC spare data, if any).
    internal interface IImage
    {
        long Length { get; }
        void Read(long offset, Span<byte> into);
    }

    private sealed class FileImage : IImage, IDisposable
    {
        private readonly SafeFileHandle _handle;
        public FileImage(string path)
        {
            _handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            Length = RandomAccess.GetLength(_handle);
        }
        public long Length { get; }
        public void Read(long offset, Span<byte> into)
        {
            while (into.Length > 0)
            {
                var read = RandomAccess.Read(_handle, into, offset);
                if (read <= 0) throw new Problem("The nand.bin ended early. Copy it from the SD card again.");
                into = into[read..];
                offset += read;
            }
        }
        public void Dispose() => _handle.Dispose();
    }

    /// Decrypts a BootMii NAND backup (nand.bin, with or without its ECC data) into a folder, as Dolphin's NANDImporter
    /// does: the newest SFFS superblock gives the file table and cluster chains, and each 16 KiB cluster is AES-128-CBC
    /// encrypted with the console's NAND key (keys.bin offset 0x158, zero IV).
    internal static class BootMii
    {
        public const long PlainSize = 0x2000_0000, EccSize = 0x2100_0000;
        public const int KeysSize = 0x400;
        private const int PageSize = 0x800, PageWithSpare = 0x840, ClusterSize = 0x4000, ClusterCount = 0x8000;
        private const long SuperblockStart = 0x1FC0_0000;
        private const int SuperblockSize = 0x40000, FatOffset = 0x0C, FstOffset = 0x1000C, FstEntryCount = 0x17FF, NandKeyOffset = 0x158;

        /// Tells nand.bin from keys.bin among the picked files by their sizes.
        public static (string nand, string? keys) Identify(IReadOnlyList<string> paths)
        {
            static long Size(string path) { try { return new FileInfo(path).Length; } catch (Exception) { return -1; } }
            var nand = paths.FirstOrDefault(p => Size(p) is PlainSize or EccSize or PlainSize + KeysSize or EccSize + KeysSize)
                ?? throw new Problem("Choose the nand.bin from a BootMii backup (about 528 MB) and the keys.bin saved with it.");
            var keys = paths.FirstOrDefault(p => p != nand && Size(p) == KeysSize);
            return (nand, keys);
        }

        /// Writes every file of the backup's NAND (only ImportedFolders at the top) into `destination`. Returns the
        /// files written and those that couldn't be.
        public static (int written, int failed) Extract(string nandPath, string? keysPath, string destination, CancellationToken cancel)
        {
            using var image = new FileImage(nandPath);
            var keys = keysPath != null ? File.ReadAllBytes(keysPath) : null;
            return Extract(image, keys, destination, cancel);
        }

        public static (int written, int failed) Extract(IImage image, byte[]? keysFile, string destination, CancellationToken cancel)
        {
            bool hasEcc;
            var keys = keysFile;
            switch (image.Length)
            {
                case PlainSize: hasEcc = false; break;
                case EccSize: hasEcc = true; break;
                case PlainSize + KeysSize:
                    hasEcc = false;
                    if (keys == null) { keys = new byte[KeysSize]; image.Read(PlainSize, keys); }
                    break;
                case EccSize + KeysSize:
                    hasEcc = true;
                    if (keys == null) { keys = new byte[KeysSize]; image.Read(EccSize, keys); }
                    break;
                default:
                    throw new Problem("This file isn't a BootMii nand.bin: its size doesn't match a Wii NAND backup.");
            }
            if (keys == null) throw new Problem("This nand.bin has no keys inside it. Choose it together with the keys.bin BootMii saved from the same Wii.");
            if (keys.Length != KeysSize) throw new Problem("This keys.bin isn't a BootMii keys file (it should be 1 KB).");
            var key = keys.AsSpan(NandKeyOffset, 16).ToArray();

            // Copies bytes from a position of the NAND without ECC data.
            void Read(long offset, Span<byte> into)
            {
                if (!hasEcc) { image.Read(offset, into); return; }
                var done = 0;
                while (done < into.Length)
                {
                    var position = offset + done;
                    var page = position / PageSize;
                    var within = (int)(position % PageSize);
                    var length = Math.Min(PageSize - within, into.Length - done);
                    image.Read(page * PageWithSpare + within, into.Slice(done, length));
                    done += length;
                }
            }

            // The newest superblock.
            (long offset, uint version)? best = null;
            Span<byte> head = stackalloc byte[8];
            for (var offset = SuperblockStart; offset < PlainSize; offset += SuperblockSize)
            {
                Read(offset, head);
                if (head[0] != 'S' || head[1] != 'F' || head[2] != 'F' || head[3] != 'S') continue;
                var version = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
                if (best == null || version > best.Value.version) best = (offset, version);
            }
            if (best is not { } superblock)
                throw new Problem("No Wii file system was found in this nand.bin. Make a new backup with BootMii and try again.");
            var block = new byte[SuperblockSize];
            Read(superblock.offset, block);
            int U16(int at) => block[at] << 8 | block[at + 1];
            int NextCluster(int current) => U16(FatOffset + current * 2);
            (byte[] name, int mode, int sub, int sib, long size) Entry(int index)
            {
                var at = FstOffset + index * 0x20;
                var name = block.AsSpan(at, 12);
                var end = name.IndexOf((byte)0);
                return (name[..(end < 0 ? 12 : end)].ToArray(), block[at + 12], U16(at + 14), U16(at + 16),
                    BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(at + 18, 4)));
            }

            using var aes = Aes.Create();
            aes.Key = key;
            var iv = new byte[16];
            var cluster = new byte[ClusterSize];
            var plain = new byte[ClusterSize];
            var checkedKeys = false;
            int written = 0, failed = 0;

            void DecryptCluster(int index)
            {
                Read((long)index * ClusterSize, cluster);
                if (aes.DecryptCbc(cluster, iv, plain, PaddingMode.None) != ClusterSize)
                    throw new Problem("A part of the nand.bin couldn't be decrypted.");
            }

            void WriteFile(string name, int first, long size, string path)
            {
                FileStream? output = null;
                try
                {
                    try { output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                    {
                        if (error.HResult == unchecked((int)0x80070070)) throw;
                        Log.Write($"wii nand import: couldn't create {path}: {error.Message}");
                        failed++;
                        return;
                    }
                    var remaining = size;
                    var index = first;
                    var steps = 0;
                    while (remaining > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (index >= ClusterCount || steps >= ClusterCount)
                            throw new Problem("This nand.bin is damaged (a file runs past the end of the file system).");
                        DecryptCluster(index);
                        // The keys belong to this Wii: every installed title's metadata starts with its signature type (RSA-2048).
                        if (!checkedKeys && name == "title.tmd")
                        {
                            if (plain[0] != 0 || plain[1] != 1 || plain[2] != 0 || plain[3] != 1)
                                throw new Problem("These keys don't belong to this nand.bin. Choose the keys.bin BootMii saved together with it, from the same Wii.");
                            checkedKeys = true;
                        }
                        var length = (int)Math.Min(remaining, ClusterSize);
                        output.Write(plain, 0, length);
                        remaining -= length;
                        index = NextCluster(index);
                        steps++;
                    }
                    written++;
                }
                finally { output?.Dispose(); }
            }

            // The file table, from the root ("/", entry 0), without recursion. Each entry is visited once at most.
            var root = Entry(0);
            if ((root.mode & 3) != 2) throw new Problem("This nand.bin's file system is damaged.");
            var visited = new HashSet<int> { 0 };
            var pending = new Stack<(int first, string folder, int depth)>();
            pending.Push((root.sub, destination, 1));
            while (pending.Count > 0)
            {
                var (first, folder, depth) = pending.Pop();
                var index = first;
                while (index != 0xFFFF)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (index >= FstEntryCount || !visited.Add(index)) throw new Problem("This nand.bin's file system is damaged.");
                    var item = Entry(index);
                    index = item.sib;
                    if (item.name.Length == 0) continue;
                    var plainName = Encoding.UTF8.GetString(item.name);
                    if (depth == 1 && !ImportedFolders.Contains(plainName)) continue;
                    var path = Path.Combine(folder, EscapedName(item.name));
                    switch (item.mode & 3)
                    {
                        case 1:
                            WriteFile(plainName, item.sub, item.size, path);
                            break;
                        case 2:
                            Directory.CreateDirectory(path);
                            pending.Push((item.sub, path, depth + 1));
                            break;
                    }
                }
            }
            if (!checkedKeys) throw new Problem("This nand.bin holds no installed titles. Make a new backup with BootMii and try again.");
            return (written, failed);
        }
    }

    // MARK: Merging into Kestrel Lab's NAND

    /// What an import changes. Files Kestrel Lab doesn't have yet are simply added; anything it has that differs is a
    /// conflict the options decide. Nothing is overwritten unless they say so, and Kestrel Lab's copy of anything
    /// replaced is kept in the backups folder.
    internal sealed class Plan
    {
        public enum Kind { Save, Miis, System }

        public sealed record Conflict(string Id, Kind Kind, string Title, IReadOnlyList<string> Files, bool UseBackup);

        private static readonly HashSet<string> SaveTypes = new(StringComparer.OrdinalIgnoreCase) { "00010000", "00010001", "00010004", "00010005" };
        private const string MiiFile = "shared2/menu/FaceLib/RFL_DB.dat";

        public required string Source { get; init; }
        public required bool MovesFiles { get; init; }
        public required List<string> NewFiles { get; init; }
        public required List<Conflict> Conflicts { get; init; }
        /// Files left alone: the same as Kestrel Lab's, or sys/uid.sys.
        public required int Unchanged { get; init; }

        /// Every file below `folder`, as '/'-separated paths relative to it.
        private static List<string> Files(string folder, IReadOnlySet<string>? topLevel = null)
        {
            var result = new List<string>();
            if (!Directory.Exists(folder)) return result;
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                var top = relative.Split('/')[0];
                if (topLevel != null && (!relative.Contains('/') || !topLevel.Contains(top))) continue;
                result.Add(relative);
            }
            return result;
        }

        private static string Native(string relative) => relative.Replace('/', Path.DirectorySeparatorChar);

        public static bool Same(string a, string b)
        {
            var infoA = new FileInfo(a);
            var infoB = new FileInfo(b);
            if (!infoA.Exists || !infoB.Exists || infoA.Length != infoB.Length) return false;
            using var streamA = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
            using var streamB = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
            var bufferA = new byte[1 << 16];
            var bufferB = new byte[1 << 16];
            while (true)
            {
                var readA = streamA.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
                var readB = streamB.ReadAtLeast(bufferB, bufferB.Length, throwOnEndOfStream: false);
                if (readA != readB || !bufferA.AsSpan(0, readA).SequenceEqual(bufferB.AsSpan(0, readB))) return false;
                if (readA == 0) return true;
            }
        }

        /// The four-letter game code in a save's title id (52535045 is RSPE), when it is one.
        private static string? GameCode(string hex)
        {
            if (hex.Length != 8 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value)) return null;
            var bytes = new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };
            return bytes.All(b => b is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A) ? Encoding.ASCII.GetString(bytes) : null;
        }

        /// Compares the source NAND with Kestrel Lab's.
        public static Plan Make(string source, bool movesFiles, string destination, WiiNandImportOptions options)
        {
            var newFiles = new List<string>();
            var conflicts = new List<Conflict>();
            var systemFiles = new List<string>();
            var saves = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var others = new List<string>();
            var unchanged = 0;

            foreach (var file in Files(source, ImportedFolders))
            {
                var parts = file.Split('/');
                if (parts.Length >= 5 && parts[0].Equals("title", StringComparison.OrdinalIgnoreCase) && SaveTypes.Contains(parts[1])
                    && parts[3].Equals("data", StringComparison.OrdinalIgnoreCase))
                {
                    var folder = string.Join('/', parts[..4]);
                    if (!saves.TryGetValue(folder, out var list)) saves[folder] = list = new List<string>();
                    list.Add(file);
                }
                else others.Add(file);
            }

            // A game's save is one unit: it is taken whole or left whole, never mixed.
            foreach (var (folder, sourceFiles) in saves)
            {
                var existing = Files(Path.Combine(destination, Native(folder)));
                if (existing.Count == 0)
                {
                    newFiles.AddRange(sourceFiles);
                    continue;
                }
                var prefix = folder + "/";
                var theirs = new HashSet<string>(sourceFiles.Select(f => f[prefix.Length..]), StringComparer.OrdinalIgnoreCase);
                var identical = theirs.SetEquals(existing) && theirs.All(f =>
                    Same(Path.Combine(source, Native(prefix + f)), Path.Combine(destination, Native(prefix + f))));
                if (identical)
                {
                    unchanged += sourceFiles.Count;
                    continue;
                }
                var id = folder.Split('/')[2];
                var title = GameCode(id) is string code ? $"Save for {code}" : $"Save for title {id}";
                conflicts.Add(new Conflict(folder, Kind.Save, title, sourceFiles, options.ReplaceSaves));
            }

            foreach (var file in others.OrderBy(f => f, StringComparer.Ordinal))
            {
                var target = Path.Combine(destination, Native(file));
                if (!File.Exists(target))
                {
                    newFiles.Add(file);
                    continue;
                }
                // The core's record of which title owns which user id: its saves' permissions depend on it. Kestrel Lab's stays.
                if (file.Equals("sys/uid.sys", StringComparison.OrdinalIgnoreCase) || Same(Path.Combine(source, Native(file)), target))
                {
                    unchanged++;
                    continue;
                }
                if (file.Equals(MiiFile, StringComparison.OrdinalIgnoreCase))
                    conflicts.Add(new Conflict(file, Kind.Miis, "Mii characters", new[] { file }, options.ReplaceMiis));
                else
                    systemFiles.Add(file);
            }
            if (systemFiles.Count > 0)
                conflicts.Add(new Conflict("system", Kind.System, $"Console system files ({systemFiles.Count})", systemFiles, options.ReplaceSystemFiles));
            return new Plan { Source = source, MovesFiles = movesFiles, NewFiles = newFiles, Conflicts = conflicts, Unchanged = unchanged };
        }

        /// Adds the new files and the conflicts the options take from the backup. Kestrel Lab's copy of anything
        /// replaced moves to a dated folder in `backupsRoot` first.
        public (int added, int replaced, int skipped, int failed, string? backupFolder) Apply(string destination, string backupsRoot, CancellationToken cancel)
        {
            int added = 0, replaced = 0, skipped = Unchanged, failed = 0;
            string? backupFolder = null;
            var backups = Path.Combine(backupsRoot, DateTime.Now.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture));

            bool Place(string file)
            {
                var from = Path.Combine(Source, Native(file));
                var to = Path.Combine(destination, Native(file));
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    if (MovesFiles) File.Move(from, to, overwrite: true);
                    else File.Copy(from, to, overwrite: true);
                    return true;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    if (error.HResult == unchecked((int)0x80070070)) throw;
                    Log.Write($"wii nand import: couldn't place {file}: {error.Message}");
                    return false;
                }
            }
            bool SetAside(string relative)
            {
                var from = Path.Combine(destination, Native(relative));
                var to = Path.Combine(backups, Native(relative));
                try
                {
                    if (Directory.Exists(from))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        if (Directory.Exists(to)) Directory.Delete(to, recursive: true);
                        Directory.Move(from, to);
                    }
                    else if (File.Exists(from))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        File.Move(from, to, overwrite: true);
                    }
                    else return true;
                    backupFolder = backups;
                    return true;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Log.Write($"wii nand import: couldn't set aside {relative}: {error.Message}");
                    return false;
                }
            }

            Directory.CreateDirectory(destination);
            foreach (var file in NewFiles)
            {
                cancel.ThrowIfCancellationRequested();
                if (Place(file)) added++; else failed++;
            }
            foreach (var conflict in Conflicts)
            {
                cancel.ThrowIfCancellationRequested();
                if (!conflict.UseBackup)
                {
                    skipped += conflict.Files.Count;
                    continue;
                }
                // A save is replaced whole: Kestrel Lab's folder is set aside, then the backup's goes in.
                var asideOk = conflict.Kind == Kind.Save ? SetAside(conflict.Id) : conflict.Files.All(SetAside);
                if (!asideOk)
                {
                    failed += conflict.Files.Count;
                    continue;
                }
                foreach (var file in conflict.Files)
                    if (Place(file)) replaced++; else failed++;
            }
            return (added, replaced, skipped, failed, backupFolder);
        }
    }
}
