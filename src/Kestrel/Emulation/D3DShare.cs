using System.Runtime.InteropServices;

namespace Kestrel.Emulation;

/// The few Direct3D 11 calls the GPU presenter needs, by COM vtable (no wrapper library): a device on the same graphics
/// card as the window's compositor, and shareable textures with a keyed mutex that the compositor opens by handle.
internal static unsafe class D3DShare
{
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(Guid* iid, IntPtr* factory);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        int* levels, uint levelCount, uint sdkVersion, IntPtr* device, int* level, IntPtr* context);

    private static Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static Guid IidDxgiResource = new("035f3ab4-482e-4e50-b41f-8a7f8bd8960b");
    private static Guid IidKeyedMutex = new("9d8e1289-d7b3-465f-8126-250e349af85d");

    private static void** Vtbl(IntPtr com) => *(void***)com;

    public static void Release(IntPtr com)
    {
        if (com != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vtbl(com)[2])(com);
    }

    private static IntPtr Query(IntPtr com, Guid iid)
    {
        IntPtr result;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vtbl(com)[0])(com, &iid, &result);
        return hr < 0 ? IntPtr.Zero : result;
    }

    /// A device on the adapter with this LUID (the compositor's), or the default adapter when `luid` is null.
    public static IntPtr CreateDevice(byte[]? luid)
    {
        var adapter = IntPtr.Zero;
        if (luid is { Length: 8 })
        {
            var iid = IidFactory1;
            IntPtr factory;
            if (CreateDXGIFactory1(&iid, &factory) >= 0)
            {
                var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vtbl(factory)[12];
                var desc = stackalloc byte[512];
                for (uint i = 0; adapter == IntPtr.Zero; i++)
                {
                    IntPtr candidate;
                    if (enumAdapters1(factory, i, &candidate) < 0) break;
                    // IDXGIAdapter1::GetDesc1; DXGI_ADAPTER_DESC1.AdapterLuid is at byte 296.
                    if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vtbl(candidate)[10])(candidate, desc) >= 0
                        && new ReadOnlySpan<byte>(desc + 296, 8).SequenceEqual(luid))
                        adapter = candidate;
                    else Release(candidate);
                }
                Release(factory);
            }
        }
        IntPtr device, context;
        int level;
        const uint BgraSupport = 0x20, SdkVersion = 7;
        var hr = D3D11CreateDevice(adapter, adapter == IntPtr.Zero ? 1 /* hardware */ : 0 /* unknown: the adapter's */,
            IntPtr.Zero, BgraSupport, null, 0, SdkVersion, &device, &level, &context);
        Release(adapter);
        if (hr < 0) return IntPtr.Zero;
        Release(context); // only the device is used; the immediate context stays alive with it
        return device;
    }

    /// The LUID of the first adapter DXGI lists (the one Direct3D and the window's compositor use by default), or null.
    public static byte[]? DefaultAdapterLuid()
    {
        try
        {
            var iid = IidFactory1;
            IntPtr factory;
            if (CreateDXGIFactory1(&iid, &factory) < 0) return null;
            try
            {
                IntPtr adapter;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vtbl(factory)[12])(factory, 0, &adapter) < 0) return null;
                var desc = stackalloc byte[512];
                var ok = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vtbl(adapter)[10])(adapter, desc) >= 0;
                Release(adapter);
                return ok ? new ReadOnlySpan<byte>(desc + 296, 8).ToArray() : null;
            }
            finally { Release(factory); }
        }
        catch (Exception) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Texture2DDesc
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccessFlags, MiscFlags;
    }

    /// An RGBA8 texture the compositor can open (a legacy global share handle) with its keyed mutex.
    public static bool CreateSharedTexture(IntPtr device, int width, int height, out IntPtr texture, out IntPtr mutex, out IntPtr handle)
    {
        texture = mutex = handle = IntPtr.Zero;
        var desc = new Texture2DDesc
        {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = 28 /* R8G8B8A8_UNORM */,
            SampleCount = 1, Usage = 0, BindFlags = 0x20 | 0x8 /* render target, shader resource */, MiscFlags = 0x100 /* shared keyed mutex */,
        };
        IntPtr created;
        if (((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vtbl(device)[5])(device, &desc, IntPtr.Zero, &created) < 0)
            return false;
        var resource = Query(created, IidDxgiResource);
        var keyed = Query(created, IidKeyedMutex);
        IntPtr shared = IntPtr.Zero;
        var ok = resource != IntPtr.Zero && keyed != IntPtr.Zero
            && ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vtbl(resource)[8])(resource, &shared) >= 0 && shared != IntPtr.Zero;
        Release(resource);
        if (!ok) { Release(keyed); Release(created); return false; }
        texture = created;
        mutex = keyed;
        handle = shared;
        return true;
    }

    /// IDXGIKeyedMutex::AcquireSync: true when this side now owns the texture.
    public static bool Acquire(IntPtr mutex, ulong key, uint milliseconds) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, ulong, uint, int>)Vtbl(mutex)[8])(mutex, key, milliseconds) == 0;

    public static void ReleaseSync(IntPtr mutex, ulong key) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, ulong, int>)Vtbl(mutex)[9])(mutex, key);
}
