using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Kestrel.Emulation;

namespace Kestrel.Netplay;

/// The test that comes before online play between the apps (the Android app's docs/online-cores.md, "First"): a core
/// plays a recording of buttons with no window and no sound, and every 120 frames the SHA-1 of its state and of its main
/// memory is written. Run on each app, equal lines mean the console stays in step between them. Halfway, the state is
/// saved and loaded. The system folder starts empty; a fifth argument names a folder whose files (and subfolders) are copied into it.
///
/// Recording (.kinp, little-endian): "KINP", version 1 (byte), players (byte), frames (int32), then for every frame and
/// player the 12 bytes of docs/netplay.md: buttons (int32) and four stick axes (int16).
/// Result: the build on the first line, then "frame state-sha1 memory-sha1" every 120 frames, "-" for what the core has none of.
public static class NetplayTest
{
    public static int Run(string dll, string game, string recordingPath, string resultPath, string? systemFolder = null)
    {
        var lines = new List<string>();
        try
        {
            var recording = File.ReadAllBytes(recordingPath);
            if (recording.Length < 10 || Encoding.ASCII.GetString(recording, 0, 4) != "KINP" || recording[4] != 1)
                throw new InvalidDataException("Not a version 1 KINP recording");
            int players = recording[5], frames = BinaryPrimitives.ReadInt32LittleEndian(recording.AsSpan(6));
            if (players is < 1 or > 4 || frames < 0 || recording.Length < 10L + (long)frames * players * 12)
                throw new InvalidDataException("The recording is shorter than it says");

            var scratch = Path.Combine(Path.GetTempPath(), "kestrel-netplay-test");
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            Directory.CreateDirectory(scratch);
            // The test's own support files (a stand-in BIOS) are copied in, so nothing of the player's is read.
            if (systemFolder != null)
                // Subfolders too: blueMSX keeps C-BIOS and its databases under bluemsx\.
                foreach (var file in Directory.EnumerateFiles(systemFolder, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(scratch, Path.GetRelativePath(systemFolder, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target);
                }
            using var core = LibretroCore.Load(Path.GetFullPath(dll), scratch, scratch);
            var frame = 0;
            int At(int player) => 10 + (frame * players + player) * 12;
            core.Buttons = port => port < players && frame < frames ? BinaryPrimitives.ReadInt32LittleEndian(recording.AsSpan(At(port))) : 0;
            core.Axis = (port, index, axis) => port < players && frame < frames && index is 0 or 1 && axis is 0 or 1
                ? BinaryPrimitives.ReadInt16LittleEndian(recording.AsSpan(At(port) + 4 + (index * 2 + axis) * 2)) : (short)0;
            core.Start(Path.GetFullPath(game));
            var name = Path.GetFileNameWithoutExtension(dll).ToLowerInvariant();
            lines.Add($"{name}@{core.Version.Replace(' ', '_')}:windows-x64");
            File.WriteAllLines(resultPath, lines);
            var audio = new short[1 << 20];
            for (frame = 0; frame < frames; frame++)
            {
                if (frame == frames / 2 && frames > 0 && core.Serialize() is { } state && !core.Unserialize(state))
                    throw new InvalidOperationException("The state saved halfway didn't load");
                core.Run();
                core.TakeAudio(audio);
                if ((frame + 1) % 120 == 0)
                {
                    var whole = core.Serialize();
                    var memory = core.SystemRam();
                    lines.Add($"{frame + 1} {Hash(whole)} {Hash(memory)}");
                    // KESTREL_NETPLAY_DUMP=<folder>: the first check's state as a file, to find what differs between runs.
                    if (frame + 1 == 120 && whole != null && Environment.GetEnvironmentVariable("KESTREL_NETPLAY_DUMP") is { Length: > 0 } dump)
                        File.WriteAllBytes(Path.Combine(dump, Path.GetFileNameWithoutExtension(resultPath) + "-120.state"), whole);
                    File.WriteAllLines(resultPath, lines);
                }
            }
            return 0;
        }
        catch (Exception error)
        {
            lines.Add("error: " + error.Message);
            File.WriteAllLines(resultPath, lines);
            return 1;
        }
    }

    /// `KestrelLab.exe --netplay-check <report.txt>`: a large console's save package (message 20, docs/online-cores.md
    /// section 4) packs and unpacks to the same files, a bad name is refused, and so is more than 16 MB. Exit code 0 when
    /// every check passed.
    public static int CheckPackage(string reportPath)
    {
        var lines = new List<string>();
        var failed = 0;
        void Expect(bool ok, string what) { lines.Add((ok ? "ok   " : "FAIL ") + what); if (!ok) failed++; }
        try
        {
            var files = new Dictionary<string, byte[]>
            {
                ["battery"] = new byte[] { 1, 2, 3 },
                ["eeprom"] = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray(),
                ["nvram.bin"] = Array.Empty<byte>(),
                ["hiscore é"] = Encoding.UTF8.GetBytes("score"),
            };
            var whole = NetplaySession.PackSaves(files);
            var packed = NetplaySession.Zip(whole);
            var back = NetplaySession.Unzip(packed, whole.Length) is { } unzipped ? NetplaySession.UnpackSaves(unzipped) : null;
            Expect(back != null && back.Count == files.Count && files.All(f => back.TryGetValue(f.Key, out var data) && data.AsSpan().SequenceEqual(f.Value)),
                $"{files.Count} files pack ({whole.Length} bytes, {packed.Length} zipped) and unpack the same");
            Expect(NetplaySession.Unzip(packed, whole.Length + 1) == null && NetplaySession.Unzip(packed, whole.Length - 1) == null, "a stream of another length is refused");
            Expect(NetplaySession.UnpackSaves(NetplaySession.PackSaves(new Dictionary<string, byte[]>())) is { Count: 0 }, "an empty package unpacks to no files");
            foreach (var bad in new[] { "a/b", "a\\b", "..", "x..y" })
                Expect(NetplaySession.UnpackSaves(NetplaySession.PackSaves(new Dictionary<string, byte[]> { [bad] = new byte[] { 9 } })) == null, $"the name \"{bad}\" is refused");
            Expect(NetplaySession.UnpackSaves(whole[..^1]) == null, "a package cut short is refused");
            var big = NetplaySession.PackSaves(new Dictionary<string, byte[]> { ["big"] = new byte[NetplaySession.MaxPackage] });
            Expect(big.Length > NetplaySession.MaxPackage && NetplaySession.UnpackSaves(big) == null, "more than 16 MB is refused");
            var most = NetplaySession.PackSaves(new Dictionary<string, byte[]> { ["big"] = new byte[NetplaySession.MaxPackage - 8] });
            Expect(most.Length == NetplaySession.MaxPackage && NetplaySession.UnpackSaves(most) is { Count: 1 }, "exactly 16 MB is taken");
        }
        catch (Exception error) { Expect(false, "error: " + error.Message); }
        lines.Add(failed == 0 ? "all passed" : $"{failed} failed");
        File.WriteAllLines(reportPath, lines);
        return failed == 0 ? 0 : 1;
    }

    private static string Hash(byte[]? data) => data == null ? "-" : Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant();
}
