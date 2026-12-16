using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Kestrel.Models;

/// A PDF's pages as pictures, drawn by Windows' own PDF renderer (Windows.Data.Pdf, in every Windows 10 and 11), for the
/// manual reader. Called through its WinRT interfaces directly, so the app needs no PDF library and no Windows SDK
/// projection. Every call runs on one worker thread of its own (WinRT in the multithreaded apartment); a page is drawn
/// as a PNG into the data folder's cache, read back and deleted.
public sealed unsafe class PdfPages : IDisposable
{
    // Interface IDs from the Windows SDK's windows.data.pdf.h, windows.foundation.h and windows.storage.streams.h.
    private static readonly Guid PdfDocumentStatics = new("433A0B5F-C007-4788-90F2-08143D922599");
    private static readonly Guid PdfPageRenderOptions = new("3C98056F-B7CF-4C29-9A04-52D90267F425");
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static readonly Guid RandomAccessStream = new("905A0FE1-BC53-11DF-8C49-001E4FC686DA");
    private static readonly Guid Closable = new("30D5A829-7FA4-4026-83BB-D75BAE4EA99E");

    [DllImport("combase.dll")] private static extern int RoInitialize(int type);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll")] private static extern int RoActivateInstance(IntPtr classId, out IntPtr instance);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string source, int length, out IntPtr text);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr text);
    [DllImport("shcore.dll", CharSet = CharSet.Unicode)] private static extern int CreateRandomAccessStreamOnFile(string path, int accessMode, ref Guid iid, out IntPtr stream);

    private IntPtr _document;
    public int Count { get; private set; }

    private PdfPages() { }

    /// Opens a PDF; throws when Windows can't read it.
    public static Task<PdfPages> OpenAsync(string path) => Run(() =>
    {
        var pages = new PdfPages();
        IntPtr stream = 0, statics = 0, operation = 0;
        try
        {
            var streamId = RandomAccessStream;
            Check(CreateRandomAccessStreamOnFile(path, 0, ref streamId, out stream));
            statics = Factory("Windows.Data.Pdf.PdfDocument", PdfDocumentStatics);
            // IPdfDocumentStatics.LoadFromStreamAsync (after IInspectable's six, LoadFromFileAsync and its password form).
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(statics, 8))(statics, stream, &operation));
            Wait(operation);
            IntPtr document;
            // IAsyncOperation<PdfDocument>.GetResults.
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(operation, 8))(operation, &document));
            pages._document = document;
            uint count;
            // IPdfDocument.get_PageCount.
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(document, 7))(document, &count));
            pages.Count = (int)count;
            return pages;
        }
        finally
        {
            Release(operation);
            Release(statics);
            Release(stream);
        }
    });

    /// Windows.UI.Color, as WinRT passes it: alpha, red, green, blue.
    [StructLayout(LayoutKind.Sequential)]
    private struct WinColor { public byte A, R, G, B; }

    /// One page as a PNG `width` pixels across (its height in proportion); null when it couldn't be drawn. `transparent`
    /// leaves the page's own see-through parts clear instead of on white (skin artwork, SkinImages).
    public Task<byte[]?> RenderAsync(int index, int width, bool transparent = false) => Run<byte[]?>(() =>
    {
        if (_document == 0 || index < 0 || index >= Count) return null;
        var file = Path.Combine(AppPaths.Ensure(Path.Combine(AppPaths.Root, "Cache", "Manual")), Guid.NewGuid().ToString("N") + ".png");
        IntPtr page = 0, stream = 0, inspectable = 0, options = 0, action = 0;
        try
        {
            // IPdfDocument.GetPage.
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(_document, 6))(_document, (uint)index, &page));
            File.WriteAllBytes(file, Array.Empty<byte>());
            var streamId = RandomAccessStream;
            Check(CreateRandomAccessStreamOnFile(file, 1, ref streamId, out stream));
            var name = HString("Windows.Data.Pdf.PdfPageRenderOptions");
            try { Check(RoActivateInstance(name, out inspectable)); }
            finally { WindowsDeleteString(name); }
            options = Query(inspectable, PdfPageRenderOptions);
            // IPdfPageRenderOptions.put_DestinationWidth (the default encoder is PNG, on white).
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(options, 9))(options, (uint)Math.Clamp(width, 64, 4096)));
            // IPdfPageRenderOptions.put_BackgroundColor (after the source rect's and the destination size's get and put).
            if (transparent) Check(((delegate* unmanaged[Stdcall]<IntPtr, WinColor, int>)Slot(options, 13))(options, default));
            // IPdfPage.RenderWithOptionsToStreamAsync.
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Slot(page, 7))(page, stream, options, &action));
            Wait(action);
            // IClosable.Close: the PNG is all on disk before it's read.
            var closable = Query(stream, Closable);
            try { ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(closable, 6))(closable); }
            finally { Release(closable); }
            Release(stream);
            stream = 0;
            var png = File.ReadAllBytes(file);
            return png.Length > 0 ? png : null;
        }
        catch (Exception error)
        {
            Log.Write($"manual: page {index + 1}: {error.Message}");
            return null;
        }
        finally
        {
            Release(action);
            Release(options);
            Release(inspectable);
            Release(stream);
            Release(page);
            try { File.Delete(file); } catch (Exception) { }
        }
    });

    public void Dispose()
    {
        var document = _document;
        _document = 0;
        if (document != 0) _ = Run(() => { Release(document); return 0; });
    }

    // MARK: WinRT by hand

    private static IntPtr Slot(IntPtr instance, int index) => (*(IntPtr**)instance)[index];

    private static void Release(IntPtr instance)
    {
        if (instance != 0) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(instance, 2))(instance);
    }

    private static IntPtr Query(IntPtr instance, Guid iid)
    {
        IntPtr result;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(instance, 0))(instance, &iid, &result));
        return result;
    }

    private static IntPtr HString(string text)
    {
        Check(WindowsCreateString(text, text.Length, out var handle));
        return handle;
    }

    private static IntPtr Factory(string className, Guid iid)
    {
        var name = HString(className);
        try
        {
            Check(RoGetActivationFactory(name, ref iid, out var factory));
            return factory;
        }
        finally { WindowsDeleteString(name); }
    }

    /// Waits for an IAsyncOperation or IAsyncAction to finish (IAsyncInfo.Status), at most 30 seconds.
    private static void Wait(IntPtr operation)
    {
        var info = Query(operation, AsyncInfo);
        try
        {
            var started = Environment.TickCount64;
            while (true)
            {
                int status;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(info, 7))(info, &status));
                if (status == 1) return;
                if (status == 2) throw new InvalidOperationException("Windows stopped reading the PDF.");
                if (status == 3)
                {
                    int error;
                    Check(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(info, 8))(info, &error));
                    Check(error);
                    throw new InvalidOperationException("Windows couldn't read the PDF.");
                }
                if (Environment.TickCount64 - started > 30_000) throw new TimeoutException("Windows took too long to read the PDF.");
                Thread.Sleep(2);
            }
        }
        finally { Release(info); }
    }

    private static void Check(int result)
    {
        if (result < 0) Marshal.ThrowExceptionForHR(result);
    }

    // MARK: The worker thread

    private static readonly BlockingCollection<Action> Work = new();
    private static Thread? _worker;

    private static Task<T> Run<T>(Func<T> job)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Work)
        {
            if (_worker == null)
            {
                _worker = new Thread(() =>
                {
                    RoInitialize(1); // multithreaded
                    foreach (var next in Work.GetConsumingEnumerable()) next();
                }) { IsBackground = true, Name = "Manual pages" };
                _worker.Start();
            }
        }
        Work.Add(() =>
        {
            try { done.SetResult(job()); }
            catch (Exception error) { done.SetException(error); }
        });
        return done.Task;
    }
}
