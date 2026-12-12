using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kestrel.Models;

namespace Kestrel.Emulation;

/// "Shrink" on the game page: a disc image rewritten in a compressed form its core reads directly, beside the
/// original: GameCube and Wii images to RVZ (dolphin-tool), CD images to CHD (chdman createcd), PS2 and PSP images to
/// DVD CHD (chdman createdvd). The new file is checked (verify) before anything else happens; only then does the
/// original go to the Recycle Bin (never deleted outright), and the caller points the library at the new file.
public static class DiscShrink
{
    public enum Format { rvz, chdCd, chdDvd }

    public sealed record Plan(Format Format, string Output, IReadOnlyList<string> Inputs, long InputBytes)
    {
        public string Name => Format == Format.rvz ? "RVZ" : "CHD";
    }

    public sealed record Result(bool Ok, string Message, string? NewPath = null, long Before = 0, long After = 0);

    public static string ChdmanPath => Path.Combine(AppContext.BaseDirectory, "emulators", "chdman", "chdman.exe");
    public static string DolphinToolPath => Path.Combine(AppContext.BaseDirectory, "emulators", "dolphintool", "dolphin-tool.exe");

    // CD consoles whose cores read CHD (Saturn's Yabause is left out: it can't).
    private static readonly HashSet<GameSystem> CdSystems = new()
    {
        GameSystem.ps1, GameSystem.segaCD, GameSystem.dreamcast, GameSystem.pcEngine, GameSystem.pcfx, GameSystem.neoGeoCD,
        GameSystem.cd32, GameSystem.cdi,
    };

    /// What Shrink would do with this game, or null with the reason it can't.
    public static (Plan? Plan, string Reason) For(Game game) => For(game.Path, game.System);

    public static (Plan? Plan, string Reason) For(string path, GameSystem system)
    {
        if (!File.Exists(path)) return (null, "The game file isn't there.");
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var name = Path.GetFileName(path).ToLowerInvariant();
        var folder = Path.GetDirectoryName(path) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(path);
        if (ext is ".rvz" or ".chd") return (null, $"It's already {ext[1..].ToUpperInvariant()}.");
        if (system is GameSystem.gamecube or GameSystem.wii)
        {
            if (name.EndsWith(".nkit.iso") || name.EndsWith(".nkit.gcz")) return (null, "NKit images can't be converted faithfully; restore the full image first.");
            if (ext is not (".iso" or ".gcm" or ".wbfs" or ".gcz" or ".wia")) return (null, $"{ext} files can't be shrunk.");
            var inputs = new List<string> { path };
            if (ext == ".wbfs")
                for (var part = 1; part < 10 && File.Exists(Path.Combine(folder, stem + ".wbf" + part)); part++)
                    inputs.Add(Path.Combine(folder, stem + ".wbf" + part));
            return Make(Format.rvz, Path.Combine(folder, stem + ".rvz"), inputs);
        }
        if (system is GameSystem.ps2 or GameSystem.psp)
        {
            if (ext != ".iso") return (null, $"{ext} files can't be shrunk.");
            return Make(Format.chdDvd, Path.Combine(folder, stem + ".chd"), new[] { path });
        }
        if (CdSystems.Contains(system))
        {
            if (ext is ".cue" or ".gdi")
            {
                var tracks = ext == ".cue" ? CueFiles(path) : GdiFiles(path);
                if (tracks.Count == 0) return (null, $"The {ext} file names no tracks.");
                var missing = tracks.FirstOrDefault(t => !File.Exists(t));
                if (missing != null) return (null, $"A track is missing: {Path.GetFileName(missing)}.");
                return Make(Format.chdCd, Path.Combine(folder, stem + ".chd"), tracks.Prepend(path).ToList());
            }
            if (ext == ".iso" && system != GameSystem.dreamcast) return Make(Format.chdCd, Path.Combine(folder, stem + ".chd"), new[] { path });
            return (null, $"{ext} files can't be shrunk; a .cue or .gdi with its tracks can.");
        }
        return (null, "Shrinking isn't offered for this console.");
    }

    private static (Plan?, string) Make(Format format, string output, IReadOnlyList<string> inputs)
    {
        if (File.Exists(output)) return (null, $"{Path.GetFileName(output)} is already there.");
        var tool = format == Format.rvz ? DolphinToolPath : ChdmanPath;
        if (!File.Exists(tool)) return (null, $"This build lacks {Path.GetFileName(tool)}.");
        return (new Plan(format, output, inputs, inputs.Sum(f => new FileInfo(f).Length)), "");
    }

    private static List<string> CueFiles(string cue)
    {
        var folder = Path.GetDirectoryName(cue) ?? ".";
        var files = new List<string>();
        foreach (var line in File.ReadLines(cue))
        {
            var match = Regex.Match(line, "^\\s*FILE\\s+(?:\"([^\"]+)\"|(\\S+))\\s+\\w+", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                var file = Path.Combine(folder, match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
                if (!files.Contains(file, StringComparer.OrdinalIgnoreCase)) files.Add(file);
            }
        }
        return files;
    }

    private static List<string> GdiFiles(string gdi)
    {
        var folder = Path.GetDirectoryName(gdi) ?? ".";
        var files = new List<string>();
        foreach (var line in File.ReadLines(gdi).Skip(1))
        {
            // track lba type sector-size "file name" offset
            var match = Regex.Match(line, "^\\s*\\d+\\s+\\d+\\s+\\d+\\s+\\d+\\s+(?:\"([^\"]+)\"|(\\S+))");
            if (match.Success) files.Add(Path.Combine(folder, match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value));
        }
        return files;
    }

    /// Converts, checks, and recycles the original. Progress is 0 to 1 (the conversion; the check after it is quick).
    public static async Task<Result> RunAsync(Plan plan, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var temporary = plan.Output + ".part";
        try
        {
            File.Delete(temporary);
            var source = plan.Inputs[0];
            var (tool, convert, check) = plan.Format switch
            {
                Format.rvz => (DolphinToolPath, new[] { "convert", "-i", source, "-o", temporary, "-f", "rvz", "-b", "131072", "-c", "zstd", "-l", "5" },
                    new[] { "verify", "-i", temporary }),
                Format.chdCd => (ChdmanPath, new[] { "createcd", "-i", source, "-o", temporary, "-f" }, new[] { "verify", "-i", temporary }),
                _ => (ChdmanPath, new[] { "createdvd", "-i", source, "-o", temporary, "-f" }, new[] { "verify", "-i", temporary }),
            };
            Log.Write($"shrink: {Path.GetFileName(source)} to {plan.Name} ({plan.InputBytes / 1048576} MB)");
            var started = DateTime.UtcNow;
            var (code, output) = await RunToolAsync(tool, convert, line =>
            {
                var percent = Regex.Match(line, "(\\d+(?:\\.\\d+)?)% complete");
                if (percent.Success && double.TryParse(percent.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
                    progress?.Report(value / 100);
            }, () =>
            {
                // dolphin-tool prints no progress: the written size against the input's, which RVZ stays well under.
                if (plan.Format == Format.rvz && File.Exists(temporary)) progress?.Report(Math.Min(0.95, new FileInfo(temporary).Length / (double)Math.Max(1, plan.InputBytes) * 1.6));
            }, cancel);
            if (code != 0 || !File.Exists(temporary)) return Fail(temporary, $"{Path.GetFileName(tool)} stopped ({code}): {Last(output)}");
            var after = new FileInfo(temporary).Length;
            Log.Write($"shrink: written {after / 1048576} MB in {(DateTime.UtcNow - started).TotalSeconds:0} s; checking it");
            var (checkCode, checkOutput) = await RunToolAsync(tool, check, _ => { }, () => { }, cancel);
            if (checkCode != 0 || Regex.IsMatch(checkOutput, "Problems Found: Yes|Problems found: yes|Error|failed", RegexOptions.IgnoreCase))
                return Fail(temporary, $"The new file didn't pass its check: {Last(checkOutput)}");
            if (after >= plan.InputBytes) return Fail(temporary, "It's already as small as it gets; nothing was changed.");
            File.Move(temporary, plan.Output);
            // Only now, with the new file checked and in place: the original to the Recycle Bin.
            var recycled = Recycle(plan.Inputs);
            Log.Write($"shrink: {Path.GetFileName(plan.Output)} {plan.InputBytes / 1048576} MB to {after / 1048576} MB; original {(recycled ? "in the Recycle Bin" : "kept (couldn't recycle)")}");
            progress?.Report(1);
            var saved = plan.InputBytes - after;
            return new Result(true,
                $"{plan.Name}: {Size(plan.InputBytes)} to {Size(after)}, {Size(saved)} saved." + (recycled ? " The original is in the Recycle Bin." : " The original is still beside it."),
                plan.Output, plan.InputBytes, after);
        }
        catch (OperationCanceledException)
        {
            return Fail(temporary, "Stopped; the original is untouched.");
        }
        catch (Exception error)
        {
            return Fail(temporary, error.Message);
        }
    }

    private static Result Fail(string temporary, string message)
    {
        try { File.Delete(temporary); } catch (Exception) { }
        Log.Write("shrink: " + message);
        return new Result(false, message);
    }

    private static string Last(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";

    private static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.00} GB" : $"{bytes / (double)(1 << 20):0} MB";

    private static async Task<(int Code, string Output)> RunToolAsync(string exe, string[] args, Action<string> line, Action tick, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"{Path.GetFileName(exe)} didn't start");
        // Below normal priority: the PC stays usable (and a game playing smooth) while it works.
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
        var text = new System.Text.StringBuilder();
        async Task Read(StreamReader reader)
        {
            while (await reader.ReadLineAsync(cancel) is { } l) { lock (text) text.AppendLine(l); line(l); }
        }
        var reading = Task.WhenAll(Read(process.StandardOutput), Read(process.StandardError));
        try
        {
            while (!process.HasExited)
            {
                await Task.Delay(500, cancel);
                tick();
            }
            await reading;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch (Exception) { }
            throw;
        }
        return (process.ExitCode, text.ToString());
    }

    // MARK: Recycle Bin

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOp
    {
        public IntPtr Window;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        public int Aborted;
        public IntPtr Mappings;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOp op);

    private static bool Recycle(IEnumerable<string> files)
    {
        const uint delete = 3;
        const ushort allowUndo = 0x40, noConfirmation = 0x10, silent = 0x4, noErrorUi = 0x400;
        var op = new ShFileOp
        {
            Func = delete, From = string.Join('\0', files.Select(Path.GetFullPath)) + "\0\0",
            Flags = allowUndo | noConfirmation | silent | noErrorUi,
        };
        return SHFileOperation(ref op) == 0 && op.Aborted == 0;
    }

    /// `KestrelLab.exe --shrink <game file> <system> <report.txt>`: shrinks one disc image as the game page would (the
    /// original to the Recycle Bin) and writes what happened.
    public static int Command(string path, string system, string report)
    {
        var lines = new List<string>();
        if (GameSystems.FromRawValue(system) is not { } parsed) { File.WriteAllText(report, "unknown system " + system); return 2; }
        var (plan, reason) = For(Path.GetFullPath(path), parsed);
        if (plan == null) { lines.Add("not offered: " + reason); File.WriteAllLines(report, lines); return 1; }
        lines.Add($"plan: {plan.Name} ({plan.Format}) to {plan.Output}; inputs {string.Join(", ", plan.Inputs.Select(Path.GetFileName))}");
        var last = -1;
        var progress = new Progress<double>(p => { var tenth = (int)(p * 10); if (tenth != last) { last = tenth; lock (lines) lines.Add($"progress: {p:P0}"); } });
        var result = RunAsync(plan, progress).GetAwaiter().GetResult();
        lock (lines)
        {
            lines.Add((result.Ok ? "ok: " : "failed: ") + result.Message);
            if (result.NewPath != null) lines.Add("new file: " + result.NewPath);
        }
        File.WriteAllLines(report, lines);
        return result.Ok ? 0 : 1;
    }
}
