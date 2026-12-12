using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;

namespace Kestrel.Models;

/// A shortcut on the desktop that opens Kestrel Lab straight into one game (--play), with the game's cover as its icon.
public static class DesktopShortcut
{
    /// Writes "<game>.lnk" on the desktop, in place of one made before. Returns its path.
    public static string Create(Game game)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Kestrel Lab's own file wasn't found");
        var name = string.Concat(game.DisplayTitle.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (name.Length == 0) name = "Game";
        var desktop = Environment.GetEnvironmentVariable("KESTREL_TEST_DESKTOP") ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var path = Path.Combine(desktop, name + ".lnk");
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(exe);
            link.SetArguments(PlayArguments(game));
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetDescription("Play in Kestrel Lab");
            link.SetIconLocation(Icon(game) ?? exe, 0);
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.ReleaseComObject(link); }
        return path;
    }

    public static string PlayArguments(Game game) => $"--play \"{Path.GetFullPath(game.Path)}\"";

    /// A link to a game that isn't a file, for the taskbar menu (JumpList), with the game's name as its title.
    internal static object Link(Game game, string arguments)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Kestrel Lab's own file wasn't found");
        var shell = new ShellLink();
        var link = (IShellLinkW)shell;
        link.SetPath(exe);
        link.SetArguments(arguments);
        link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
        link.SetDescription("Play in Kestrel Lab");
        link.SetIconLocation(KeptIcon(game) ?? exe, 0);
        var title = new PropertyKey { Format = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), Id = 2 };
        var value = new PropertyText { Type = 31 /* VT_LPWSTR */, Text = Marshal.StringToCoTaskMemUni(game.DisplayTitle) };
        try
        {
            var store = (IPropertyStore)shell;
            store.SetValue(ref title, ref value);
            store.Commit();
        }
        finally { Marshal.FreeCoTaskMem(value.Text); }
        return shell;
    }

    /// The cover's icon made before, unless the cover is newer.
    private static string? KeptIcon(Game game)
    {
        var file = Path.Combine(AppPaths.Root, "Shortcuts", game.Id.ToString().ToUpperInvariant() + ".ico");
        return File.Exists(file) && CoverArt.PathFor(game) is string cover && File.GetLastWriteTimeUtc(file) >= File.GetLastWriteTimeUtc(cover) ? file : Icon(game);
    }

    /// The cover as a 256-pixel icon (a PNG inside an .ico); null without a cover.
    private static string? Icon(Game game)
    {
        try
        {
            if (CoverArt.PathFor(game) is not string cover) return null;
            using var art = new Bitmap(cover);
            // All of the cover, as large as fits; the rest stays clear.
            var fit = 256.0 / Math.Max(art.Size.Width, art.Size.Height);
            var shown = new Size(art.Size.Width * fit, art.Size.Height * fit);
            using var target = new RenderTargetBitmap(new PixelSize(256, 256));
            using (var context = target.CreateDrawingContext())
                context.DrawImage(art, new Rect(art.Size), new Rect(new Point((256 - shown.Width) / 2, (256 - shown.Height) / 2), shown));
            using var png = new MemoryStream();
            target.Save(png);
            var file = Path.Combine(AppPaths.Ensure(Path.Combine(AppPaths.Root, "Shortcuts")), game.Id.ToString().ToUpperInvariant() + ".ico");
            using var icon = new BinaryWriter(File.Create(file));
            icon.Write((ushort)0); icon.Write((ushort)1); icon.Write((ushort)1);   // an icon, one picture
            icon.Write((byte)0); icon.Write((byte)0); icon.Write((byte)0); icon.Write((byte)0);   // 256 x 256
            icon.Write((ushort)1); icon.Write((ushort)32);
            icon.Write((uint)png.Length); icon.Write((uint)22);
            icon.Write(png.ToArray());
            return file;
        }
        catch (Exception error) { Log.Write("shortcut icon: " + error.Message); return null; }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    internal interface IShellLinkW
    {
        void GetPath(IntPtr file, int size, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory(IntPtr text, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetArguments(IntPtr text, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(IntPtr text, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string text, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string text, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string text);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    /// A PROPVARIANT holding text (24 bytes on 64-bit Windows).
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyText { public ushort Type, R1, R2, R3; public IntPtr Text, Rest; }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropertyText value);
        void SetValue(ref PropertyKey key, ref PropertyText value);
        void Commit();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string path, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetCurFile(out IntPtr path);
    }
}
