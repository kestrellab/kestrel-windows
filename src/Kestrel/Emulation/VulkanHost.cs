using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Kestrel.Emulation;

/// Vulkan for cores that draw with it (libretro RETRO_HW_CONTEXT_VULKAN), the counterpart of GlContext: the frontend side
/// of libretro_vulkan.h, as RetroArch's Vulkan driver does it. The instance comes from the system's Vulkan loader
/// (vulkan-1.dll, which comes with the graphics driver; loaded at run time, never shipped), the device from the core
/// through its negotiation interface (create_device2, or create_device), on the graphics card the window's compositor
/// uses. The core hands over an image each frame (set_image); it is copied on the graphics card into a Direct3D 11
/// texture shared with the window (GpuPresenter, imported here through VK_KHR_external_memory_win32), or read back to
/// the CPU when that can't be done.
///
/// Everything here runs on the emulation thread, except the interface callbacks, which a core may also call from its
/// own threads (they only record what they're given, under a lock).
public sealed unsafe class VulkanHost : IDisposable
{
    // MARK: vulkan_core.h

    private const int StructApplicationInfo = 0, StructInstanceCreateInfo = 1, StructDeviceQueueCreateInfo = 2,
        StructDeviceCreateInfo = 3, StructSubmitInfo = 4, StructMemoryAllocateInfo = 5, StructMappedMemoryRange = 6,
        StructFenceCreateInfo = 8, StructBufferCreateInfo = 12, StructImageCreateInfo = 14, StructCommandPoolCreateInfo = 39,
        StructCommandBufferAllocateInfo = 40, StructCommandBufferBeginInfo = 42, StructImageMemoryBarrier = 45,
        StructMemoryBarrier = 46, StructWin32SurfaceCreateInfo = 1000009000, StructPhysicalDeviceProperties2 = 1000059001,
        StructImageFormatProperties2 = 1000059003, StructPhysicalDeviceImageFormatInfo2 = 1000059004,
        StructPhysicalDeviceExternalImageFormatInfo = 1000071000, StructExternalImageFormatProperties = 1000071001,
        StructPhysicalDeviceIdProperties = 1000071004, StructExternalMemoryImageCreateInfo = 1000072001,
        StructImportMemoryWin32HandleInfo = 1000073000, StructMemoryWin32HandleProperties = 1000073002,
        StructKeyedMutexAcquireReleaseInfo = 1000075000, StructMemoryDedicatedRequirements = 1000127000,
        StructMemoryDedicatedAllocateInfo = 1000127001, StructImageMemoryRequirementsInfo2 = 1000146001,
        StructMemoryRequirements2 = 1000146003;

    private const int Success = 0, Timeout = 2;
    private const uint QueueFamilyIgnored = ~0u, QueueFamilyExternal = ~0u - 1;
    private const int LayoutUndefined = 0, LayoutGeneral = 1, LayoutShaderReadOnly = 5, LayoutTransferSrc = 6, LayoutTransferDst = 7;
    private const uint AccessShaderRead = 0x20, AccessShaderWrite = 0x40, AccessColorWrite = 0x100, AccessTransferRead = 0x800,
        AccessTransferWrite = 0x1000, AccessHostRead = 0x2000, AccessMemoryRead = 0x8000, AccessMemoryWrite = 0x10000;
    private const uint StageTop = 0x1, StageTransfer = 0x1000, StageHost = 0x4000, StageAllCommands = 0x10000;
    private const int FormatR8G8B8A8 = 37, FormatB8G8R8A8 = 44;
    private const uint UsageTransferSrc = 0x1, UsageTransferDst = 0x2, UsageSampled = 0x4, UsageColorAttachment = 0x10;
    private const uint MemoryDeviceLocal = 0x1, MemoryHostVisible = 0x2, MemoryHostCoherent = 0x4, MemoryHostCached = 0x8;
    private const uint AspectColor = 0x1, QueueGraphics = 0x1;
    private const uint HandleD3D11TextureKmt = 0x10, ExternalMemoryImportable = 0x4;
    private static readonly uint ApiVersion11 = MakeVersion(1, 1, 0);
    private static uint MakeVersion(uint major, uint minor, uint patch) => (major << 22) | (minor << 12) | patch;

    [StructLayout(LayoutKind.Sequential)] private struct ApplicationInfo { public int SType; public void* Next; public byte* ApplicationName; public uint ApplicationVersion; public byte* EngineName; public uint EngineVersion; public uint ApiVersion; }
    [StructLayout(LayoutKind.Sequential)] private struct InstanceCreateInfo { public int SType; public void* Next; public uint Flags; public ApplicationInfo* App; public uint LayerCount; public byte** Layers; public uint ExtensionCount; public byte** Extensions; }
    [StructLayout(LayoutKind.Sequential)] private struct DeviceQueueCreateInfo { public int SType; public void* Next; public uint Flags; public uint Family; public uint Count; public float* Priorities; }
    [StructLayout(LayoutKind.Sequential)] private struct DeviceCreateInfo { public int SType; public void* Next; public uint Flags; public uint QueueCount; public DeviceQueueCreateInfo* Queues; public uint LayerCount; public byte** Layers; public uint ExtensionCount; public byte** Extensions; public void* Features; }
    [StructLayout(LayoutKind.Sequential)] private struct CommandPoolCreateInfo { public int SType; public void* Next; public uint Flags; public uint Family; }
    [StructLayout(LayoutKind.Sequential)] private struct CommandBufferAllocateInfo { public int SType; public void* Next; public ulong Pool; public int Level; public uint Count; }
    [StructLayout(LayoutKind.Sequential)] private struct CommandBufferBeginInfo { public int SType; public void* Next; public uint Flags; public void* Inheritance; }
    [StructLayout(LayoutKind.Sequential)] private struct FenceCreateInfo { public int SType; public void* Next; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct SubmitInfo { public int SType; public void* Next; public uint WaitCount; public ulong* WaitSemaphores; public uint* WaitStages; public uint CommandCount; public IntPtr* Commands; public uint SignalCount; public ulong* SignalSemaphores; }
    [StructLayout(LayoutKind.Sequential)] private struct SubresourceRange { public uint Aspect, BaseMip, MipCount, BaseLayer, LayerCount; }
    [StructLayout(LayoutKind.Sequential)] private struct ImageMemoryBarrier { public int SType; public void* Next; public uint SrcAccess, DstAccess; public int OldLayout, NewLayout; public uint SrcFamily, DstFamily; public ulong Image; public SubresourceRange Range; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryBarrier { public int SType; public void* Next; public uint SrcAccess, DstAccess; }
    [StructLayout(LayoutKind.Sequential)] private struct SubresourceLayers { public uint Aspect, Mip, BaseLayer, LayerCount; }
    [StructLayout(LayoutKind.Sequential)] private struct Offset3D { public int X, Y, Z; }
    [StructLayout(LayoutKind.Sequential)] private struct ImageBlit { public SubresourceLayers Src; public Offset3D Src0, Src1; public SubresourceLayers Dst; public Offset3D Dst0, Dst1; }
    [StructLayout(LayoutKind.Sequential)] private struct BufferImageCopy { public ulong Offset; public uint RowLength, ImageHeight; public SubresourceLayers Sub; public Offset3D ImageOffset; public uint Width, Height, Depth; }
    [StructLayout(LayoutKind.Sequential)] private struct ImageCreateInfo { public int SType; public void* Next; public uint Flags; public int ImageType; public int Format; public uint Width, Height, Depth, MipLevels, ArrayLayers, Samples; public int Tiling; public uint Usage; public int Sharing; public uint FamilyCount; public uint* Families; public int InitialLayout; }
    [StructLayout(LayoutKind.Sequential)] private struct ExternalMemoryImageCreateInfo { public int SType; public void* Next; public uint HandleTypes; }
    [StructLayout(LayoutKind.Sequential)] private struct BufferCreateInfo { public int SType; public void* Next; public uint Flags; public ulong Size; public uint Usage; public int Sharing; public uint FamilyCount; public uint* Families; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryRequirements { public ulong Size, Alignment; public uint TypeBits; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryRequirements2 { public int SType; public void* Next; public MemoryRequirements Requirements; }
    [StructLayout(LayoutKind.Sequential)] private struct ImageMemoryRequirementsInfo2 { public int SType; public void* Next; public ulong Image; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryDedicatedRequirements { public int SType; public void* Next; public uint Prefers, Requires; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryAllocateInfo { public int SType; public void* Next; public ulong Size; public uint TypeIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryDedicatedAllocateInfo { public int SType; public void* Next; public ulong Image, Buffer; }
    [StructLayout(LayoutKind.Sequential)] private struct ImportMemoryWin32HandleInfo { public int SType; public void* Next; public uint HandleType; public IntPtr Handle; public IntPtr Name; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryWin32HandleProperties { public int SType; public void* Next; public uint TypeBits; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyedMutexInfo { public int SType; public void* Next; public uint AcquireCount; public ulong* AcquireSyncs; public ulong* AcquireKeys; public uint* AcquireTimeouts; public uint ReleaseCount; public ulong* ReleaseSyncs; public ulong* ReleaseKeys; }
    [StructLayout(LayoutKind.Sequential)] private struct Win32SurfaceCreateInfo { public int SType; public void* Next; public uint Flags; public IntPtr Instance; public IntPtr Window; }
    [StructLayout(LayoutKind.Sequential)] private struct PhysicalDeviceImageFormatInfo2 { public int SType; public void* Next; public int Format, Type, Tiling; public uint Usage, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct PhysicalDeviceExternalImageFormatInfo { public int SType; public void* Next; public uint HandleType; }
    [StructLayout(LayoutKind.Sequential)] private struct ImageFormatProperties2 { public int SType; public void* Next; public uint MaxWidth, MaxHeight, MaxDepth, MaxMips, MaxLayers, Samples; public ulong MaxResourceSize; }
    [StructLayout(LayoutKind.Sequential)] private struct ExternalImageFormatProperties { public int SType; public void* Next; public uint Features, ExportFrom, Compatible; }
    [StructLayout(LayoutKind.Sequential)] private struct MappedMemoryRange { public int SType; public void* Next; public ulong Memory, Offset, Size; }
    [StructLayout(LayoutKind.Sequential)] private struct IdProperties { public int SType; public void* Next; public fixed byte DeviceUuid[16]; public fixed byte DriverUuid[16]; public fixed byte Luid[8]; public uint NodeMask, LuidValid; }

    // MARK: libretro_vulkan.h

    /// struct retro_vulkan_context: what create_device fills in.
    [StructLayout(LayoutKind.Sequential)] private struct RetroContext { public IntPtr Gpu, Device, Queue; public uint QueueFamily; public IntPtr PresentationQueue; public uint PresentationFamily; }

    /// struct retro_hw_render_interface_vulkan (version 5), handed to the core by GET_HW_RENDER_INTERFACE.
    [StructLayout(LayoutKind.Sequential)]
    private struct RenderInterface
    {
        public uint Type, Version;
        public IntPtr Handle, Instance, Gpu, Device, GetDeviceProcAddr, GetInstanceProcAddr, Queue;
        public uint QueueIndex;
        public IntPtr SetImage, GetSyncIndex, GetSyncIndexMask, SetCommandBuffers, WaitSyncIndex, LockQueue, UnlockQueue, SetSignalSemaphore;
    }

    // MARK: The loader

    private static IntPtr _loader;
    private static delegate* unmanaged<IntPtr, byte*, IntPtr> _getInstanceProcAddr;

    private static bool LoadLoader(out string? why)
    {
        why = null;
        if (_getInstanceProcAddr != null) return true;
        if (!NativeLibrary.TryLoad("vulkan-1.dll", typeof(VulkanHost).Assembly, DllImportSearchPath.System32, out _loader))
        {
            why = "no Vulkan driver (vulkan-1.dll isn't installed)";
            return false;
        }
        if (!NativeLibrary.TryGetExport(_loader, "vkGetInstanceProcAddr", out var address))
        {
            why = "vulkan-1.dll has no vkGetInstanceProcAddr";
            return false;
        }
        _getInstanceProcAddr = (delegate* unmanaged<IntPtr, byte*, IntPtr>)address;
        return true;
    }

    private static IntPtr Proc(IntPtr instance, string name)
    {
        var bytes = Encoding.ASCII.GetBytes(name + "\0");
        fixed (byte* text = bytes) return _getInstanceProcAddr(instance, text);
    }

    private static string? _unavailable;
    private static bool _probed;
    private static readonly object ProbeLock = new();

    /// Why Vulkan can't be used on this PC (no driver, no device with a graphics queue), or null when it can. Found out
    /// once, the first time a game asks for Vulkan, so a PC that never does never loads vulkan-1.dll.
    public static string? Unavailable
    {
        get
        {
            lock (ProbeLock)
            {
                if (_probed) return _unavailable;
                _probed = true;
                try
                {
                    var host = new VulkanHost();
                    try
                    {
                        if (!LoadLoader(out var why) || !host.CreateInstance(null, IntPtr.Zero, out why) || !host.PickDevice(D3DShare.DefaultAdapterLuid(), out why))
                            _unavailable = why;
                        else Models.Log.Write($"vulkan: {host._gpuName}, Vulkan {VersionText(host._gpuApiVersion)}");
                    }
                    finally { host.Dispose(); }
                }
                catch (Exception error) { _unavailable = error.Message; }
                if (_unavailable != null) Models.Log.Write("vulkan: unavailable, " + _unavailable);
                return _unavailable;
            }
        }
    }

    private static string VersionText(uint version) => $"{version >> 22}.{(version >> 12) & 0x3FF}.{version & 0xFFF}";

    // MARK: State

    /// The host of the core that runs (one at a time, as LibretroCore's callbacks are), for the C callbacks.
    private static VulkanHost? _active;

    private readonly List<IntPtr> _strings = new();
    private IntPtr _instance, _gpu, _device, _queue;
    private uint _family, _gpuApiVersion;
    private string _gpuName = "";
    private byte[]? _gpuLuid;
    private ulong _surface;
    private IntPtr _window;
    private bool _ownInstance = true, _deviceReady;
    private delegate* unmanaged<void> _destroyDevice;
    private readonly HashSet<string> _instanceExtensions = new(), _deviceExtensions = new();
    private RenderInterface* _interface;
    private IntPtr _queueLock;

    /// How many images the core keeps (get_sync_index_mask), and which one this frame is.
    private const int SyncCount = 3;
    private volatile int _syncIndex;
    private readonly ulong[] _frameFences = new ulong[SyncCount];
    private readonly bool[] _frameFenceSubmitted = new bool[SyncCount];

    // What the core handed over this frame (set_image and friends), guarded by _pendingLock.
    private readonly object _pendingLock = new();
    private byte* _image;
    private uint _imageFamily = QueueFamilyIgnored;
    private readonly List<ulong> _waitSemaphores = new();
    private readonly List<IntPtr> _coreCommands = new();
    private ulong _signalSemaphore;

    // Command buffers of this host's own copies, each with its fence.
    private const int SlotCount = 4;
    private ulong _commandPool;
    private readonly IntPtr[] _slotCommands = new IntPtr[SlotCount];
    private readonly ulong[] _slotFences = new ulong[SlotCount];
    private readonly bool[] _slotSubmitted = new bool[SlotCount];
    private int _nextSlot;

    /// The window's textures can be imported (the device has VK_KHR_external_memory_win32), and their keyed mutex taken
    /// on the GPU (VK_KHR_win32_keyed_mutex; KESTREL_VK_KEYED_MUTEX=0 takes it on the CPU instead, for checking).
    private bool CanImport => _getMemoryWin32HandleProperties != null && _deviceExtensions.Contains("VK_KHR_external_memory_win32");
    public bool UsesKeyedMutex => _deviceExtensions.Contains("VK_KHR_win32_keyed_mutex") && System.Environment.GetEnvironmentVariable("KESTREL_VK_KEYED_MUTEX") != "0";

    /// For the frontend's version of the core's API (SET_HW_RENDER version_major) and the log.
    public uint RequestedApiVersion { get; set; }
    public string Description => $"{_gpuName}, Vulkan {VersionText(_gpuApiVersion)}";

    // MARK: Instance and device functions

    private delegate* unmanaged<IntPtr, void*, void> _destroyInstance;
    private delegate* unmanaged<IntPtr, uint*, IntPtr*, int> _enumeratePhysicalDevices;
    private delegate* unmanaged<IntPtr, byte*, void> _getPhysicalDeviceProperties, _getPhysicalDeviceMemoryProperties, _getPhysicalDeviceFeatures;
    private delegate* unmanaged<IntPtr, void*, void> _getPhysicalDeviceProperties2;
    private delegate* unmanaged<IntPtr, uint*, byte*, void> _getQueueFamilyProperties;
    private delegate* unmanaged<IntPtr, byte*, uint*, byte*, int> _enumerateDeviceExtensions;
    private delegate* unmanaged<IntPtr, void*, void*, int> _getImageFormatProperties2;
    private delegate* unmanaged<IntPtr, DeviceCreateInfo*, void*, IntPtr*, int> _createDevice;
    private delegate* unmanaged<IntPtr, byte*, IntPtr> _getDeviceProcAddr;
    private delegate* unmanaged<IntPtr, Win32SurfaceCreateInfo*, void*, ulong*, int> _createWin32Surface;
    private delegate* unmanaged<IntPtr, ulong, void*, void> _destroySurface;

    private delegate* unmanaged<IntPtr, void*, void> _destroyDeviceFunction;
    private delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void> _getDeviceQueue;
    private delegate* unmanaged<IntPtr, int> _deviceWaitIdle;
    private delegate* unmanaged<IntPtr, uint, SubmitInfo*, ulong, int> _queueSubmit;
    private delegate* unmanaged<IntPtr, CommandPoolCreateInfo*, void*, ulong*, int> _createCommandPool;
    private delegate* unmanaged<IntPtr, ulong, void*, void> _destroyCommandPool;
    private delegate* unmanaged<IntPtr, CommandBufferAllocateInfo*, IntPtr*, int> _allocateCommandBuffers;
    private delegate* unmanaged<IntPtr, uint, int> _resetCommandBuffer;
    private delegate* unmanaged<IntPtr, CommandBufferBeginInfo*, int> _beginCommandBuffer;
    private delegate* unmanaged<IntPtr, int> _endCommandBuffer;
    private delegate* unmanaged<IntPtr, uint, uint, uint, uint, MemoryBarrier*, uint, void*, uint, ImageMemoryBarrier*, void> _cmdPipelineBarrier;
    private delegate* unmanaged<IntPtr, ulong, int, ulong, int, uint, ImageBlit*, int, void> _cmdBlitImage;
    private delegate* unmanaged<IntPtr, ulong, int, ulong, uint, BufferImageCopy*, void> _cmdCopyImageToBuffer;
    private delegate* unmanaged<IntPtr, ulong, int, float*, uint, SubresourceRange*, void> _cmdClearColorImage;
    private delegate* unmanaged<IntPtr, FenceCreateInfo*, void*, ulong*, int> _createFence;
    private delegate* unmanaged<IntPtr, ulong, void*, void> _destroyFence;
    private delegate* unmanaged<IntPtr, uint, ulong*, uint, ulong, int> _waitForFences;
    private delegate* unmanaged<IntPtr, uint, ulong*, int> _resetFences;
    private delegate* unmanaged<IntPtr, ImageCreateInfo*, void*, ulong*, int> _createImage;
    private delegate* unmanaged<IntPtr, ulong, void*, void> _destroyImage;
    private delegate* unmanaged<IntPtr, ulong, MemoryRequirements*, void> _getImageMemoryRequirements;
    private delegate* unmanaged<IntPtr, ImageMemoryRequirementsInfo2*, MemoryRequirements2*, void> _getImageMemoryRequirements2;
    private delegate* unmanaged<IntPtr, MemoryAllocateInfo*, void*, ulong*, int> _allocateMemory;
    private delegate* unmanaged<IntPtr, ulong, void*, void> _freeMemory;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, int> _bindImageMemory, _bindBufferMemory;
    private delegate* unmanaged<IntPtr, BufferCreateInfo*, void*, ulong*, int> _createBuffer;
    private delegate* unmanaged<IntPtr, ulong, void*, void> _destroyBuffer;
    private delegate* unmanaged<IntPtr, ulong, MemoryRequirements*, void> _getBufferMemoryRequirements;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, uint, void**, int> _mapMemory;
    private delegate* unmanaged<IntPtr, ulong, void> _unmapMemory;
    private delegate* unmanaged<IntPtr, uint, MappedMemoryRange*, int> _invalidateMappedMemoryRanges;
    private delegate* unmanaged<IntPtr, uint, IntPtr, MemoryWin32HandleProperties*, int> _getMemoryWin32HandleProperties;

    /// The real vkGetPhysicalDeviceSurfaceCapabilitiesKHR, under SurfaceCapabilities.
    private static delegate* unmanaged<IntPtr, ulong, byte*, int> _realSurfaceCapabilities;

    private IntPtr I(string name) => Proc(_instance, name);

    private IntPtr D(string name)
    {
        var bytes = Encoding.ASCII.GetBytes(name + "\0");
        fixed (byte* text = bytes) return _getDeviceProcAddr(_device, text);
    }

    private void BindInstance()
    {
        IntPtr Need(string name) => I(name) is var p && p != IntPtr.Zero ? p : throw new InvalidOperationException("the Vulkan driver lacks " + name);
        _destroyInstance = (delegate* unmanaged<IntPtr, void*, void>)Need("vkDestroyInstance");
        _enumeratePhysicalDevices = (delegate* unmanaged<IntPtr, uint*, IntPtr*, int>)Need("vkEnumeratePhysicalDevices");
        _getPhysicalDeviceProperties = (delegate* unmanaged<IntPtr, byte*, void>)Need("vkGetPhysicalDeviceProperties");
        _getPhysicalDeviceMemoryProperties = (delegate* unmanaged<IntPtr, byte*, void>)Need("vkGetPhysicalDeviceMemoryProperties");
        _getPhysicalDeviceFeatures = (delegate* unmanaged<IntPtr, byte*, void>)Need("vkGetPhysicalDeviceFeatures");
        _getQueueFamilyProperties = (delegate* unmanaged<IntPtr, uint*, byte*, void>)Need("vkGetPhysicalDeviceQueueFamilyProperties");
        _enumerateDeviceExtensions = (delegate* unmanaged<IntPtr, byte*, uint*, byte*, int>)Need("vkEnumerateDeviceExtensionProperties");
        _createDevice = (delegate* unmanaged<IntPtr, DeviceCreateInfo*, void*, IntPtr*, int>)Need("vkCreateDevice");
        _getDeviceProcAddr = (delegate* unmanaged<IntPtr, byte*, IntPtr>)Need("vkGetDeviceProcAddr");
        var properties2 = I("vkGetPhysicalDeviceProperties2");
        if (properties2 == IntPtr.Zero) properties2 = I("vkGetPhysicalDeviceProperties2KHR");
        _getPhysicalDeviceProperties2 = (delegate* unmanaged<IntPtr, void*, void>)properties2;
        var format2 = I("vkGetPhysicalDeviceImageFormatProperties2");
        if (format2 == IntPtr.Zero) format2 = I("vkGetPhysicalDeviceImageFormatProperties2KHR");
        _getImageFormatProperties2 = (delegate* unmanaged<IntPtr, void*, void*, int>)format2;
        _createWin32Surface = (delegate* unmanaged<IntPtr, Win32SurfaceCreateInfo*, void*, ulong*, int>)I("vkCreateWin32SurfaceKHR");
        _destroySurface = (delegate* unmanaged<IntPtr, ulong, void*, void>)I("vkDestroySurfaceKHR");
    }

    private void BindDevice()
    {
        IntPtr Need(string name) => D(name) is var p && p != IntPtr.Zero ? p : throw new InvalidOperationException("the Vulkan driver lacks " + name);
        _destroyDeviceFunction = (delegate* unmanaged<IntPtr, void*, void>)Need("vkDestroyDevice");
        _getDeviceQueue = (delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Need("vkGetDeviceQueue");
        _deviceWaitIdle = (delegate* unmanaged<IntPtr, int>)Need("vkDeviceWaitIdle");
        _queueSubmit = (delegate* unmanaged<IntPtr, uint, SubmitInfo*, ulong, int>)Need("vkQueueSubmit");
        _createCommandPool = (delegate* unmanaged<IntPtr, CommandPoolCreateInfo*, void*, ulong*, int>)Need("vkCreateCommandPool");
        _destroyCommandPool = (delegate* unmanaged<IntPtr, ulong, void*, void>)Need("vkDestroyCommandPool");
        _allocateCommandBuffers = (delegate* unmanaged<IntPtr, CommandBufferAllocateInfo*, IntPtr*, int>)Need("vkAllocateCommandBuffers");
        _resetCommandBuffer = (delegate* unmanaged<IntPtr, uint, int>)Need("vkResetCommandBuffer");
        _beginCommandBuffer = (delegate* unmanaged<IntPtr, CommandBufferBeginInfo*, int>)Need("vkBeginCommandBuffer");
        _endCommandBuffer = (delegate* unmanaged<IntPtr, int>)Need("vkEndCommandBuffer");
        _cmdPipelineBarrier = (delegate* unmanaged<IntPtr, uint, uint, uint, uint, MemoryBarrier*, uint, void*, uint, ImageMemoryBarrier*, void>)Need("vkCmdPipelineBarrier");
        _cmdBlitImage = (delegate* unmanaged<IntPtr, ulong, int, ulong, int, uint, ImageBlit*, int, void>)Need("vkCmdBlitImage");
        _cmdCopyImageToBuffer = (delegate* unmanaged<IntPtr, ulong, int, ulong, uint, BufferImageCopy*, void>)Need("vkCmdCopyImageToBuffer");
        _cmdClearColorImage = (delegate* unmanaged<IntPtr, ulong, int, float*, uint, SubresourceRange*, void>)Need("vkCmdClearColorImage");
        _createFence = (delegate* unmanaged<IntPtr, FenceCreateInfo*, void*, ulong*, int>)Need("vkCreateFence");
        _destroyFence = (delegate* unmanaged<IntPtr, ulong, void*, void>)Need("vkDestroyFence");
        _waitForFences = (delegate* unmanaged<IntPtr, uint, ulong*, uint, ulong, int>)Need("vkWaitForFences");
        _resetFences = (delegate* unmanaged<IntPtr, uint, ulong*, int>)Need("vkResetFences");
        _createImage = (delegate* unmanaged<IntPtr, ImageCreateInfo*, void*, ulong*, int>)Need("vkCreateImage");
        _destroyImage = (delegate* unmanaged<IntPtr, ulong, void*, void>)Need("vkDestroyImage");
        _getImageMemoryRequirements = (delegate* unmanaged<IntPtr, ulong, MemoryRequirements*, void>)Need("vkGetImageMemoryRequirements");
        var requirements2 = D("vkGetImageMemoryRequirements2");
        if (requirements2 == IntPtr.Zero) requirements2 = D("vkGetImageMemoryRequirements2KHR");
        _getImageMemoryRequirements2 = (delegate* unmanaged<IntPtr, ImageMemoryRequirementsInfo2*, MemoryRequirements2*, void>)requirements2;
        _allocateMemory = (delegate* unmanaged<IntPtr, MemoryAllocateInfo*, void*, ulong*, int>)Need("vkAllocateMemory");
        _freeMemory = (delegate* unmanaged<IntPtr, ulong, void*, void>)Need("vkFreeMemory");
        _bindImageMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, int>)Need("vkBindImageMemory");
        _bindBufferMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, int>)Need("vkBindBufferMemory");
        _createBuffer = (delegate* unmanaged<IntPtr, BufferCreateInfo*, void*, ulong*, int>)Need("vkCreateBuffer");
        _destroyBuffer = (delegate* unmanaged<IntPtr, ulong, void*, void>)Need("vkDestroyBuffer");
        _getBufferMemoryRequirements = (delegate* unmanaged<IntPtr, ulong, MemoryRequirements*, void>)Need("vkGetBufferMemoryRequirements");
        _mapMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, uint, void**, int>)Need("vkMapMemory");
        _unmapMemory = (delegate* unmanaged<IntPtr, ulong, void>)Need("vkUnmapMemory");
        _invalidateMappedMemoryRanges = (delegate* unmanaged<IntPtr, uint, MappedMemoryRange*, int>)Need("vkInvalidateMappedMemoryRanges");
        _getMemoryWin32HandleProperties = _deviceExtensions.Contains("VK_KHR_external_memory_win32")
            ? (delegate* unmanaged<IntPtr, uint, IntPtr, MemoryWin32HandleProperties*, int>)D("vkGetMemoryWin32HandlePropertiesKHR") : null;
    }

    private byte* Utf8(string text)
    {
        var pointer = Marshal.StringToCoTaskMemUTF8(text);
        _strings.Add(pointer);
        return (byte*)pointer;
    }

    private byte** Utf8List(IReadOnlyList<string> names)
    {
        var list = (byte**)Marshal.AllocCoTaskMem(Math.Max(1, names.Count) * sizeof(IntPtr));
        _strings.Add((IntPtr)list);
        for (var i = 0; i < names.Count; i++) list[i] = Utf8(names[i]);
        return list;
    }

    private static string? Read(byte* text) => text == null ? null : Marshal.PtrToStringUTF8((IntPtr)text);

    // MARK: Instance

    /// Instance extensions the host wants: the window surface (Dolphin's swap chain checks one) and what external memory
    /// needs on Vulkan 1.0.
    private static readonly string[] WantedInstanceExtensions =
        { "VK_KHR_surface", "VK_KHR_win32_surface", "VK_KHR_get_physical_device_properties2", "VK_KHR_external_memory_capabilities" };

    /// Device extensions the host wants, when the card has them: importing the window's textures and their keyed mutex.
    private static readonly string[] WantedDeviceExtensions =
    {
        "VK_KHR_get_memory_requirements2", "VK_KHR_dedicated_allocation", "VK_KHR_external_memory", "VK_KHR_external_memory_win32",
        "VK_KHR_win32_keyed_mutex",
    };

    private static List<string> AvailableInstanceExtensions()
    {
        var found = new List<string>();
        var enumerate = (delegate* unmanaged<byte*, uint*, byte*, int>)Proc(IntPtr.Zero, "vkEnumerateInstanceExtensionProperties");
        if (enumerate == null) return found;
        uint count = 0;
        if (enumerate(null, &count, null) != Success || count == 0) return found;
        var properties = new byte[count * 260];
        fixed (byte* data = properties)
        {
            if (enumerate(null, &count, data) < 0) return found;
            for (var i = 0; i < count; i++) found.Add(Read(data + i * 260) ?? "");
        }
        return found;
    }

    /// The instance: the core's create_instance (negotiation v2) if it has one, else the host's own, with the core's
    /// application info. At least Vulkan 1.1 when the loader has it (as RetroArch asks).
    private bool CreateInstance(ApplicationInfo* coreApp, IntPtr createInstance, out string? why)
    {
        why = null;
        var available = AvailableInstanceExtensions();
        var extensions = WantedInstanceExtensions.Where(available.Contains).ToList();
        var loaderVersion = MakeVersion(1, 0, 0);
        var enumerateVersion = (delegate* unmanaged<uint*, int>)Proc(IntPtr.Zero, "vkEnumerateInstanceVersion");
        if (enumerateVersion != null) { uint version; if (enumerateVersion(&version) == Success) loaderVersion = version; }

        var app = new ApplicationInfo { SType = StructApplicationInfo, ApplicationName = Utf8("Kestrel Lab"), EngineName = Utf8("Kestrel Lab"), ApiVersion = MakeVersion(1, 0, 0) };
        if (coreApp != null) app = *coreApp;
        app.ApiVersion = Math.Min(Math.Max(app.ApiVersion, ApiVersion11), Math.Max(loaderVersion, MakeVersion(1, 0, 0)));
        if (loaderVersion < ApiVersion11) app.ApiVersion = MakeVersion(1, 0, 0);

        IntPtr instance;
        if (createInstance != IntPtr.Zero)
        {
            // The core makes it through the host's wrapper, which adds the host's extensions.
            _pendingInstanceExtensions = extensions;
            instance = ((delegate* unmanaged<IntPtr, ApplicationInfo*, IntPtr, void*, IntPtr>)createInstance)(
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr>)&GetInstanceProcAddrHook, &app,
                (IntPtr)(delegate* unmanaged[Cdecl]<void*, InstanceCreateInfo*, IntPtr>)&CreateInstanceWrapper, null);
            if (instance == IntPtr.Zero) { why = "the core couldn't create its Vulkan instance"; return false; }
        }
        else
        {
            var create = (delegate* unmanaged<InstanceCreateInfo*, void*, IntPtr*, int>)Proc(IntPtr.Zero, "vkCreateInstance");
            if (create == null) { why = "the Vulkan loader has no vkCreateInstance"; return false; }
            var info = new InstanceCreateInfo
            {
                SType = StructInstanceCreateInfo, App = &app, ExtensionCount = (uint)extensions.Count, Extensions = Utf8List(extensions),
            };
            var result = create(&info, null, &instance);
            if (result != Success) { why = $"no Vulkan instance (error {result})"; return false; }
            foreach (var name in extensions) _instanceExtensions.Add(name);
        }
        _instance = instance;
        BindInstance();
        return true;
    }

    private List<string> _pendingInstanceExtensions = new();

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr CreateInstanceWrapper(void* opaque, InstanceCreateInfo* info)
    {
        try
        {
            var host = _creating;
            if (host == null || info == null) return IntPtr.Zero;
            var names = new List<string>();
            for (var i = 0; i < info->ExtensionCount; i++) if (Read(info->Extensions[i]) is string name && !names.Contains(name)) names.Add(name);
            foreach (var name in host._pendingInstanceExtensions) if (!names.Contains(name)) names.Add(name);
            var copy = *info;
            copy.ExtensionCount = (uint)names.Count;
            copy.Extensions = host.Utf8List(names);
            var create = (delegate* unmanaged<InstanceCreateInfo*, void*, IntPtr*, int>)Proc(IntPtr.Zero, "vkCreateInstance");
            IntPtr instance;
            if (create(&copy, null, &instance) != Success) return IntPtr.Zero;
            foreach (var name in names) host._instanceExtensions.Add(name);
            return instance;
        }
        catch (Exception error) { Models.Log.Write("vulkan: " + error.Message); return IntPtr.Zero; }
    }

    /// The host being set up, for the wrappers the core calls back during negotiation.
    private static VulkanHost? _creating;

    // MARK: Device

    private uint _graphicsFamily;
    private bool _gpuLuidValid;

    /// The graphics card: the one with this LUID (the window's), else a discrete card, else the first with graphics.
    private bool PickDevice(byte[]? luid, out string? why)
    {
        why = null;
        uint count = 0;
        if (_enumeratePhysicalDevices(_instance, &count, null) != Success || count == 0) { why = "no Vulkan graphics card"; return false; }
        var devices = new IntPtr[count];
        fixed (IntPtr* list = devices) _enumeratePhysicalDevices(_instance, &count, list);
        (IntPtr Gpu, int Score, uint Family, string Name, uint Api, byte[]? Luid) best = default;
        foreach (var gpu in devices.Take((int)count))
        {
            var family = GraphicsFamily(gpu);
            if (family == QueueFamilyIgnored) continue;
            var (name, type, api, own) = Describe(gpu);
            var score = luid != null && own != null && own.AsSpan().SequenceEqual(luid) ? 3 : type == 2 ? 2 : 1;
            if (score > best.Score) best = (gpu, score, family, name, api, own);
        }
        if (best.Gpu == IntPtr.Zero) { why = "no Vulkan graphics card with a graphics queue"; return false; }
        _gpu = best.Gpu;
        _graphicsFamily = best.Family;
        _gpuName = best.Name;
        _gpuApiVersion = best.Api;
        _gpuLuid = best.Luid;
        _gpuLuidValid = best.Luid != null;
        return true;
    }

    private uint GraphicsFamily(IntPtr gpu)
    {
        uint count = 0;
        _getQueueFamilyProperties(gpu, &count, null);
        var families = new byte[Math.Max(1, count) * 24];
        fixed (byte* data = families)
        {
            _getQueueFamilyProperties(gpu, &count, data);
            for (uint i = 0; i < count; i++)
                if ((*(uint*)(data + i * 24) & QueueGraphics) != 0) return i;
        }
        return QueueFamilyIgnored;
    }

    /// A card's name, type (2: discrete), Vulkan version and LUID (null when the driver doesn't give one).
    private (string Name, int Type, uint Api, byte[]? Luid) Describe(IntPtr gpu)
    {
        byte* properties = stackalloc byte[1024];
        _getPhysicalDeviceProperties(gpu, properties);
        var name = Read(properties + 20) ?? "?";
        var type = *(int*)(properties + 16);
        var api = *(uint*)properties;
        byte[]? luid = null;
        if (_getPhysicalDeviceProperties2 != null)
        {
            var id = new IdProperties { SType = StructPhysicalDeviceIdProperties };
            byte* buffer = stackalloc byte[1024];
            new Span<byte>(buffer, 1024).Clear();
            *(int*)buffer = StructPhysicalDeviceProperties2;
            *(void**)(buffer + 8) = &id;
            _getPhysicalDeviceProperties2(gpu, buffer);
            if (id.LuidValid != 0) luid = new ReadOnlySpan<byte>(id.Luid, 8).ToArray();
        }
        return (name, type, api, luid);
    }

    private List<string> DeviceExtensionsOf(IntPtr gpu)
    {
        var found = new List<string>();
        uint count = 0;
        if (_enumerateDeviceExtensions(gpu, null, &count, null) != Success || count == 0) return found;
        var properties = new byte[count * 260];
        fixed (byte* data = properties)
        {
            if (_enumerateDeviceExtensions(gpu, null, &count, data) < 0) return found;
            for (var i = 0; i < count; i++) found.Add(Read(data + i * 260) ?? "");
        }
        return found;
    }

    /// The window the surface belongs to: hidden, never shown. Dolphin builds its swap chain on the surface it is given
    /// (the images are the host's through set_image; only the surface's properties are read).
    private void CreateSurface()
    {
        if (_createWin32Surface == null || !_instanceExtensions.Contains("VK_KHR_win32_surface")) return;
        var module = GetModuleHandleW(null);
        if (!_classRegistered)
        {
            var wc = new WndClass { WndProc = Marshal.GetFunctionPointerForDelegate(KeepWndProc), Instance = module, ClassName = "KestrelLabVulkan" };
            RegisterClassW(ref wc);
            _classRegistered = true;
        }
        _window = CreateWindowExW(0, "KestrelLabVulkan", "Kestrel Lab Vulkan", 0x80000000 /* WS_POPUP, never shown */, 0, 0, 64, 64, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        if (_window == IntPtr.Zero) return;
        var info = new Win32SurfaceCreateInfo { SType = StructWin32SurfaceCreateInfo, Instance = module, Window = _window };
        ulong surface;
        if (_createWin32Surface(_instance, &info, null, &surface) == Success) _surface = surface;
    }

    /// After the core's retro_load_game, before its context_reset: the instance, the card, and the device (the core's
    /// own through `negotiation`, its retro_hw_render_context_negotiation_interface_vulkan, else the host's).
    public bool Start(IntPtr negotiation, out string? why)
    {
        why = null;
        _creating = this;
        try
        {
            if (!LoadLoader(out why)) return false;
            IntPtr getApplicationInfo = 0, createDevice = 0, destroyDevice = 0, createInstance = 0, createDevice2 = 0;
            if (negotiation != IntPtr.Zero && *(uint*)negotiation == 0 /* RETRO_HW_RENDER_CONTEXT_NEGOTIATION_INTERFACE_VULKAN */)
            {
                var version = *(uint*)(negotiation + 4);
                getApplicationInfo = *(IntPtr*)(negotiation + 8);
                createDevice = *(IntPtr*)(negotiation + 16);
                destroyDevice = *(IntPtr*)(negotiation + 24);
                if (version >= 2)
                {
                    createInstance = *(IntPtr*)(negotiation + 32);
                    createDevice2 = *(IntPtr*)(negotiation + 40);
                }
            }
            var app = getApplicationInfo != IntPtr.Zero ? ((delegate* unmanaged<ApplicationInfo*>)getApplicationInfo)() : null;
            if (!CreateInstance(app, createInstance, out why)) return false;
            if (!PickDevice(D3DShare.DefaultAdapterLuid(), out why)) return false;
            CreateSurface();
            if (_surface == 0) Models.Log.Write("vulkan: no window surface; Dolphin shows nothing without one");

            var available = DeviceExtensionsOf(_gpu);
            var wanted = WantedDeviceExtensions.Where(available.Contains).ToList();
            var context = new RetroContext();
            var getProcAddr = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr>)&GetInstanceProcAddrHook;
            bool made;
            if (createDevice2 != IntPtr.Zero)
            {
                _pendingDeviceExtensions = wanted;
                made = ((delegate* unmanaged<RetroContext*, IntPtr, IntPtr, ulong, IntPtr, IntPtr, void*, byte>)createDevice2)(
                    &context, _instance, _gpu, _surface, getProcAddr, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void*, DeviceCreateInfo*, IntPtr>)&CreateDeviceWrapper, null) != 0;
                if (!made) why = "the core couldn't create its Vulkan device";
            }
            else if (createDevice != IntPtr.Zero)
            {
                byte* features = stackalloc byte[256];
                new Span<byte>(features, 256).Clear();
                made = ((delegate* unmanaged<RetroContext*, IntPtr, IntPtr, ulong, IntPtr, byte**, uint, byte**, uint, void*, byte>)createDevice)(
                    &context, _instance, _gpu, _surface, getProcAddr, Utf8List(wanted), (uint)wanted.Count, null, 0, features) != 0;
                // The contract: the core enables what the frontend requires.
                if (made) foreach (var name in wanted) _deviceExtensions.Add(name);
                else why = "the core couldn't create its Vulkan device";
            }
            else made = CreateOwnDevice(wanted, ref context, out why);
            if (!made) return false;
            _destroyDevice = (delegate* unmanaged<void>)destroyDevice;
            _device = context.Device;
            _queue = context.Queue;
            _family = context.QueueFamily;
            if (context.Gpu != IntPtr.Zero && context.Gpu != _gpu)
            {
                _gpu = context.Gpu;
                (_gpuName, _, _gpuApiVersion, _gpuLuid) = Describe(_gpu);
            }
            if (_device == IntPtr.Zero || _queue == IntPtr.Zero) { why = "the core gave no Vulkan device or queue"; return false; }
            BindDevice();
            SetUpFrames();
            BuildInterface();
            _deviceReady = true;
            _active = this;
            Models.Log.Write($"vulkan: {Description} for the core, queue family {_family}; {(CanImport ? UsesKeyedMutex ? "shared textures with keyed mutex" : "shared textures, keyed mutex on the CPU" : "no shared textures (frames read back)")}");
            return true;
        }
        catch (Exception error)
        {
            why = error.Message;
            return false;
        }
        finally { _creating = null; }
    }

    private List<string> _pendingDeviceExtensions = new();

    /// A device for a core without a negotiation interface: one graphics queue and the card's features.
    private bool CreateOwnDevice(List<string> extensions, ref RetroContext context, out string? why)
    {
        why = null;
        var priority = 1f;
        var queue = new DeviceQueueCreateInfo { SType = StructDeviceQueueCreateInfo, Family = _graphicsFamily, Count = 1, Priorities = &priority };
        byte* features = stackalloc byte[256];
        new Span<byte>(features, 256).Clear();
        _getPhysicalDeviceFeatures(_gpu, features);
        *(uint*)features = 0; // robustBufferAccess costs speed and no core asks for it
        var info = new DeviceCreateInfo
        {
            SType = StructDeviceCreateInfo, QueueCount = 1, Queues = &queue, ExtensionCount = (uint)extensions.Count,
            Extensions = Utf8List(extensions), Features = features,
        };
        IntPtr device;
        var result = _createDevice(_gpu, &info, null, &device);
        if (result != Success) { why = $"no Vulkan device (error {result})"; return false; }
        foreach (var name in extensions) _deviceExtensions.Add(name);
        _device = device;
        var getQueue = (delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)D("vkGetDeviceQueue");
        IntPtr made;
        getQueue(device, _graphicsFamily, 0, &made);
        context = new RetroContext { Gpu = _gpu, Device = device, Queue = made, QueueFamily = _graphicsFamily, PresentationQueue = made, PresentationFamily = _graphicsFamily };
        return true;
    }

    /// retro_vulkan_create_device_wrapper_t: the core's device, with the host's extensions added where the card has them.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr CreateDeviceWrapper(IntPtr gpu, void* opaque, DeviceCreateInfo* info)
    {
        try
        {
            var host = _creating;
            if (host == null || info == null) return IntPtr.Zero;
            var names = new List<string>();
            for (var i = 0; i < info->ExtensionCount; i++) if (Read(info->Extensions[i]) is string name && !names.Contains(name)) names.Add(name);
            var own = names.Count;
            var available = host.DeviceExtensionsOf(gpu);
            foreach (var name in host._pendingDeviceExtensions) if (!names.Contains(name) && available.Contains(name)) names.Add(name);
            var copy = *info;
            copy.ExtensionCount = (uint)names.Count;
            copy.Extensions = host.Utf8List(names);
            IntPtr device;
            var result = host._createDevice(gpu, &copy, null, &device);
            if (result != Success && names.Count > own)
            {
                // Without the host's extensions: frames are read back instead of shared.
                Models.Log.Write($"vulkan: device with the sharing extensions failed (error {result}); trying without");
                names.RemoveRange(own, names.Count - own);
                result = host._createDevice(gpu, info, null, &device);
            }
            if (result != Success) { Models.Log.Write($"vulkan: vkCreateDevice error {result}"); return IntPtr.Zero; }
            foreach (var name in names) host._deviceExtensions.Add(name);
            return device;
        }
        catch (Exception error) { Models.Log.Write("vulkan: " + error.Message); return IntPtr.Zero; }
    }

    /// The vkGetInstanceProcAddr the core gets: the loader's, but for the surface's capabilities, which the host widens so
    /// a swap chain built on the hidden window may be any size (Dolphin sizes its images from them).
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr GetInstanceProcAddrHook(IntPtr instance, byte* name)
    {
        var found = _getInstanceProcAddr(instance, name);
        var text = Read(name);
        // A core that looks up vkGetInstanceProcAddr itself keeps going through this one.
        if (found != IntPtr.Zero && text == "vkGetInstanceProcAddr") return (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr>)&GetInstanceProcAddrHook;
        if (found != IntPtr.Zero && text == "vkGetPhysicalDeviceSurfaceCapabilitiesKHR")
        {
            _realSurfaceCapabilities = (delegate* unmanaged<IntPtr, ulong, byte*, int>)found;
            return (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, ulong, byte*, int>)&SurfaceCapabilities;
        }
        return found;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int SurfaceCapabilities(IntPtr gpu, ulong surface, byte* capabilities)
    {
        var result = _realSurfaceCapabilities(gpu, surface, capabilities);
        if (result == Success && capabilities != null)
        {
            // VkSurfaceCapabilitiesKHR: minImageExtent at 16, maxImageExtent at 24.
            *(uint*)(capabilities + 16) = 1;
            *(uint*)(capabilities + 20) = 1;
            *(uint*)(capabilities + 24) = 16384;
            *(uint*)(capabilities + 28) = 16384;
        }
        return result;
    }

    private void SetUpFrames()
    {
        var pool = new CommandPoolCreateInfo { SType = StructCommandPoolCreateInfo, Flags = 0x2 /* reset each buffer */, Family = _family };
        ulong made;
        Check(_createCommandPool(_device, &pool, null, &made), "vkCreateCommandPool");
        _commandPool = made;
        var allocate = new CommandBufferAllocateInfo { SType = StructCommandBufferAllocateInfo, Pool = _commandPool, Level = 0, Count = SlotCount };
        fixed (IntPtr* commands = _slotCommands) Check(_allocateCommandBuffers(_device, &allocate, commands), "vkAllocateCommandBuffers");
        var fence = new FenceCreateInfo { SType = StructFenceCreateInfo };
        for (var i = 0; i < SlotCount; i++) { Check(_createFence(_device, &fence, null, &made), "vkCreateFence"); _slotFences[i] = made; }
        for (var i = 0; i < SyncCount; i++) { Check(_createFence(_device, &fence, null, &made), "vkCreateFence"); _frameFences[i] = made; }
        _queueLock = (IntPtr)NativeMemory.AllocZeroed((nuint)IntPtr.Size);
    }

    private static void Check(int result, string what)
    {
        if (result != Success) throw new InvalidOperationException($"{what} failed (error {result})");
    }

    private void BuildInterface()
    {
        _interface = (RenderInterface*)NativeMemory.AllocZeroed((nuint)sizeof(RenderInterface));
        *_interface = new RenderInterface
        {
            Type = 0, Version = 5, Handle = (IntPtr)_interface, Instance = _instance, Gpu = _gpu, Device = _device,
            GetDeviceProcAddr = (IntPtr)_getDeviceProcAddr, GetInstanceProcAddr = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr>)&GetInstanceProcAddrHook,
            Queue = _queue, QueueIndex = _family,
            SetImage = (IntPtr)(delegate* unmanaged[Cdecl]<void*, byte*, uint, ulong*, uint, void>)&SetImage,
            GetSyncIndex = (IntPtr)(delegate* unmanaged[Cdecl]<void*, uint>)&GetSyncIndex,
            GetSyncIndexMask = (IntPtr)(delegate* unmanaged[Cdecl]<void*, uint>)&GetSyncIndexMask,
            SetCommandBuffers = (IntPtr)(delegate* unmanaged[Cdecl]<void*, uint, IntPtr*, void>)&SetCommandBuffers,
            WaitSyncIndex = (IntPtr)(delegate* unmanaged[Cdecl]<void*, void>)&WaitSyncIndex,
            LockQueue = (IntPtr)(delegate* unmanaged[Cdecl]<void*, void>)&LockQueue,
            UnlockQueue = (IntPtr)(delegate* unmanaged[Cdecl]<void*, void>)&UnlockQueue,
            SetSignalSemaphore = (IntPtr)(delegate* unmanaged[Cdecl]<void*, ulong, void>)&SetSignalSemaphore,
        };
    }

    /// For GET_HW_RENDER_INTERFACE: the retro_hw_render_interface_vulkan, once the device is up.
    public IntPtr Interface => _deviceReady ? (IntPtr)_interface : IntPtr.Zero;

    // MARK: retro_hw_render_interface_vulkan

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void SetImage(void* handle, byte* image, uint semaphoreCount, ulong* semaphores, uint sourceFamily)
    {
        var host = _active;
        if (host == null) return;
        lock (host._pendingLock)
        {
            host._image = image;
            host._imageFamily = sourceFamily;
            for (var i = 0; i < semaphoreCount && semaphores != null; i++) host._waitSemaphores.Add(semaphores[i]);
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static uint GetSyncIndex(void* handle) => (uint)(_active?._syncIndex ?? 0);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static uint GetSyncIndexMask(void* handle) => (1u << SyncCount) - 1;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void SetCommandBuffers(void* handle, uint count, IntPtr* commands)
    {
        var host = _active;
        if (host == null) return;
        lock (host._pendingLock)
        {
            host._coreCommands.Clear();
            for (var i = 0; i < count && commands != null; i++) host._coreCommands.Add(commands[i]);
        }
    }

    /// As in RetroArch, a no-op: the host has already waited for this index's last use before running the frame.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void WaitSyncIndex(void* handle) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LockQueue(void* handle)
    {
        if (_active is { } host && host._queueLock != IntPtr.Zero) AcquireSRWLockExclusive(host._queueLock);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void UnlockQueue(void* handle)
    {
        if (_active is { } host && host._queueLock != IntPtr.Zero) ReleaseSRWLockExclusive(host._queueLock);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void SetSignalSemaphore(void* handle, ulong semaphore)
    {
        var host = _active;
        if (host == null) return;
        lock (host._pendingLock) host._signalSemaphore = semaphore;
    }

    // MARK: Frames

    /// Before retro_run: waits until the GPU is done with this sync index's last frame (RetroArch waits for the swap
    /// chain image's fence at this point).
    public void BeginFrame()
    {
        if (!_deviceReady) return;
        var index = _syncIndex;
        if (!_frameFenceSubmitted[index]) return;
        var fence = _frameFences[index];
        _waitForFences(_device, 1, &fence, 1, 2_000_000_000UL);
        _resetFences(_device, 1, &fence);
        _frameFenceSubmitted[index] = false;
    }

    /// After retro_run: submits what the core left for the frontend (its semaphores, command buffers and the semaphore to
    /// signal) with this index's fence, and moves to the next index.
    public void EndFrame()
    {
        if (!_deviceReady) return;
        var index = _syncIndex;
        if (Submit(IntPtr.Zero, _frameFences[index], null, signal: true) == Success) _frameFenceSubmitted[index] = true;
        _syncIndex = (index + 1) % SyncCount;
    }

    /// One submission: the core's waiting semaphores and command buffers, then `command` (the host's copy), with the
    /// core's signal semaphore when `signal`.
    private int Submit(IntPtr command, ulong fence, KeyedMutexInfo* keyed, bool signal)
    {
        ulong[] waits;
        IntPtr[] commands;
        ulong signalled = 0;
        lock (_pendingLock)
        {
            waits = _waitSemaphores.ToArray();
            _waitSemaphores.Clear();
            commands = command != IntPtr.Zero ? _coreCommands.Append(command).ToArray() : _coreCommands.ToArray();
            _coreCommands.Clear();
            if (signal) { signalled = _signalSemaphore; _signalSemaphore = 0; }
        }
        var stages = new uint[Math.Max(1, waits.Length)];
        Array.Fill(stages, StageAllCommands);
        fixed (ulong* waitList = waits)
        fixed (uint* stageList = stages)
        fixed (IntPtr* commandList = commands)
        {
            var info = new SubmitInfo
            {
                SType = StructSubmitInfo, Next = keyed, WaitCount = (uint)waits.Length, WaitSemaphores = waitList, WaitStages = stageList,
                CommandCount = (uint)commands.Length, Commands = commandList, SignalCount = signalled != 0 ? 1u : 0u, SignalSemaphores = &signalled,
            };
            int result;
            AcquireSRWLockExclusive(_queueLock);
            try { result = _queueSubmit(_queue, 1, &info, fence); }
            finally { ReleaseSRWLockExclusive(_queueLock); }
            if (result != Success)
                lock (_pendingLock)
                {
                    // Not submitted (the window still had the texture): the core's part goes with the next submission.
                    _waitSemaphores.InsertRange(0, waits);
                    _coreCommands.InsertRange(0, command != IntPtr.Zero ? commands[..^1] : commands);
                    if (signal && _signalSemaphore == 0) _signalSemaphore = signalled;
                }
            return result;
        }
    }

    /// A command buffer and fence of the host's own, once the GPU is done with its last use.
    private int TakeSlot()
    {
        var slot = _nextSlot;
        _nextSlot = (_nextSlot + 1) % SlotCount;
        WaitSlot(slot);
        _resetCommandBuffer(_slotCommands[slot], 0);
        var begin = new CommandBufferBeginInfo { SType = StructCommandBufferBeginInfo, Flags = 1 /* one time */ };
        Check(_beginCommandBuffer(_slotCommands[slot], &begin), "vkBeginCommandBuffer");
        return slot;
    }

    private bool WaitSlot(int slot)
    {
        if (!_slotSubmitted[slot]) return true;
        var fence = _slotFences[slot];
        var waited = _waitForFences(_device, 1, &fence, 1, 2_000_000_000UL) == Success;
        _resetFences(_device, 1, &fence);
        _slotSubmitted[slot] = false;
        return waited;
    }

    /// The image the core gave with set_image: its VkImage, layout, first mip and layer, and the queue family it comes from.
    private bool CoreImage(out ulong image, out int layout, out uint mip, out uint layer, out uint family)
    {
        lock (_pendingLock)
        {
            var source = _image;
            family = _imageFamily;
            if (source == null) { image = 0; layout = 0; mip = layer = 0; return false; }
            // struct retro_vulkan_image { VkImageView; VkImageLayout; VkImageViewCreateInfo create_info; }
            layout = *(int*)(source + 8);
            image = *(ulong*)(source + 16 + 24);
            mip = *(uint*)(source + 16 + 56 + 4);
            layer = *(uint*)(source + 16 + 56 + 12);
        }
        if (layout == LayoutUndefined) layout = LayoutShaderReadOnly;
        return image != 0;
    }

    /// Records: the core's image to `target` (width x height from the corners, turned over when `flip`), leaving
    /// `target` in `finalLayout`, handed to Direct3D when `external`.
    private bool RecordCopy(IntPtr command, ulong target, int width, int height, bool flip, int finalLayout, bool external)
    {
        if (!CoreImage(out var source, out var sourceLayout, out var mip, out var layer, out var sourceFamily)) return false;
        var transfer = sourceFamily != QueueFamilyIgnored && sourceFamily != _family;
        ImageMemoryBarrier* barriers = stackalloc ImageMemoryBarrier[2];
        barriers[0] = new ImageMemoryBarrier
        {
            SType = StructImageMemoryBarrier, SrcAccess = AccessColorWrite | AccessShaderWrite | AccessTransferWrite | AccessMemoryWrite,
            DstAccess = AccessTransferRead, OldLayout = sourceLayout, NewLayout = LayoutTransferSrc,
            SrcFamily = transfer ? sourceFamily : QueueFamilyIgnored, DstFamily = transfer ? _family : QueueFamilyIgnored, Image = source,
            Range = new SubresourceRange { Aspect = AspectColor, BaseMip = mip, MipCount = 1, BaseLayer = layer, LayerCount = 1 },
        };
        barriers[1] = new ImageMemoryBarrier
        {
            SType = StructImageMemoryBarrier, SrcAccess = 0, DstAccess = AccessTransferWrite, OldLayout = LayoutUndefined, NewLayout = LayoutTransferDst,
            SrcFamily = external ? QueueFamilyExternal : QueueFamilyIgnored, DstFamily = external ? _family : QueueFamilyIgnored, Image = target,
            Range = new SubresourceRange { Aspect = AspectColor, MipCount = 1, LayerCount = 1 },
        };
        _cmdPipelineBarrier(command, StageAllCommands, StageTransfer, 0, 0, null, 0, null, 2, barriers);
        var blit = new ImageBlit
        {
            Src = new SubresourceLayers { Aspect = AspectColor, Mip = mip, BaseLayer = layer, LayerCount = 1 },
            Src0 = new Offset3D(), Src1 = new Offset3D { X = width, Y = height, Z = 1 },
            Dst = new SubresourceLayers { Aspect = AspectColor, LayerCount = 1 },
            Dst0 = new Offset3D { Y = flip ? height : 0 }, Dst1 = new Offset3D { X = width, Y = flip ? 0 : height, Z = 1 },
        };
        _cmdBlitImage(command, source, LayoutTransferSrc, target, LayoutTransferDst, 1, &blit, 0 /* nearest */);
        barriers[0].SrcAccess = AccessTransferRead;
        barriers[0].DstAccess = AccessShaderRead | AccessColorWrite;
        barriers[0].OldLayout = LayoutTransferSrc;
        barriers[0].NewLayout = sourceLayout;
        barriers[0].SrcFamily = transfer ? _family : QueueFamilyIgnored;
        barriers[0].DstFamily = transfer ? sourceFamily : QueueFamilyIgnored;
        barriers[1].SrcAccess = AccessTransferWrite;
        barriers[1].DstAccess = external ? 0 : AccessTransferRead;
        barriers[1].OldLayout = LayoutTransferDst;
        barriers[1].NewLayout = finalLayout;
        barriers[1].SrcFamily = external ? _family : QueueFamilyIgnored;
        barriers[1].DstFamily = external ? QueueFamilyExternal : QueueFamilyIgnored;
        _cmdPipelineBarrier(command, StageTransfer, external ? StageAllCommands : StageTransfer | StageAllCommands, 0, 0, null, 0, null, 2, barriers);
        return true;
    }

    // MARK: Sharing with the window (GpuPresenter)

    /// One of the window's textures, imported.
    public sealed class Shared
    {
        public ulong Image, Memory;
        public int Width, Height;
    }

    /// Why this device can't draw into the window's textures, or null when it can.
    public string? InteropProblem(byte[]? windowLuid)
    {
        if (!CanImport) return "the Vulkan driver can't import Direct3D textures (VK_KHR_external_memory_win32)";
        if (windowLuid != null && _gpuLuid != null && !windowLuid.AsSpan().SequenceEqual(_gpuLuid))
            return "the Vulkan device is on another graphics card than the window";
        if (_getImageFormatProperties2 != null)
        {
            var external = new PhysicalDeviceExternalImageFormatInfo { SType = StructPhysicalDeviceExternalImageFormatInfo, HandleType = HandleD3D11TextureKmt };
            var info = new PhysicalDeviceImageFormatInfo2
            {
                SType = StructPhysicalDeviceImageFormatInfo2, Next = &external, Format = FormatR8G8B8A8, Type = 1 /* 2D */, Tiling = 0,
                Usage = SharedUsage,
            };
            var supported = new ExternalImageFormatProperties { SType = StructExternalImageFormatProperties };
            var properties = new ImageFormatProperties2 { SType = StructImageFormatProperties2, Next = &supported };
            var result = _getImageFormatProperties2(_gpu, &info, &properties);
            if (result != Success || (supported.Features & ExternalMemoryImportable) == 0)
                return $"the Vulkan driver can't import this kind of Direct3D texture (error {result})";
        }
        return null;
    }

    private const uint SharedUsage = UsageTransferDst | UsageSampled | UsageColorAttachment;

    /// The window's texture (`handle`, a Direct3D 11 global share handle) as a Vulkan image, or null with why.
    public Shared? Import(IntPtr handle, int width, int height, out string? why)
    {
        why = null;
        ulong image = 0, memory = 0;
        try
        {
            var external = new ExternalMemoryImageCreateInfo { SType = StructExternalMemoryImageCreateInfo, HandleTypes = HandleD3D11TextureKmt };
            var info = new ImageCreateInfo
            {
                SType = StructImageCreateInfo, Next = &external, ImageType = 1, Format = FormatR8G8B8A8, Width = (uint)width, Height = (uint)height,
                Depth = 1, MipLevels = 1, ArrayLayers = 1, Samples = 1, Tiling = 0, Usage = SharedUsage, InitialLayout = LayoutUndefined,
            };
            var result = _createImage(_device, &info, null, &image);
            if (result != Success) { why = $"vkCreateImage error {result}"; return null; }
            var requirements = Requirements(image);
            var properties = new MemoryWin32HandleProperties { SType = StructMemoryWin32HandleProperties };
            var typeBits = requirements.TypeBits;
            if (_getMemoryWin32HandleProperties(_device, HandleD3D11TextureKmt, handle, &properties) == Success && (properties.TypeBits & typeBits) != 0)
                typeBits &= properties.TypeBits;
            var type = MemoryType(typeBits, MemoryDeviceLocal);
            if (type < 0) { why = "no memory type for the texture"; return null; }
            var dedicated = new MemoryDedicatedAllocateInfo { SType = StructMemoryDedicatedAllocateInfo, Image = image };
            var import = new ImportMemoryWin32HandleInfo
            {
                SType = StructImportMemoryWin32HandleInfo, Next = _deviceExtensions.Contains("VK_KHR_dedicated_allocation") ? &dedicated : null,
                HandleType = HandleD3D11TextureKmt, Handle = handle,
            };
            var allocate = new MemoryAllocateInfo { SType = StructMemoryAllocateInfo, Next = &import, Size = requirements.Size, TypeIndex = (uint)type };
            result = _allocateMemory(_device, &allocate, null, &memory);
            if (result != Success) { why = $"vkAllocateMemory (import) error {result}"; _destroyImage(_device, image, null); return null; }
            result = _bindImageMemory(_device, image, memory, 0);
            if (result != Success) { why = $"vkBindImageMemory error {result}"; _destroyImage(_device, image, null); _freeMemory(_device, memory, null); return null; }
            return new Shared { Image = image, Memory = memory, Width = width, Height = height };
        }
        catch (Exception error)
        {
            why = error.Message;
            if (image != 0) _destroyImage(_device, image, null);
            if (memory != 0) _freeMemory(_device, memory, null);
            return null;
        }
    }

    public void Unimport(Shared shared)
    {
        if (!_deviceReady) return;
        WaitIdle();
        if (shared.Image != 0) _destroyImage(_device, shared.Image, null);
        if (shared.Memory != 0) _freeMemory(_device, shared.Memory, null);
        shared.Image = shared.Memory = 0;
    }

    /// For checking on other drivers: KESTREL_GPU_FLIP=1 turns the shared picture over (as for OpenGL).
    private static readonly bool InvertShared = System.Environment.GetEnvironmentVariable("KESTREL_GPU_FLIP") == "1";

    /// Copies the core's image into a shared texture: 1 when drawn, 0 when there was nothing to draw (or the window still
    /// had the texture), -1 on failure. `keyed`: the submission takes the keyed mutex with `acquireKey` and hands it back
    /// with key 1; otherwise the caller holds it and this waits until the copy is done.
    public int BlitToShared(Shared shared, int width, int height, ulong acquireKey, bool keyed)
    {
        width = Math.Min(width, shared.Width);
        height = Math.Min(height, shared.Height);
        var slot = TakeSlot();
        var command = _slotCommands[slot];
        // The compositor reads the shared texture bottom row first, as GL does; Vulkan images are top row first.
        var drawn = RecordCopy(command, shared.Image, width, height, flip: !InvertShared, LayoutGeneral, external: true);
        Check(_endCommandBuffer(command), "vkEndCommandBuffer");
        if (!drawn) return 0;
        int result;
        if (keyed)
        {
            var sync = shared.Memory;
            var timeout = 100u;
            ulong releaseKey = 1;
            var info = new KeyedMutexInfo
            {
                SType = StructKeyedMutexAcquireReleaseInfo, AcquireCount = 1, AcquireSyncs = &sync, AcquireKeys = &acquireKey,
                AcquireTimeouts = &timeout, ReleaseCount = 1, ReleaseSyncs = &sync, ReleaseKeys = &releaseKey,
            };
            result = Submit(command, _slotFences[slot], &info, signal: false);
        }
        else result = Submit(command, _slotFences[slot], null, signal: false);
        if (result == Timeout) return 0;
        if (result != Success) { Models.Log.Write($"vulkan: submit error {result}"); return -1; }
        _slotSubmitted[slot] = true;
        if (!keyed && !WaitSlot(slot)) return -1;
        return 1;
    }

    // MARK: Reading frames back

    private ulong _readImage, _readImageMemory, _readBuffer, _readBufferMemory;
    private int _readWidth, _readHeight;
    private byte* _readMapped;
    private bool _readCoherent;
    private int _pendingSlot = -1, _pendingWidth, _pendingHeight;

    public bool HasPendingFrame => _pendingSlot >= 0;
    public int PendingWidth => _pendingWidth;
    public int PendingHeight => _pendingHeight;
    /// Where read-back time goes (Stopwatch ticks), for the speed log: starting the copy, waiting for the card, copying out.
    public long BeginTicks, WaitTicks, CopyTicks;
    private static long Now => System.Diagnostics.Stopwatch.GetTimestamp();

    private MemoryRequirements Requirements(ulong image)
    {
        if (_getImageMemoryRequirements2 != null)
        {
            var dedicated = new MemoryDedicatedRequirements { SType = StructMemoryDedicatedRequirements };
            var info = new ImageMemoryRequirementsInfo2 { SType = StructImageMemoryRequirementsInfo2, Image = image };
            var result = new MemoryRequirements2 { SType = StructMemoryRequirements2, Next = _deviceExtensions.Contains("VK_KHR_dedicated_allocation") ? &dedicated : null };
            _getImageMemoryRequirements2(_device, &info, &result);
            return result.Requirements;
        }
        MemoryRequirements plain;
        _getImageMemoryRequirements(_device, image, &plain);
        return plain;
    }

    private int MemoryType(uint typeBits, uint wanted, uint fallback = 0)
    {
        byte* properties = stackalloc byte[1024];
        _getPhysicalDeviceMemoryProperties(_gpu, properties);
        var count = *(uint*)properties;
        foreach (var flags in new[] { wanted, fallback })
            for (var i = 0; i < count && i < 32; i++)
                if ((typeBits & (1u << i)) != 0 && (*(uint*)(properties + 4 + i * 8) & flags) == flags) return i;
        return -1;
    }

    private uint MemoryFlags(int type)
    {
        byte* properties = stackalloc byte[1024];
        _getPhysicalDeviceMemoryProperties(_gpu, properties);
        return *(uint*)(properties + 4 + type * 8);
    }

    /// A BGRA image the core's picture is converted into, and a buffer the CPU reads, at least `width` x `height`.
    private void EnsureReadback(int width, int height)
    {
        if (_readImage != 0 && width <= _readWidth && height <= _readHeight) return;
        FreeReadback();
        _readWidth = Math.Max(width, _readWidth);
        _readHeight = Math.Max(height, _readHeight);
        var info = new ImageCreateInfo
        {
            SType = StructImageCreateInfo, ImageType = 1, Format = FormatB8G8R8A8, Width = (uint)_readWidth, Height = (uint)_readHeight, Depth = 1,
            MipLevels = 1, ArrayLayers = 1, Samples = 1, Tiling = 0, Usage = UsageTransferDst | UsageTransferSrc, InitialLayout = LayoutUndefined,
        };
        ulong made;
        Check(_createImage(_device, &info, null, &made), "vkCreateImage");
        _readImage = made;
        var requirements = Requirements(_readImage);
        var allocate = new MemoryAllocateInfo { SType = StructMemoryAllocateInfo, Size = requirements.Size, TypeIndex = (uint)Math.Max(0, MemoryType(requirements.TypeBits, MemoryDeviceLocal)) };
        Check(_allocateMemory(_device, &allocate, null, &made), "vkAllocateMemory");
        _readImageMemory = made;
        Check(_bindImageMemory(_device, _readImage, _readImageMemory, 0), "vkBindImageMemory");

        var buffer = new BufferCreateInfo { SType = StructBufferCreateInfo, Size = (ulong)_readWidth * (ulong)_readHeight * 4, Usage = 0x2 /* transfer dst */ };
        Check(_createBuffer(_device, &buffer, null, &made), "vkCreateBuffer");
        _readBuffer = made;
        MemoryRequirements bufferRequirements;
        _getBufferMemoryRequirements(_device, _readBuffer, &bufferRequirements);
        var type = MemoryType(bufferRequirements.TypeBits, MemoryHostVisible | MemoryHostCached, MemoryHostVisible);
        if (type < 0) throw new InvalidOperationException("no memory the CPU can read");
        _readCoherent = (MemoryFlags(type) & MemoryHostCoherent) != 0;
        allocate = new MemoryAllocateInfo { SType = StructMemoryAllocateInfo, Size = bufferRequirements.Size, TypeIndex = (uint)type };
        Check(_allocateMemory(_device, &allocate, null, &made), "vkAllocateMemory");
        _readBufferMemory = made;
        Check(_bindBufferMemory(_device, _readBuffer, _readBufferMemory, 0), "vkBindBufferMemory");
        void* mapped;
        Check(_mapMemory(_device, _readBufferMemory, 0, ~0UL, 0, &mapped), "vkMapMemory");
        _readMapped = (byte*)mapped;
    }

    private void FreeReadback()
    {
        if (_readBufferMemory != 0 && _readMapped != null) _unmapMemory(_device, _readBufferMemory);
        _readMapped = null;
        if (_readBuffer != 0) _destroyBuffer(_device, _readBuffer, null);
        if (_readBufferMemory != 0) _freeMemory(_device, _readBufferMemory, null);
        if (_readImage != 0) _destroyImage(_device, _readImage, null);
        if (_readImageMemory != 0) _freeMemory(_device, _readImageMemory, null);
        _readBuffer = _readBufferMemory = _readImage = _readImageMemory = 0;
    }

    /// Starts copying the core's picture into the CPU's buffer; collect it with FinishRead (at the start of the next
    /// frame, when the card has long finished: the emulator doesn't wait).
    public void BeginRead(int width, int height)
    {
        if (!_deviceReady || HasPendingFrame) return;
        var started = Now;
        EnsureReadback(width, height);
        var slot = TakeSlot();
        var command = _slotCommands[slot];
        var drawn = RecordCopy(command, _readImage, width, height, flip: false, LayoutTransferSrc, external: false);
        if (drawn)
        {
            var copy = new BufferImageCopy
            {
                Sub = new SubresourceLayers { Aspect = AspectColor, LayerCount = 1 }, Width = (uint)width, Height = (uint)height, Depth = 1,
            };
            _cmdCopyImageToBuffer(command, _readImage, LayoutTransferSrc, _readBuffer, 1, &copy);
            var barrier = new MemoryBarrier { SType = StructMemoryBarrier, SrcAccess = AccessTransferWrite, DstAccess = AccessHostRead };
            _cmdPipelineBarrier(command, StageTransfer, StageHost, 0, 1, &barrier, 0, null, 0, null);
        }
        Check(_endCommandBuffer(command), "vkEndCommandBuffer");
        if (drawn && Submit(command, _slotFences[slot], null, signal: false) == Success)
        {
            _slotSubmitted[slot] = true;
            _pendingSlot = slot;
            _pendingWidth = width;
            _pendingHeight = height;
        }
        BeginTicks += Now - started;
    }

    /// Collects the picture BeginRead started into `target` (PendingWidth x PendingHeight, top-down 0xAARRGGBB).
    public bool FinishRead(uint[] target)
    {
        if (_pendingSlot < 0) return false;
        var started = Now;
        var waited = WaitSlot(_pendingSlot);
        _pendingSlot = -1;
        WaitTicks += Now - started;
        started = Now;
        int width = _pendingWidth, height = _pendingHeight;
        if (!waited || target.Length < width * height || _readMapped == null) return false;
        if (!_readCoherent)
        {
            var range = new MappedMemoryRange { SType = StructMappedMemoryRange, Memory = _readBufferMemory, Size = ~0UL };
            _invalidateMappedMemoryRanges(_device, 1, &range);
        }
        fixed (uint* pixels = target)
        {
            var source = (uint*)_readMapped;
            var count = width * height;
            var i = 0;
            if (System.Numerics.Vector.IsHardwareAccelerated)
            {
                var alpha = new System.Numerics.Vector<uint>(0xFF000000u);
                var step = System.Numerics.Vector<uint>.Count;
                for (; i + step <= count; i += step)
                    *(System.Numerics.Vector<uint>*)(pixels + i) = *(System.Numerics.Vector<uint>*)(source + i) | alpha;
            }
            for (; i < count; i++) pixels[i] = source[i] | 0xFF000000u;
        }
        CopyTicks += Now - started;
        return true;
    }

    /// The core's picture now, waited for (a save state's picture or a screenshot while the window shows frames itself).
    public bool ReadNow(uint[] target, int width, int height)
    {
        if (HasPendingFrame) FinishRead(new uint[_pendingWidth * _pendingHeight]);
        BeginRead(width, height);
        return FinishRead(target);
    }

    private void WaitIdle()
    {
        if (_device == IntPtr.Zero || _queueLock == IntPtr.Zero) return;
        AcquireSRWLockExclusive(_queueLock);
        try { _deviceWaitIdle(_device); }
        finally { ReleaseSRWLockExclusive(_queueLock); }
    }

    // MARK: Teardown

    /// After the core's context_destroy and retro_deinit: the GPU is waited for, then everything goes, the device (the
    /// core's destroy_device first, as RetroArch does) and the instance last.
    public void Dispose()
    {
        try
        {
            if (_device != IntPtr.Zero && _destroyDeviceFunction != null)
            {
                WaitIdle();
                FreeReadback();
                for (var i = 0; i < SlotCount; i++) if (_slotFences[i] != 0) _destroyFence(_device, _slotFences[i], null);
                for (var i = 0; i < SyncCount; i++) if (_frameFences[i] != 0) _destroyFence(_device, _frameFences[i], null);
                if (_commandPool != 0) _destroyCommandPool(_device, _commandPool, null);
                if (_destroyDevice != null) { try { _destroyDevice(); } catch { } }
                _destroyDeviceFunction(_device, null);
            }
            _device = IntPtr.Zero;
            _deviceReady = false;
            if (_surface != 0 && _destroySurface != null) _destroySurface(_instance, _surface, null);
            _surface = 0;
            if (_instance != IntPtr.Zero && _ownInstance && _destroyInstance != null) _destroyInstance(_instance, null);
            _instance = IntPtr.Zero;
        }
        catch (Exception error) { Models.Log.Write("vulkan: closing, " + error.Message); }
        if (_window != IntPtr.Zero) { DestroyWindow(_window); _window = IntPtr.Zero; }
        if (_interface != null) { NativeMemory.Free(_interface); _interface = null; }
        if (_queueLock != IntPtr.Zero) { NativeMemory.Free((void*)_queueLock); _queueLock = IntPtr.Zero; }
        foreach (var pointer in _strings) Marshal.FreeCoTaskMem(pointer);
        _strings.Clear();
        if (_active == this) _active = null;
    }

    // MARK: Win32

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint Style; public IntPtr WndProc; public int ClsExtra, WndExtra; public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName; public string ClassName;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassW(ref WndClass wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("kernel32.dll")] private static extern void AcquireSRWLockExclusive(IntPtr srwLock);
    [DllImport("kernel32.dll")] private static extern void ReleaseSRWLockExclusive(IntPtr srwLock);
    private static readonly WndProcDelegate KeepWndProc = (h, m, w, l) => DefWindowProcW(h, m, w, l);
    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    private static bool _classRegistered;

    // MARK: The package check

    /// `KestrelLab.exe --vulkan-check <report.txt>`: whether this PC can run a Vulkan core, step by step, without one:
    /// the loader, the cards, a device with the sharing extensions, a picture read back, and a Direct3D 11 texture of the
    /// window's kind drawn into. Report only; true when everything worked.
    public static bool SelfCheck(List<string> lines)
    {
        var host = new VulkanHost();
        var d3d = IntPtr.Zero;
        ulong source = 0, sourceMemory = 0;
        IntPtr fakeImage = IntPtr.Zero;
        try
        {
            if (!LoadLoader(out var why)) { lines.Add("loader: " + why); return false; }
            lines.Add("loader: vulkan-1.dll loaded");
            _creating = host;
            if (!host.CreateInstance(null, IntPtr.Zero, out why)) { lines.Add("instance: " + why); return false; }
            lines.Add("instance: extensions " + string.Join(", ", host._instanceExtensions));
            var windowLuid = D3DShare.DefaultAdapterLuid();
            lines.Add("Direct3D default adapter LUID: " + (windowLuid == null ? "none" : Convert.ToHexString(windowLuid)));
            uint count = 0;
            host._enumeratePhysicalDevices(host._instance, &count, null);
            var devices = new IntPtr[count];
            fixed (IntPtr* list = devices) host._enumeratePhysicalDevices(host._instance, &count, list);
            foreach (var gpu in devices)
            {
                var (name, type, api, luid) = host.Describe(gpu);
                var extensions = host.DeviceExtensionsOf(gpu);
                lines.Add($"card: {name}, type {type}, Vulkan {VersionText(api)}, LUID {(luid == null ? "none" : Convert.ToHexString(luid))}; " +
                    string.Join(", ", WantedDeviceExtensions.Select(e => e + (extensions.Contains(e) ? " yes" : " NO"))));
            }
            if (!host.PickDevice(windowLuid, out why)) { lines.Add("device: " + why); return false; }
            host.CreateSurface();
            lines.Add($"chosen: {host._gpuName}; window surface {(host._surface != 0 ? "made" : "NOT made")}");
            var wanted = WantedDeviceExtensions.Where(host.DeviceExtensionsOf(host._gpu).Contains).ToList();
            var context = new RetroContext();
            if (!host.CreateOwnDevice(wanted, ref context, out why)) { lines.Add("device: " + why); return false; }
            host._queue = context.Queue;
            host._family = context.QueueFamily;
            host.BindDevice();
            host.SetUpFrames();
            host.BuildInterface();
            host._deviceReady = true;
            _active = host;
            lines.Add($"device: made, extensions {string.Join(", ", host._deviceExtensions)}");

            // A picture of the core's kind: an image filled with one colour, handed over as set_image would.
            const int Size = 64;
            var info = new ImageCreateInfo
            {
                SType = StructImageCreateInfo, ImageType = 1, Format = FormatR8G8B8A8, Width = Size, Height = Size, Depth = 1, MipLevels = 1,
                ArrayLayers = 1, Samples = 1, Usage = UsageTransferDst | UsageTransferSrc | UsageSampled, InitialLayout = LayoutUndefined,
            };
            Check(host._createImage(host._device, &info, null, &source), "vkCreateImage");
            var requirements = host.Requirements(source);
            var allocate = new MemoryAllocateInfo { SType = StructMemoryAllocateInfo, Size = requirements.Size, TypeIndex = (uint)host.MemoryType(requirements.TypeBits, MemoryDeviceLocal) };
            Check(host._allocateMemory(host._device, &allocate, null, &sourceMemory), "vkAllocateMemory");
            Check(host._bindImageMemory(host._device, source, sourceMemory, 0), "vkBindImageMemory");
            var slot = host.TakeSlot();
            var command = host._slotCommands[slot];
            var range = new SubresourceRange { Aspect = AspectColor, MipCount = 1, LayerCount = 1 };
            var barrier = new ImageMemoryBarrier
            {
                SType = StructImageMemoryBarrier, DstAccess = AccessTransferWrite, OldLayout = LayoutUndefined, NewLayout = LayoutTransferDst,
                SrcFamily = QueueFamilyIgnored, DstFamily = QueueFamilyIgnored, Image = source, Range = range,
            };
            host._cmdPipelineBarrier(command, StageTop, StageTransfer, 0, 0, null, 0, null, 1, &barrier);
            float* colour = stackalloc float[] { 1f, 0.5f, 0f, 1f };
            host._cmdClearColorImage(command, source, LayoutTransferDst, colour, 1, &range);
            barrier.SrcAccess = AccessTransferWrite;
            barrier.DstAccess = AccessShaderRead;
            barrier.OldLayout = LayoutTransferDst;
            barrier.NewLayout = LayoutShaderReadOnly;
            host._cmdPipelineBarrier(command, StageTransfer, StageAllCommands, 0, 0, null, 0, null, 1, &barrier);
            Check(host._endCommandBuffer(command), "vkEndCommandBuffer");
            Check(host.Submit(command, host._slotFences[slot], null, signal: false), "vkQueueSubmit");
            host._slotSubmitted[slot] = true;
            fakeImage = (IntPtr)NativeMemory.AllocZeroed(96);
            *(int*)(fakeImage + 8) = LayoutShaderReadOnly;
            *(ulong*)(fakeImage + 40) = source;
            host._image = (byte*)fakeImage;

            var pixels = new uint[Size * Size];
            var read = host.ReadNow(pixels, Size, Size);
            var middle = pixels[Size / 2 * Size + Size / 2];
            var readOk = read && (middle & 0xFFFFFF) is >= 0xFF7E00 and <= 0xFF8100;
            lines.Add($"read back: {(read ? $"#{middle & 0xFFFFFF:X6} (want #FF8000)" : "FAILED")}");

            var problem = host.InteropProblem(windowLuid);
            var shareOk = false;
            if (problem != null) lines.Add("shared texture: " + problem);
            else
            {
                d3d = D3DShare.CreateDevice(windowLuid);
                if (d3d == IntPtr.Zero) lines.Add("shared texture: no Direct3D 11 device");
                else if (!D3DShare.CreateSharedTexture(d3d, Size, Size, out var texture, out var mutex, out var handle)) lines.Add("shared texture: couldn't make one");
                else
                {
                    var shared = host.Import(handle, Size, Size, out why);
                    if (shared == null) lines.Add("shared texture: import failed, " + why);
                    else
                    {
                        int drawn;
                        if (host.UsesKeyedMutex) drawn = host.BlitToShared(shared, Size, Size, 0, keyed: true);
                        else
                        {
                            D3DShare.Acquire(mutex, 0, 100);
                            drawn = host.BlitToShared(shared, Size, Size, 0, keyed: false);
                            D3DShare.ReleaseSync(mutex, 1);
                        }
                        host.WaitIdle();
                        var taken = D3DShare.Acquire(mutex, 1, 1000);
                        if (taken) D3DShare.ReleaseSync(mutex, 0);
                        shareOk = drawn == 1 && taken;
                        lines.Add($"shared texture: imported, drawn {drawn}, keyed mutex {(host.UsesKeyedMutex ? "on the GPU" : "on the CPU")}, handed to Direct3D {(taken ? "yes" : "NO")}");
                        host.Unimport(shared);
                    }
                    D3DShare.Release(mutex);
                    D3DShare.Release(texture);
                }
            }
            return readOk && shareOk;
        }
        catch (Exception error)
        {
            lines.Add("error: " + error.Message);
            return false;
        }
        finally
        {
            _creating = null;
            host._image = null;
            try
            {
                if (host._deviceReady) host.WaitIdle();
                if (source != 0) host._destroyImage(host._device, source, null);
                if (sourceMemory != 0) host._freeMemory(host._device, sourceMemory, null);
            }
            catch { }
            if (fakeImage != IntPtr.Zero) NativeMemory.Free((void*)fakeImage);
            host.Dispose();
            D3DShare.Release(d3d);
        }
    }
}
