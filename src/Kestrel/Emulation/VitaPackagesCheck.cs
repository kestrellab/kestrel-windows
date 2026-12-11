using System.Buffers.Binary;
using System.Text;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// `KestrelLab.exe --vita-pkg-check <report.txt>` (CI only): builds made-up package headers and licences (no real
/// package, licence or key is involved) and checks how they are told apart and paired, without running Vita3K.
public static partial class VitaPackages
{
    /// A made-up licence compressed by zlib with the zRIF dictionary at its best compression (so it refers into the
    /// dictionary), as other zRIF tools write them. Its content ID is UP0000-PCSE00000_00-KESTRELSELFTEST1.
    private const string SampleZrif = "KO5ifR1dA7IZwBgKQgMMoKpdwRaA7Pd2DQ4JcvUJdvVxCwEyDUdjcfgAAGNgCVE=";
    private const string SampleContentId = "UP0000-PCSE00000_00-KESTRELSELFTEST1";

    public static int SelfCheck(string report)
    {
        var lines = new List<string>();
        var failed = false;
        void Check(bool ok, string what)
        {
            lines.Add((ok ? "ok   " : "FAIL ") + what);
            failed |= !ok;
        }

        var work = Path.Combine(AppPaths.Root, "vita-pkg-check");
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            Directory.CreateDirectory(work);

            // The dictionary is the one every zRIF names.
            Check(Adler32(ZrifDictionary()) == ZrifDictionaryId, "the zRIF dictionary's Adler-32 is 0x627D1D5D");

            // A zRIF compressed elsewhere decodes to its licence.
            var sample = ZrifToRif(SampleZrif);
            Check(sample != null && ReadRif(sample) == SampleContentId, $"a compressed zRIF decodes to {SampleContentId}");

            // A licence file becomes a zRIF and back.
            var rif = MakeRif("EP0001-PCSB00001_00-ABCDEFGHIJKLMNOP");
            var made = RifToZrif(rif);
            Check(made.StartsWith("KO5ifR1d", StringComparison.Ordinal), $"a .rif's zRIF starts as zRIFs do ({made[..12]}...)");
            Check(ZrifToRif(made) is byte[] back && back.AsSpan().SequenceEqual(rif), "a .rif's zRIF decodes to the same 512 bytes");
            Check(ZrifToRif("KO5ifR1dNOTAZRIF") == null && ZrifToRif("not base64 at all!") == null, "text that isn't a zRIF is turned down");
            var broken = Convert.FromBase64String(made);
            broken[20] ^= 0xFF;
            Check(ZrifToRif(Convert.ToBase64String(broken)) == null, "a zRIF with a changed byte is turned down (Adler-32)");

            // zRIF text: one on its own, "TITLEID zRIF", and a table row with other columns; MISSING is none.
            var one = ParseZrifText(SampleZrif + "\n", "one");
            Check(one.Count == 1 && one[0].ContentId == SampleContentId, "a text with one zRIF");
            var pair = ParseZrifText($"PCSB00001 {made}\r\n", "pair");
            Check(pair.Count == 1 && pair[0].ContentId == "EP0001-PCSB00001_00-ABCDEFGHIJKLMNOP", "a \"TITLEID zRIF\" line");
            var table = ParseZrifText(
                "Title ID\tRegion\tName\tPKG direct link\tzRIF\tContent ID\tLast Modification Date\n" +
                $"PCSE00000\tUS\tSelf Test\thttp://example.invalid/UP0000/PCSE00000_00/a.pkg\t{SampleZrif}\t{SampleContentId}\t2020-01-01\n" +
                $"PCSB00001\tEU\tOther\thttp://example.invalid/EP0001/PCSB00001_00/b.pkg\t{made}\tEP0001-PCSB00001_00-ABCDEFGHIJKLMNOP\t\n" +
                "PCSG00002\tJP\tNo licence\thttp://example.invalid/c.pkg\tMISSING\tJP0000-PCSG00002_00-0000000000000000\t\n", "table");
            Check(table.Count == 2 && table.Any(l => l.ContentId == SampleContentId) && table.Any(l => l.TitleId == "PCSB00001"),
                $"a table with two zRIFs and a MISSING row ({table.Count} found)");
            Check(ParseZrifText("PCSE00000 MISSING\nnothing here\n", "none").Count == 0, "a text with no zRIF has none");

            // Files: licences and packages, PS3 and Vita told apart.
            var workBin = Path.Combine(work, "work.bin");
            File.WriteAllBytes(workBin, MakeRif("UP0000-PCSE00000_00-KESTRELSELFTEST1"));
            var otherBin = Path.Combine(work, "track01.bin");
            File.WriteAllBytes(otherBin, MakeRif("UP0000-PCSE00000_00-KESTRELSELFTEST1"));
            var zrifFile = Path.Combine(work, "PCSB00001.zrif");
            File.WriteAllText(zrifFile, made);
            var tsv = Path.Combine(work, "licences.tsv");
            File.WriteAllText(tsv, $"PCSE00000\t{SampleZrif}\nPCSB00001\t{made}\n");
            var notes = Path.Combine(work, "notes.txt");
            File.WriteAllText(notes, "nothing to see here\n");
            Check(IsLicence(workBin) && Handles(workBin), "work.bin is a licence");
            Check(!IsLicence(otherBin), "another 512-byte .bin isn't");
            Check(IsLicence(zrifFile) && IsLicence(tsv), "a .zrif file and a .tsv of zRIFs are licences");
            Check(!IsLicence(notes), "a .txt with no zRIF isn't");

            var game = WritePackage(work, "game.pkg", 2, 0x15, "UP0000-PCSE00000_00-KESTRELSELFTEST1", "gd", "PCSE00000");
            var update = WritePackage(work, "update.pkg", 2, 0x15, "EP0001-PCSB00001_00-UPDATE0000000001", "gp", "PCSB00001");
            var dlc = WritePackage(work, "dlc.pkg", 2, 0x16, "UP0000-PCSE00000_00-KESTRELDLC000001", "ac", "PCSE00000");
            var theme = WritePackage(work, "theme.pkg", 2, 0x1F, "EP0001-PCSB00001_00-THEME00000000001", "gd", "PCSB00001");
            var psp = WritePackage(work, "psp.pkg", 2, 0x07, "UP0000-NPUZ00000_00-0000000000000000", "EG", "NPUZ00000");
            var ps3 = WritePackage(work, "ps3.pkg", 1, 0x04, "UP0000-NPUB00000_00-0000000000000000", "HG", "NPUB00000");
            Check(IsPackage(game) && !Ps3Packages.IsPackage(game) && !Ps3Packages.Handles(game), "a Vita package is Vita's, not the PS3's");
            Check(Ps3Packages.IsPackage(ps3) && !IsPackage(ps3) && !Handles(ps3), "a PS3 package is the PS3's, not Vita's");
            Check(ReadPackage(game) is { Kind: Kind.Game, TitleId: "PCSE00000", Title: "Self Test", ContentId: "UP0000-PCSE00000_00-KESTRELSELFTEST1" }, "content type 0x15, category gd: a game");
            Check(ReadPackage(update)?.Kind == Kind.Update, "content type 0x15, category gp: an update");
            Check(ReadPackage(dlc)?.Kind == Kind.Dlc, "content type 0x16: DLC");
            Check(ReadPackage(theme)?.Kind == Kind.Theme, "content type 0x1F: a theme");
            Check(IsPackage(psp) && ReadPackage(psp)?.Kind == Kind.Other, "content type 0x07 (PSP): not for Vita3K");

            // Pairing (nothing runs): a game with its work.bin, an update with its game's zRIF from a table, DLC with no
            // licence, a PSP package, and a typed zRIF.
            var plan = Plan(new[] { game, workBin, update, tsv, dlc, psp }, null);
            Check(plan.Ready.Count == 2, $"two packages are ready ({plan.Ready.Count})");
            Check(plan.Ready.Any(r => r.Package == game && r.Licence.Source == "work.bin"), "the game goes with its work.bin");
            Check(plan.Ready.Any(r => r.Package == update && r.Licence.TitleId == "PCSB00001"), "the update goes with its game's zRIF (same title ID)");
            Check(plan.Problems.Any(p => p.StartsWith("dlc.pkg needs its licence", StringComparison.Ordinal)), "DLC with no licence is a problem");
            Check(plan.Problems.Any(p => p.StartsWith("psp.pkg is a PSP package", StringComparison.Ordinal)), "a PSP package is a problem");
            Check(plan.Keep.Count == 1 && plan.Keep[0].Source == "work.bin", "only the work.bin is kept whatever happens (not the table's rows)");
            var typed = Plan(new[] { game }, SampleZrif);
            Check(typed.Ready.Count == 1 && typed.Ready[0].Licence.Zrif == SampleZrif && typed.Keep.Count == 1, "a typed zRIF goes with its package and is kept");
            Check(Plan(new[] { game }, "KO5ifR1dbroken").Problems.Any(p => p.Contains("zRIF typed", StringComparison.Ordinal)), "a typed zRIF that isn't one is a problem");

            // Licences only (no package, so Vita3K doesn't run): written where Vita3K reads them.
            var result = Install(new[] { workBin, zrifFile });
            var written = Path.Combine(ExternalEmulator.Vita3K.DataFolder, "fs", "ux0", "license", "PCSE00000", "UP0000-PCSE00000_00-KESTRELSELFTEST1.rif");
            var writtenZrif = Path.Combine(ExternalEmulator.Vita3K.DataFolder, "fs", "ux0", "license", "PCSB00001", "EP0001-PCSB00001_00-ABCDEFGHIJKLMNOP.rif");
            Check(result.Licences == 2 && result.Problems.Count == 0 && File.Exists(written) && File.Exists(writtenZrif)
                && File.ReadAllBytes(writtenZrif).AsSpan().SequenceEqual(rif), $"licences written to ux0/license/<title ID>/<content ID>.rif ({result.Licences})");
        }
        catch (Exception error)
        {
            Check(false, "threw " + error);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (Exception) { }
        }
        lines.Add(failed ? "FAIL" : "PASS");
        File.WriteAllLines(report, lines);
        return failed ? 1 : 0;
    }

    /// A made-up 512-byte NpDrm licence: version 1, type 1, the content ID, and nothing else.
    private static byte[] MakeRif(string contentId)
    {
        var rif = new byte[512];
        rif[1] = 1;
        rif[5] = 1;
        Encoding.ASCII.GetBytes(contentId).CopyTo(rif, 0x10);
        return rif;
    }

    /// A package header as PSN packages have it (big-endian), with two info entries (content type, param.sfo) and the
    /// param.sfo itself; no files.
    private static string WritePackage(string folder, string name, ushort packageType, uint contentType, string contentId, string category, string titleId)
    {
        var sfo = MakeSfo(("APP_VER", "01.00"), ("CATEGORY", category), ("CONTENT_ID", contentId), ("TITLE", "Self Test"), ("TITLE_ID", titleId));
        const int infoAt = 0x100, sfoAt = 0x200;
        var data = new byte[sfoAt + sfo.Length];
        new byte[] { 0x7F, (byte)'P', (byte)'K', (byte)'G' }.CopyTo(data, 0);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 0x8000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), packageType);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), infoAt);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(16), 0xC0);
        BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(0x18), (ulong)data.Length);
        Encoding.ASCII.GetBytes(contentId).CopyTo(data, 0x30);
        new byte[] { 0x7F, (byte)'e', (byte)'x', (byte)'t' }.CopyTo(data, 0xC0);
        // Info entry 2: the content type. Info entry 14: param.sfo's offset and size.
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(infoAt), 2);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(infoAt + 4), 4);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(infoAt + 8), contentType);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(infoAt + 12), 14);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(infoAt + 16), 16);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(infoAt + 20), sfoAt);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(infoAt + 24), (uint)sfo.Length);
        sfo.CopyTo(data, sfoAt);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    /// A param.sfo with UTF-8 values (little-endian): header, entries, key table, data table.
    private static byte[] MakeSfo(params (string Key, string Value)[] values)
    {
        var keys = new MemoryStream();
        var table = new MemoryStream();
        var entries = new byte[values.Length * 16];
        for (var i = 0; i < values.Length; i++)
        {
            var value = Encoding.UTF8.GetBytes(values[i].Value + "\0");
            var size = (value.Length + 3) & ~3;
            BinaryPrimitives.WriteUInt16LittleEndian(entries.AsSpan(i * 16), (ushort)keys.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(entries.AsSpan(i * 16 + 2), 0x0204);
            BinaryPrimitives.WriteUInt32LittleEndian(entries.AsSpan(i * 16 + 4), (uint)value.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entries.AsSpan(i * 16 + 8), (uint)size);
            BinaryPrimitives.WriteUInt32LittleEndian(entries.AsSpan(i * 16 + 12), (uint)table.Length);
            keys.Write(Encoding.ASCII.GetBytes(values[i].Key + "\0"));
            table.Write(value);
            table.Write(new byte[size - value.Length]);
        }
        while (keys.Length % 4 != 0) keys.WriteByte(0);
        var keysAt = 20 + entries.Length;
        var dataAt = keysAt + (int)keys.Length;
        var sfo = new byte[dataAt + table.Length];
        new byte[] { 0, (byte)'P', (byte)'S', (byte)'F' }.CopyTo(sfo, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(sfo.AsSpan(4), 0x101);
        BinaryPrimitives.WriteUInt32LittleEndian(sfo.AsSpan(8), (uint)keysAt);
        BinaryPrimitives.WriteUInt32LittleEndian(sfo.AsSpan(12), (uint)dataAt);
        BinaryPrimitives.WriteUInt32LittleEndian(sfo.AsSpan(16), (uint)values.Length);
        entries.CopyTo(sfo, 20);
        keys.ToArray().CopyTo(sfo, keysAt);
        table.ToArray().CopyTo(sfo, dataAt);
        return sfo;
    }
}
