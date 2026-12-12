using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// 3DS updates and DLC (.cia files whose title ID is an update's, 0004000E, or DLC's, 0004008C), installed into the 3DS
/// core's virtual SD card, where it finds them when the game starts, as on a 3DS (the iPhone's N3DSPackage). The core
/// does the installing itself (texel_azahar_install_cia, patch azahar-0007: Azahar's own Install CIA), into its user
/// folder, Saves\Azahar. An encrypted package is decrypted first with the player's aes_keys.txt into a temporary copy
/// in the data folder; the player's file is only read. Not while a 3DS game is running (the core is busy then).
public static unsafe class N3dsContent
{
    public sealed record Result(int Installed, List<string> Titles, List<string> Problems);

    private const ulong GameHigh = 0x00040000, DemoHigh = 0x00040002, UpdateHigh = 0x0004000E, DlcHigh = 0x0004008C;
    private const string Core = "azahar_libretro";
    private static readonly object Gate = new();

    /// The core's user folder (its virtual SD card and NAND): <save folder>\Azahar, as the core makes it.
    public static string UserFolder => Path.Combine(AppPaths.Saves, "Azahar");

    /// A .cia that is a game's update or DLC (not a game to list).
    public static bool IsAddOn(string path) =>
        path.EndsWith(".cia", StringComparison.OrdinalIgnoreCase) && CiaTitleId(path) is ulong id && id >> 32 is UpdateHigh or DlcHigh;

    /// The game an update or DLC .cia is for (its title ID), or null.
    public static ulong? GameOf(string path) =>
        CiaTitleId(path) is ulong id && id >> 32 is UpdateHigh or DlcHigh ? GameHigh << 32 | (id & 0xFFFFFFFF) : null;

    /// The title ID in a .cia's TMD, read from the file (no keys needed): the header gives the sections' sizes, each
    /// starting on a 0x40 boundary; the TMD's own header follows its signature.
    public static ulong? CiaTitleId(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var head = new byte[0x20];
            if (file.Read(head, 0, head.Length) != head.Length) return null;
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(head);
            var certSize = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
            var ticketSize = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(12));
            var tmdSize = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(16));
            if (headerSize != 0x2020 || tmdSize < 0x208 || certSize > 1 << 20 || ticketSize > 1 << 20) return null;
            static long Align(long value) => (value + 0x3F) & ~0x3FL;
            var tmdAt = Align(Align(Align(headerSize) + certSize) + ticketSize);
            var tmd = new byte[0x260];
            file.Position = tmdAt;
            if (file.Read(tmd, 0, tmd.Length) < 0x208) return null;
            var body = BinaryPrimitives.ReadUInt32BigEndian(tmd) switch
            {
                0x10003 => 0x240, // RSA-4096
                0x10004 => 0x140, // RSA-2048
                0x10005 => 0x80,  // ECDSA
                _ => -1,
            };
            if (body < 0 || body + 0x54 > tmd.Length) return null;
            return BinaryPrimitives.ReadUInt64BigEndian(tmd.AsSpan(body + 0x4C));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Installs each .cia: the number installed, their names, and what went wrong, as sentences for the player.
    public static Result Install(IEnumerable<string> paths)
    {
        var installed = 0;
        var titles = new List<string>();
        var problems = new List<string>();
        lock (Gate)
        {
            foreach (var path in paths)
            {
                var name = Path.GetFileName(path);
                try
                {
                    if (LibretroCore.IsRunning(Core))
                    {
                        problems.Add("Close the 3DS game first, then add its updates and DLC again.");
                        break;
                    }
                    if (InstallOne(path) is string problem) problems.Add(problem);
                    else
                    {
                        installed++;
                        titles.Add(Path.GetFileNameWithoutExtension(path));
                    }
                }
                catch (Exception error)
                {
                    Log.Write($"3ds content: {name}: {error}");
                    problems.Add($"{name} couldn't be installed: {error.Message}");
                }
            }
        }
        return new Result(installed, titles, problems);
    }

    /// Installs one package; null when it worked, otherwise why not.
    private static string? InstallOne(string path)
    {
        var name = Path.GetFileName(path);
        if (!File.Exists(path)) return $"{name} isn't there any more.";
        if (CiaTitleId(path) is not ulong id) return $"{name} isn't a 3DS .cia file Kestrel Lab can read. It may be damaged.";
        switch (id >> 32)
        {
            case UpdateHigh or DlcHigh: break;
            case GameHigh or DemoHigh: return $"{name} is a 3DS game, not an update or DLC. Add it as a game.";
            default: return $"{name} isn't an update or DLC for a 3DS game (a system title or theme), so it can't be used.";
        }
        var dll = Path.Combine(AppPaths.Cores, Core + ".dll");
        if (!File.Exists(dll)) return "This copy of Kestrel Lab has no 3DS core to install updates and DLC with.";
        var encrypted = N3dsDecryption.IsEncrypted(path) == true;
        var size = new FileInfo(path).Length;
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(AppPaths.Saves))!);
        var needed = size * (encrypted ? 2 : 1) + (64L << 20);
        if (drive.AvailableFreeSpace < needed)
            return $"There isn't enough free space to install {name}. It needs about {needed / 1e9:0.0} GB free on {drive.Name}.";
        var source = path;
        string? temporary = null;
        try
        {
            if (encrypted)
            {
                if (!File.Exists(N3dsDecryption.KeysFile))
                    return $"{name} is encrypted. Add your aes_keys.txt in Settings › System files › Nintendo 3DS, then add it again.";
                temporary = Path.Combine(AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "3DS")), "install-" + Guid.NewGuid().ToString("N") + ".cia");
                try { N3dsDecryption.DecryptCia(path, temporary); }
                catch (N3dsDecryption.Failure failure)
                {
                    Log.Write($"3ds content: decrypting {name}: {failure.Status} {failure.Detail}");
                    return failure.Status switch
                    {
                        N3dsDecryption.MissingKey or N3dsDecryption.KeysFileError =>
                            $"{name} couldn't be decrypted: your aes_keys.txt is missing a key it needs. Add the complete file in Settings › System files › Nintendo 3DS.",
                        N3dsDecryption.NeedsSeed => $"{name} also needs its game's seed. Add it in Settings › System files › Nintendo 3DS.",
                        N3dsDecryption.NoSpace => $"There isn't enough free space to decrypt {name}.",
                        _ => $"{name} couldn't be decrypted. It may be damaged.",
                    };
                }
                source = temporary;
            }
            var status = CoreInstall(dll, source);
            Log.Write($"3ds content: {name} ({id:X16}) installed with status {status}");
            return status switch
            {
                0 => null,
                5 => $"{name} is still encrypted. Check that your aes_keys.txt is complete.",
                4 => $"{name} is damaged or isn't a 3DS update or DLC.",
                1 or 2 => $"{name} couldn't be read.",
                _ => $"{name} couldn't be installed (error {status}).",
            };
        }
        finally
        {
            if (temporary != null) try { File.Delete(temporary); } catch (IOException) { }
        }
    }

    /// The core's own installer, with the core loaded on its own just for it (no game running).
    private static int CoreInstall(string dll, string cia)
    {
        if (!NativeLibrary.TryLoad(dll, out var library)) throw new IOException("the 3DS core couldn't be loaded");
        try
        {
            if (!NativeLibrary.TryGetExport(library, "texel_azahar_install_cia", out var export))
                throw new IOException("this copy's 3DS core can't install packages");
            var install = (delegate* unmanaged<byte*, byte*, IntPtr, IntPtr, int>)export;
            var dir = Encoding.UTF8.GetBytes(AppPaths.Ensure(UserFolder).Replace('\\', '/') + "/\0");
            var file = Encoding.UTF8.GetBytes(Path.GetFullPath(cia).Replace('\\', '/') + "\0");
            fixed (byte* d = dir) fixed (byte* f = file) return install(d, f, IntPtr.Zero, IntPtr.Zero);
        }
        finally { NativeLibrary.Free(library); }
    }

    /// `--n3ds-content-check <report>`: made-up .cia files are told apart by their title IDs (update, DLC, game, system
    /// title), an update isn't listed as a game, and the core's installer turns down a damaged one without writing.
    public static int SelfCheck(string report)
    {
        var lines = new List<string>();
        var ok = true;
        void Check(bool good, string what) { ok &= good; lines.Add((good ? "ok    " : "FAIL  ") + what); }
        var folder = Path.Combine(AppPaths.Root, "Cache", "n3ds-content-check");
        Directory.CreateDirectory(folder);
        try
        {
            string Cia(string fileName, ulong titleId)
            {
                // Header (0x2020), an empty certificate chain and ticket, then a TMD (RSA-2048) holding the title ID.
                var bytes = new byte[0x2040 + 0x208 + 0x40];
                BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0x2020);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 0x208);
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x2040), 0x10004);
                BinaryPrimitives.WriteUInt64BigEndian(bytes.AsSpan(0x2040 + 0x140 + 0x4C), titleId);
                var path = Path.Combine(folder, fileName);
                File.WriteAllBytes(path, bytes);
                return path;
            }
            var update = Cia("update.cia", 0x0004000E00055D00);
            var dlc = Cia("dlc.cia", 0x0004008C00055D00);
            var game = Cia("game.cia", 0x0004000000055D00);
            var system = Cia("system.cia", 0x0004013000001502);
            Check(IsAddOn(update) && GameOf(update) == 0x0004000000055D00, "an update's title ID is read, and its game's");
            Check(IsAddOn(dlc) && GameOf(dlc) == 0x0004000000055D00, "DLC is an add-on for its game");
            Check(!IsAddOn(game) && !IsAddOn(system), "a game and a system title aren't add-ons");
            Check(RomIdentifier.Classify(update) == null && RomIdentifier.Classify(game) == GameSystem.n3ds, "an update isn't listed as a game; a game .cia is");
            var refused = Install(new[] { game, system });
            Check(refused.Installed == 0 && refused.Problems.Count == 2 && refused.Problems[0].Contains("not an update"), "a game or system title isn't installed: " + string.Join(" / ", refused.Problems));
            var sdmc = Path.Combine(UserFolder, "sdmc");
            var before = Directory.Exists(sdmc) ? Directory.GetFiles(sdmc, "*", SearchOption.AllDirectories).Length : 0;
            var damaged = Install(new[] { update });
            Check(damaged.Installed == 0 && damaged.Problems.Count == 1, "the core's installer turns down a damaged update: " + string.Join(" / ", damaged.Problems));
            var after = Directory.Exists(sdmc) ? Directory.GetFiles(sdmc, "*", SearchOption.AllDirectories).Length : 0;
            Check(after == before, $"nothing is left on the virtual SD card ({before} files before, {after} after)");
        }
        catch (Exception error) { Check(false, "threw " + error); }
        finally { try { Directory.Delete(folder, recursive: true); } catch (IOException) { } }
        lines.Add(ok ? "PASS" : "FAIL");
        File.WriteAllLines(report, lines);
        return ok ? 0 : 1;
    }
}
