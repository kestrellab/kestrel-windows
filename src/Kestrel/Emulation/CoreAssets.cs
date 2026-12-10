namespace Kestrel.Emulation;

/// Support files a core reads from the system folder (Dolphin's Sys, PPSSPP's fonts and flash0), shipped beside it as
/// cores/<core>_assets (iOS LibretroCore.Kind.bundledAssets). Copied into the System folder when the shipped set is
/// newer than the copy there; files the player changed or added there are kept unless the shipped set replaces them.
public static class CoreAssets
{
    public static void Install(string corePath, string systemFolder)
    {
        var assets = Path.Combine(Path.GetDirectoryName(corePath)!, Path.GetFileNameWithoutExtension(corePath) + "_assets");
        if (!Directory.Exists(assets)) return;
        var stamp = Path.Combine(systemFolder, "." + Path.GetFileName(assets) + ".stamp");
        var shipped = Directory.GetLastWriteTimeUtc(assets).Ticks.ToString() + ":" + Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories).Count();
        if (File.Exists(stamp) && File.ReadAllText(stamp) == shipped) return;
        foreach (var file in Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(systemFolder, Path.GetRelativePath(assets, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var source = new FileInfo(file);
            var existing = new FileInfo(target);
            if (!existing.Exists || existing.Length != source.Length || existing.LastWriteTimeUtc < source.LastWriteTimeUtc)
                source.CopyTo(target, overwrite: true);
        }
        File.WriteAllText(stamp, shipped);
    }
}
