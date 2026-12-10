using System.Runtime.InteropServices;

namespace Kestrel.Emulation;

/// The libretro log callback is C varargs (`log(level, format, ...)`), which C# can't receive. On x64 Windows the caller
/// passes the first four arguments in registers and leaves 32 bytes of home space for them just above the return address,
/// with any further arguments right after it. This 40-byte stub stores the registers in that home space, so the format and
/// every argument sit in one row in memory, and calls LibretroCore.CoreLog(level, &row) in a frame of its own; the
/// caller's stack is only read, never written beyond the home space it reserved for this call.
internal static unsafe class LogThunk
{
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr address, nuint size, uint type, uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr address, nuint size, uint protect, out uint old);

    public static readonly IntPtr Entry = Build();

    private static IntPtr Build()
    {
        var target = (long)(delegate* unmanaged[Cdecl]<int, nint*, void>)&LibretroCore.CoreLog;
        byte[] code =
        {
            0x48, 0x89, 0x4C, 0x24, 0x08,       // mov [rsp+8], rcx    (level)
            0x48, 0x89, 0x54, 0x24, 0x10,       // mov [rsp+16], rdx   (format)
            0x4C, 0x89, 0x44, 0x24, 0x18,       // mov [rsp+24], r8    (argument 1)
            0x4C, 0x89, 0x4C, 0x24, 0x20,       // mov [rsp+32], r9    (argument 2; 3 and on follow on the stack)
            0x48, 0x83, 0xEC, 0x28,             // sub rsp, 40         (home space for the call, 16-byte aligned)
            0x48, 0x8D, 0x54, 0x24, 0x38,       // lea rdx, [rsp+56]   (the row: format, then the arguments)
            0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0, // mov rax, CoreLog
            0xFF, 0xD0,                         // call rax            (rcx still holds level)
            0x48, 0x83, 0xC4, 0x28,             // add rsp, 40
            0xC3,                               // ret
        };
        BitConverter.GetBytes(target).CopyTo(code, 31);
        const uint Commit = 0x1000 | 0x2000, ReadWrite = 0x04, ExecuteRead = 0x20;
        var memory = VirtualAlloc(IntPtr.Zero, (nuint)code.Length, Commit, ReadWrite);
        if (memory == IntPtr.Zero) throw new InvalidOperationException("No memory for the log stub.");
        Marshal.Copy(code, 0, memory, code.Length);
        VirtualProtect(memory, (nuint)code.Length, ExecuteRead, out _);
        return memory;
    }
}
