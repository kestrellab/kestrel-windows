using System.Buffers.Binary;
using System.Text;

namespace Kestrel.Netplay;

/// What the drift check leaves out of a core's state: values a core saves that are not the game, and that differ
/// between two PCs playing the same game frame for frame.
public static class NetplayCheck
{
    // PCSX ReARMed (libpcsxcore/misc.c SaveState): a 37-byte header, the old screen picture (128x96x3), main RAM, the
    // BIOS, the hardware page, the CPU registers, then the GPU's freeze block (version 1, status, 256 control words).
    private const int ReArmedHardware = 37 + 128 * 96 * 3 + 0x200000 + 0x80000;
    // In the hardware page at 0xF000: the save counter (struct misc_save_data), which counts how often this PC saved.
    private const int ReArmedSaveCounter = ReArmedHardware + 0xF000 + 0x24;
    // The GPU freeze block after the CPU registers (0x318 bytes in the pinned revision). Control word 1, the last
    // "reset command buffer" write, isn't restored by loading a state, so each PC keeps its own.
    private const int ReArmedGpu = ReArmedHardware + 0x10000 + 0x318;

    public static byte[]? Clean(string core, byte[]? state)
    {
        if (state == null || core != "pcsx_rearmed_libretro") return state;
        // Only a state laid out as expected: another revision is compared whole, as before.
        if (state.Length < ReArmedGpu + 16 || !Encoding.ASCII.GetString(state, 0, 9).Equals("STv4 PCSX")
            || BinaryPrimitives.ReadUInt32LittleEndian(state.AsSpan(ReArmedHardware + 0xF000)) != 0x4353494d
            || BinaryPrimitives.ReadUInt32LittleEndian(state.AsSpan(ReArmedGpu)) != 1)
            return state;
        state.AsSpan(ReArmedSaveCounter, 4).Clear();
        state.AsSpan(ReArmedGpu + 8 + 4, 4).Clear();
        return state;
    }
}
