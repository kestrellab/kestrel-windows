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
            link.SetArguments($"--play \"{Path.GetFullPath(game.Path)}\"");
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetDescription("Play in Kestrel Lab");
            link.SetIconLocation(Icon(game) ?? exe, 0);
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.ReleaseComObject(link); }
        return path;
    }

    /// The cover's middle square as a 256-pixel icon (a PNG inside an .ico); null without a cover.
    private static string? Icon(Game game)
    {
        try
        {
            if (CoverArt.PathFor(game) is not string cover) return null;
            using var art = new Bitmap(cover);
            var side = Math.Min(art.PixelSize.Width, art.PixelSize.Height);
            var from = new Rect((art.PixelSize.Width - side) / 2.0, (art.PixelSize.Height - side) / 2.0, side, side);
            // DrawImage takes its source in the picture's own units, which follow its DPI.
            var scale = art.Size.Width / art.PixelSize.Width;
            using var target = new RenderTargetBitmap(new PixelSize(256, 256));
            using (var context = target.CreateDrawingContext())
                context.DrawImage(art, new Rect(from.X * scale, from.Y * scale, from.Width * scale, from.Height * scale), new Rect(0, 0, 256, 256));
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
    private interface IShellLinkW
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
