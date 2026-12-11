using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// PS Vita packages (.pkg) and the licences that unlock them, added like any game file. The player brings both: the
/// licence as the work.bin (or a .rif named after its content ID) from their own console, or as a zRIF, the text form
/// of the same licence (typed, or in a .zrif / .txt / .tsv file: one zRIF, "TITLEID zRIF" lines, or rows of a table
/// the player made). Nothing is downloaded and nothing connects to Sony.
///
/// A package is installed by Vita3K's own installer without a window (`Vita3K.exe --pkg <file> --zrif <zRIF>`, which
/// installs and quits), into Vita3K's drive in Kestrel Lab's data folder (KESTREL_VITA3K_DATA, as when a game is
/// played): a game goes to ux0/app/<title ID> and joins the library by its eboot.bin there; an update is merged into
/// its game (ux0/patch, then ux0/app); DLC goes to ux0/addcont/<title ID>/<DLC ID>; a theme to ux0/theme/<content ID>.
/// Licences are written where Vita3K's own installer copies them, ux0/license/<title ID>/<content ID>.rif.
public static partial class VitaPackages
{
    private static string Ux0 => Path.Combine(ExternalEmulator.Vita3K.DataFolder, "fs", "ux0");

    /// What a package holds, from its content type (and an app's category: "gp" is an update).
    public enum Kind { Game, Update, Dlc, Theme, Other }

    /// A package's header and param.sfo: what it is, its content ID (UP0000-PCSE00000_00-...), title ID and name.
    public sealed record PackageInfo(Kind Kind, uint ContentType, string ContentId, string TitleId, string? Category, string? Title, string? SfoContentId, string? AppVersion);

    /// A licence: its content ID, the zRIF given to Vita3K, the 512-byte .rif it stands for, and where it came from.
    public sealed record Licence(string ContentId, string Zrif, byte[] Rif, string Source)
    {
        public string TitleId => ContentId.Substring(7, 9);
    }

    /// What an install did: the eboot.bin of each game installed (for the library), how many updates, DLC and themes went
    /// in for their games, how many licences were written, and why a file couldn't be installed.
    public sealed record Result(List<string> Games, int AddOns, int Licences, List<string> Problems);

    // MARK: Telling files apart

    /// A PSP or PS Vita package: "\x7FPKG" with package type 2 (1 is a PS3 package, which Ps3Packages takes). A PSP or
    /// PlayStation Mobile package is one too; Install says Vita3K can't take it.
    public static bool IsPackage(string path)
    {
        if (!Path.GetExtension(path).Equals(".pkg", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[8];
            return file.Read(header, 0, 8) == 8 && header[0] == 0x7F && header[1] == 'P' && header[2] == 'K' && header[3] == 'G'
                && header[6] == 0 && header[7] == 2;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// A licence: a work.bin or .rif (512 bytes with a content ID), or a small text file (.zrif, .txt, .tsv) with at least
    /// one zRIF in it.
    public static bool IsLicence(string path)
    {
        try
        {
            if (IsRifFile(path)) return ReadRif(File.ReadAllBytes(path)) != null;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".zrif" or ".txt" or ".tsv")) return false;
            var info = new FileInfo(path);
            return info.Exists && info.Length <= MaxText && ParseZrifText(File.ReadAllText(path), path).Count > 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool Handles(string path) => IsPackage(path) || IsLicence(path);

    private const long MaxText = 16 << 20;

    private static bool IsRifFile(string path) =>
        (Path.GetExtension(path).Equals(".rif", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Equals("work.bin", StringComparison.OrdinalIgnoreCase))
        && new FileInfo(path) is { Exists: true, Length: 512 };

    // MARK: Installing

    /// Installs the packages one at a time (Vita3K takes one per run) with the licence for each, and writes the licences
    /// given. `zrif` is one the player typed, used like a licence file added alongside. Blocks, so call it off the
    /// window's thread: a large package takes minutes.
    public static Result Install(IEnumerable<string> files, string? zrif = null)
    {
        var plan = Plan(files.ToList(), zrif);
        var games = new List<string>();
        var problems = plan.Problems;
        var addOns = 0;
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var licence in plan.Keep) TryWrite(licence, written, problems);
        foreach (var (package, info, licence) in plan.Ready)
        {
            if (!ExternalEmulator.Vita3K.Available) { problems.Add(ExternalEmulator.Vita3K.NotReady() ?? "Vita3K is missing"); break; }
            var name = Path.GetFileName(package);
            var start = DateTime.UtcNow;
            InstallOne(package, licence.Zrif);
            if (!Installed(info, start))
            {
                problems.Add($"Vita3K couldn't install {name}" + (LastVita3KError() is string why ? $" ({why})" : ""));
                continue;
            }
            // Vita3K writes the licence for a game or update itself; DLC and themes get theirs written here.
            TryWrite(licence, written, problems);
            if (info.Kind == Kind.Game) games.Add(Path.Combine(Ux0, "app", info.TitleId, "eboot.bin"));
            else addOns++;
        }
        return new Result(games, addOns, written.Count, problems);
    }

    /// Which package goes with which licence, and the licences to keep whether or not a package uses them: licence files
    /// (work.bin, .rif), a typed zRIF, and a text file holding a single zRIF. Rows of a larger table are used only for
    /// the packages added with it. Runs nothing.
    internal sealed record Planning(List<(string Package, PackageInfo Info, Licence Licence)> Ready, List<Licence> Keep, List<string> Problems);

    internal static Planning Plan(IReadOnlyList<string> files, string? zrif)
    {
        var problems = new List<string>();
        var keep = new List<Licence>();
        var known = new List<Licence>();
        foreach (var file in files.Where(file => !IsPackage(file)))
        {
            try
            {
                if (IsRifFile(file))
                {
                    var rif = File.ReadAllBytes(file);
                    if (ReadRif(rif) is string contentId)
                    {
                        var licence = new Licence(contentId, RifToZrif(rif), rif, Path.GetFileName(file));
                        keep.Add(licence);
                        known.Add(licence);
                    }
                    else problems.Add($"{Path.GetFileName(file)} isn't a PS Vita licence");
                    continue;
                }
                if (Path.GetExtension(file).ToLowerInvariant() is not (".zrif" or ".txt" or ".tsv") || new FileInfo(file).Length > MaxText) continue;
                var found = ParseZrifText(File.ReadAllText(file), Path.GetFileName(file));
                if (found.Count == 0) { problems.Add($"{Path.GetFileName(file)} has no zRIF in it"); continue; }
                if (found.Count == 1) keep.Add(found[0]);
                known.AddRange(found);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                problems.Add($"couldn't read {Path.GetFileName(file)}: {error.Message}");
            }
        }
        if (!string.IsNullOrWhiteSpace(zrif))
        {
            if (FromZrif(zrif.Trim(), "the zRIF typed") is Licence typed) { keep.Add(typed); known.Add(typed); }
            else problems.Add("the zRIF typed isn't a valid PS Vita licence");
        }
        var ready = new List<(string, PackageInfo, Licence)>();
        foreach (var package in files.Where(IsPackage))
        {
            var name = Path.GetFileName(package);
            var info = ReadPackage(package);
            if (info == null) { problems.Add($"{name} isn't a PS Vita package that can be read"); continue; }
            if (info.Kind == Kind.Other)
            {
                problems.Add($"{name} is a {(info.ContentType is 0x18 or 0x1D ? "PlayStation Mobile" : "PSP")} package: Vita3K installs PS Vita games, updates, DLC and themes");
                continue;
            }
            var licence = LicenceFor(info, known);
            if (licence == null)
            {
                problems.Add($"{name} needs its licence: add the work.bin (or .rif) for {info.ContentId} with it, or its zRIF");
                continue;
            }
            ready.Add((package, info, licence));
        }
        return new Planning(ready, keep, problems);
    }

    /// The licence for a package: one with its content ID; for an update, one for its game (same title ID); else one
    /// already in Vita3K's licence folder, as Vita3K's own installer looks for.
    internal static Licence? LicenceFor(PackageInfo info, IReadOnlyList<Licence> known)
    {
        var exact = known.FirstOrDefault(l => l.ContentId == info.ContentId);
        if (exact != null) return exact;
        if (info.Kind == Kind.Update && known.FirstOrDefault(l => l.TitleId == info.TitleId) is Licence game) return game;
        try
        {
            var folder = Path.Combine(Ux0, "license", info.ContentId.Substring(7, 9));
            if (!Directory.Exists(folder)) return null;
            var file = Path.Combine(folder, info.ContentId + ".rif");
            if (!File.Exists(file) && info.Kind == Kind.Update) file = Directory.EnumerateFiles(folder, "*.rif").FirstOrDefault() ?? file;
            if (!File.Exists(file)) return null;
            var rif = File.ReadAllBytes(file);
            return ReadRif(rif) is string contentId ? new Licence(contentId, RifToZrif(rif), rif, Path.GetFileName(file)) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private static void TryWrite(Licence licence, HashSet<string> written, List<string> problems)
    {
        if (written.Contains(licence.ContentId)) return;
        try
        {
            var folder = Path.Combine(Ux0, "license", licence.TitleId);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, licence.ContentId + ".rif"), licence.Rif);
            written.Add(licence.ContentId);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            problems.Add($"couldn't write the licence from {licence.Source}: {error.Message}");
        }
    }

    /// Runs Vita3K's installer on one package. Its exit code is 0 either way; Installed reads what it left.
    private static void InstallOne(string package, string zrif)
    {
        var vita3k = ExternalEmulator.Vita3K;
        var info = new ProcessStartInfo(vita3k.ExePath) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(vita3k.ExePath)! };
        info.Environment["KESTREL_VITA3K_DATA"] = vita3k.DataFolder;
        info.ArgumentList.Add("--pkg");
        info.ArgumentList.Add(package);
        info.ArgumentList.Add("--zrif");
        info.ArgumentList.Add(zrif);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Vita3K didn't start.");
        if (!process.WaitForExit(TimeSpan.FromMinutes(60))) { try { process.Kill(entireProcessTree: true); } catch (Exception) { } }
        Log.Write($"Vita3K package install of {Path.GetFileName(package)}: exit {(process.HasExited ? process.ExitCode : -1)}");
    }

    /// Whether Vita3K installed the package just now: files written since `start` where it puts that kind of content
    /// (an update is merged into its game's folder and its ux0/patch folder removed).
    private static bool Installed(PackageInfo info, DateTime start)
    {
        var app = Path.Combine(Ux0, "app", info.TitleId);
        return info.Kind switch
        {
            Kind.Game => File.Exists(Path.Combine(app, "eboot.bin")) && WrittenSince(app, start),
            Kind.Update => WrittenSince(app, start) && !Directory.Exists(Path.Combine(Ux0, "patch", info.TitleId)),
            Kind.Dlc => WrittenSince(Path.Combine(Ux0, "addcont", info.TitleId, DlcFolder(info)), start),
            Kind.Theme => WrittenSince(Path.Combine(Ux0, "theme", info.SfoContentId ?? info.ContentId), start),
            _ => false,
        };
    }

    /// DLC's folder: its content ID after the first 20 characters (the part after "UP0000-PCSE00000_00-").
    private static string DlcFolder(PackageInfo info)
    {
        var id = info.SfoContentId ?? info.ContentId;
        return id.Length > 20 ? id.Substring(20) : id;
    }

    private static bool WrittenSince(string folder, DateTime start)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            var since = start.AddSeconds(-5);
            return new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Take(20000).Any(file => file.LastWriteTimeUtc >= since);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// The last error Vita3K logged in this run (vita3k.log in its data folder, written afresh each run: "[time] |E|
    /// [function]: message"), for the player and Kestrel Lab's log.
    private static string? LastVita3KError()
    {
        try
        {
            var log = Path.Combine(ExternalEmulator.Vita3K.DataFolder, "vita3k.log");
            if (!File.Exists(log)) return null;
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var lines = new StreamReader(stream).ReadToEnd().Split('\n');
            var error = lines.LastOrDefault(line => line.Contains("|E|", StringComparison.Ordinal) || line.Contains("|C|", StringComparison.Ordinal));
            if (error == null) return null;
            Log.Write("Vita3K: " + error.Trim());
            var at = error.IndexOf("]: ", StringComparison.Ordinal);
            var message = (at < 0 ? error : error[(at + 3)..]).Trim();
            if (message.Contains("zRIF", StringComparison.OrdinalIgnoreCase)) return "the licence isn't the one for this package";
            return message.Length is > 0 and < 200 ? message : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    // MARK: Package header

    /// Reads a PSP or Vita package's header (big-endian): the content ID at 0x30, and its info entries (type 2: content
    /// type; type 14: where param.sfo is, unencrypted). Content types as Vita3K reads them: 0x15 an app (an update when
    /// its category is "gp"), 0x16 DLC, 0x1F a theme; anything else (PSP, PlayStation Mobile) is Other.
    public static PackageInfo? ReadPackage(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[0xC0];
            if (file.Read(header, 0, header.Length) != header.Length) return null;
            if (header[0] != 0x7F || header[1] != 'P' || header[2] != 'K' || header[3] != 'G') return null;
            var contentId = CString(header, 0x30, 0x30);
            var infoOffset = (long)BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8));
            var infoCount = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(12));
            uint contentType = 0;
            long sfoOffset = 0, sfoSize = 0;
            var block = new byte[16];
            for (var i = 0; i < Math.Min(infoCount, 64u); i++)
            {
                if (infoOffset + 16 > file.Length) break;
                file.Position = infoOffset;
                if (file.Read(block, 0, 16) != 16) break;
                var type = BinaryPrimitives.ReadUInt32BigEndian(block);
                var size = BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(4));
                if (type == 2) contentType = BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(8));
                else if (type == 14)
                {
                    sfoOffset = BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(8));
                    sfoSize = BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(12));
                }
                infoOffset += 8 + size;
            }
            byte[]? sfo = null;
            if (sfoSize is > 20 and <= 64 * 1024 && sfoOffset + sfoSize <= file.Length)
            {
                sfo = new byte[sfoSize];
                file.Position = sfoOffset;
                if (file.Read(sfo, 0, sfo.Length) != sfo.Length) sfo = null;
            }
            var category = sfo == null ? null : SfoValue(sfo, "CATEGORY");
            var titleId = (sfo == null ? null : SfoValue(sfo, "TITLE_ID")) ?? (contentId.Length >= 16 ? contentId.Substring(7, 9) : null);
            if (titleId == null || !TitleIdPattern.IsMatch(titleId)) return null;
            var kind = contentType switch
            {
                0x15 => category == "gp" ? Kind.Update : Kind.Game,
                0x16 => Kind.Dlc,
                0x1F => Kind.Theme,
                _ => Kind.Other,
            };
            return new PackageInfo(kind, contentType, contentId, titleId, category, sfo == null ? null : SfoValue(sfo, "TITLE"),
                sfo == null ? null : SfoValue(sfo, "CONTENT_ID"), sfo == null ? null : SfoValue(sfo, "APP_VER"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string CString(byte[] bytes, int at, int max)
    {
        var end = Array.IndexOf(bytes, (byte)0, at, max);
        return Encoding.ASCII.GetString(bytes, at, (end < 0 ? at + max : end) - at);
    }

    /// A text value of a param.sfo ("\0PSF": a key table and a data table of UTF-8 values).
    private static string? SfoValue(byte[] sfo, string key)
    {
        if (sfo.Length < 20 || sfo[0] != 0 || sfo[1] != 'P' || sfo[2] != 'S' || sfo[3] != 'F') return null;
        var keys = BitConverter.ToInt32(sfo, 8);
        var data = BitConverter.ToInt32(sfo, 12);
        var count = BitConverter.ToInt32(sfo, 16);
        for (var i = 0; i < count && 20 + i * 16 + 16 <= sfo.Length; i++)
        {
            var entry = 20 + i * 16;
            var nameAt = keys + BitConverter.ToUInt16(sfo, entry);
            if (nameAt < 0 || nameAt >= sfo.Length) continue;
            var end = Array.IndexOf(sfo, (byte)0, nameAt);
            if (end < 0 || Encoding.ASCII.GetString(sfo, nameAt, end - nameAt) != key) continue;
            var length = BitConverter.ToInt32(sfo, entry + 4);
            var at = data + BitConverter.ToInt32(sfo, entry + 12);
            if (at < 0 || length <= 0 || at + length > sfo.Length) return null;
            var value = Encoding.UTF8.GetString(sfo, at, length).TrimEnd('\0').Trim();
            return value.Length > 0 ? value : null;
        }
        return null;
    }

    // MARK: Licences

    private static readonly Regex TitleIdPattern = new(@"^[A-Z]{4}\d{5}$", RegexOptions.Compiled);
    private static readonly Regex ContentIdPattern = new(@"^[A-Z]{2}\d{4}-[A-Z]{4}\d{5}_\d{2}-[A-Za-z0-9_]{16}$", RegexOptions.Compiled);
    /// Candidates for a zRIF in a line of text: long runs of base64.
    private static readonly Regex ZrifToken = new(@"[A-Za-z0-9+/]{40,}={0,2}", RegexOptions.Compiled);

    /// The content ID of a .rif / work.bin (512 bytes, the content ID at 0x10), or null when it isn't one.
    public static string? ReadRif(byte[] rif)
    {
        if (rif.Length != 512) return null;
        var contentId = CString(rif, 0x10, 0x30);
        return ContentIdPattern.IsMatch(contentId) ? contentId : null;
    }

    /// Every zRIF in a text: one on its own, "TITLEID zRIF" lines, or rows of a tab- or comma-separated table (such as
    /// NoPayStation's, which has the zRIF in a column of its own). A row whose zRIF column says MISSING has none. Each
    /// licence's content ID comes from the licence itself, so the other columns don't have to be right.
    public static List<Licence> ParseZrifText(string text, string source)
    {
        var found = new List<Licence>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in ZrifToken.Matches(text))
        {
            if (FromZrif(match.Value, source) is Licence licence && seen.Add(licence.ContentId)) found.Add(licence);
        }
        return found;
    }

    /// A licence from its zRIF, or null when the text isn't a valid one.
    public static Licence? FromZrif(string zrif, string source) =>
        ZrifToRif(zrif) is byte[] rif && ReadRif(rif) is string contentId ? new Licence(contentId, zrif, rif, source) : null;

    /// zRIF: base64 of the .rif compressed with zlib and a preset dictionary of the strings licences are made of
    /// (libzrif's keyflate.c, from PkgDecrypt). Its dictionary ID is 0x627D1D5D, the "KO5ifR1d" every zRIF begins with.
    private const uint ZrifDictionaryId = 0x627D1D5D;

    /// The dictionary: 880 zero bytes, then these 144.
    private static readonly byte[] ZrifDictionaryTail =
    {
        0x30, 0x30, 0x30, 0x30, 0x39, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x30, 0x30, 0x30, 0x30,
        0x36, 0x30, 0x30, 0x30, 0x30, 0x37, 0x30, 0x30, 0x30, 0x30, 0x38, 0x00, 0x30, 0x30, 0x30, 0x30, 0x33, 0x30, 0x30, 0x30,
        0x30, 0x34, 0x30, 0x30, 0x30, 0x30, 0x35, 0x30, 0x5F, 0x30, 0x30, 0x2D, 0x41, 0x44, 0x44, 0x43, 0x4F, 0x4E, 0x54, 0x30,
        0x30, 0x30, 0x30, 0x32, 0x2D, 0x50, 0x43, 0x53, 0x47, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x31,
        0x2D, 0x50, 0x43, 0x53, 0x45, 0x30, 0x30, 0x30, 0x2D, 0x50, 0x43, 0x53, 0x46, 0x30, 0x30, 0x30, 0x2D, 0x50, 0x43, 0x53,
        0x43, 0x30, 0x30, 0x30, 0x2D, 0x50, 0x43, 0x53, 0x44, 0x30, 0x30, 0x30, 0x2D, 0x50, 0x43, 0x53, 0x41, 0x30, 0x30, 0x30,
        0x2D, 0x50, 0x43, 0x53, 0x42, 0x30, 0x30, 0x30, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x00, 0x02, 0xEF, 0xCD, 0xAB, 0x89,
        0x67, 0x45, 0x23, 0x01,
    };

    private static byte[] ZrifDictionary()
    {
        var dictionary = new byte[1024];
        ZrifDictionaryTail.CopyTo(dictionary, 1024 - ZrifDictionaryTail.Length);
        return dictionary;
    }

    /// The .rif a zRIF stands for (512 bytes), or null. .NET's zlib takes no preset dictionary, so the dictionary goes in
    /// front of the compressed data as a stored deflate block: the licence's references into it then resolve as zlib's
    /// would, and the licence is what comes after it.
    public static byte[]? ZrifToRif(string zrif)
    {
        byte[] data;
        try
        {
            var bare = zrif.Trim().TrimEnd('=');
            data = Convert.FromBase64String(bare + new string('=', (4 - bare.Length % 4) % 4));
        }
        catch (FormatException) { return null; }
        // zlib header: deflate, a window of at most 1 KB (keyflate's), a preset dictionary, then its ID and the data.
        if (data.Length < 12 || (data[0] & 0x0F) != 8 || (data[0] >> 4) > 2 || (data[0] << 8 | data[1]) % 31 != 0 || (data[1] & 0x20) == 0) return null;
        if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(2)) != ZrifDictionaryId) return null;
        var dictionary = ZrifDictionary();
        var stream = new byte[5 + dictionary.Length + data.Length - 6];
        stream[0] = 0x00; // stored block, not the last
        BinaryPrimitives.WriteUInt16LittleEndian(stream.AsSpan(1), (ushort)dictionary.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(stream.AsSpan(3), (ushort)~dictionary.Length);
        dictionary.CopyTo(stream, 5);
        Array.Copy(data, 6, stream, 5 + dictionary.Length, data.Length - 6);
        var output = new byte[dictionary.Length + 2048];
        var total = 0;
        try
        {
            using var inflate = new DeflateStream(new MemoryStream(stream), CompressionMode.Decompress);
            int read;
            while (total < output.Length && (read = inflate.Read(output, total, output.Length - total)) > 0) total += read;
        }
        catch (InvalidDataException) { return null; }
        if (total != dictionary.Length + 512) return null;
        var rif = output.AsSpan(dictionary.Length, 512).ToArray();
        // zlib's trailer: the Adler-32 of the licence (big-endian), after the compressed data.
        return BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(data.Length - 4)) == Adler32(rif) ? rif : null;
    }

    /// A zRIF for a .rif: zlib with the dictionary's ID and the licence in one stored (uncompressed) block, which zlib
    /// (and so Vita3K) reads like any other: it asks for the dictionary, then copies the 512 bytes out.
    public static string RifToZrif(byte[] rif)
    {
        var data = new byte[2 + 4 + 5 + rif.Length + 4];
        data[0] = 0x28; // deflate, 1 KB window
        data[1] = 0xEE; // preset dictionary; 0x28EE is a multiple of 31
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(2), ZrifDictionaryId);
        data[6] = 0x01; // stored block, the last
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(7), (ushort)rif.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(9), (ushort)~rif.Length);
        rif.CopyTo(data, 11);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(11 + rif.Length), Adler32(rif));
        return Convert.ToBase64String(data);
    }

    private static uint Adler32(ReadOnlySpan<byte> bytes)
    {
        uint a = 1, b = 0;
        foreach (var value in bytes)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        return b << 16 | a;
    }
}
