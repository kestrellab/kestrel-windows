"""Writes tiny test programs for the CI self-test: NES, Super NES, Game Boy and Game Boy Advance cartridge images
whose code only loops. They are written from scratch here (no game data, no Nintendo logo or BIOS bytes), with
battery RAM so battery saves can be checked.

Usage: python tools/make_test_roms.py <output folder>
"""
import os
import sys


def nes() -> bytes:
    # iNES header: 1 x 16 KB PRG, 1 x 8 KB CHR, mapper 0, battery-backed PRG RAM.
    header = b"NES\x1a" + bytes([1, 1, 0x02, 0x00]) + bytes(8)
    prg = bytearray(16384)
    # $C000: SEI, CLD, LDA #0, STA $2000, then JMP to itself at $C007. $C010: RTI for NMI and IRQ.
    code = bytes([0x78, 0xD8, 0xA9, 0x00, 0x8D, 0x00, 0x20, 0x4C, 0x07, 0xC0])
    prg[0:len(code)] = code
    prg[0x10] = 0x40
    vectors = bytes([0x10, 0xC0, 0x00, 0xC0, 0x10, 0xC0])  # NMI, RESET, IRQ
    prg[0x3FFA:0x4000] = vectors
    chr_rom = bytes(8192)
    return header + bytes(prg) + chr_rom


def snes() -> bytes:
    rom = bytearray(32768)
    # $8000: SEI, CLC, XCE (native mode), then JMP to itself at $8003. $8010: RTI.
    code = bytes([0x78, 0x18, 0xFB, 0x4C, 0x03, 0x80])
    rom[0:len(code)] = code
    rom[0x10] = 0x40
    header = 0x7FC0
    title = b"KESTREL SELFTEST".ljust(21, b" ")
    rom[header:header + 21] = title
    rom[header + 0x15] = 0x20  # LoROM
    rom[header + 0x16] = 0x02  # ROM, RAM and battery
    rom[header + 0x17] = 0x05  # 32 KB
    rom[header + 0x18] = 0x01  # 2 KB of battery RAM
    rom[header + 0x19] = 0x01  # North America
    rom[header + 0x1A] = 0x00
    rom[header + 0x1B] = 0x00
    rom[header + 0x1C:header + 0x20] = bytes([0xFF, 0xFF, 0x00, 0x00])
    # Native vectors ($FFE4-$FFEF) and emulation vectors ($FFF4-$FFFF): all RTI except RESET.
    for offset in range(0x7FE4, 0x8000, 2):
        rom[offset:offset + 2] = bytes([0x10, 0x80])
    rom[0x7FFC:0x7FFE] = bytes([0x00, 0x80])
    checksum = sum(rom) & 0xFFFF
    rom[header + 0x1C:header + 0x20] = bytes([(checksum ^ 0xFFFF) & 0xFF, (checksum ^ 0xFFFF) >> 8, checksum & 0xFF, checksum >> 8])
    return bytes(rom)


def gb() -> bytes:
    """A 32 KB Game Boy cartridge. Instead of the boot logo in the header (Nintendo's), it ends with a GBX footer
    (the open cartridge-description format mGBA reads), which also says MBC1 with 8 KB of battery RAM."""
    rom = bytearray(32768)
    # $0100: NOP, JP $0150. $0150: DI, then JR to itself.
    rom[0x100:0x104] = bytes([0x00, 0xC3, 0x50, 0x01])
    rom[0x150:0x153] = bytes([0xF3, 0x18, 0xFE])
    rom[0x134:0x134 + 15] = b"KESTREL TEST".ljust(15, b"\0")
    rom[0x147] = 0x03  # MBC1 + RAM + battery
    rom[0x148] = 0x00  # 32 KB
    rom[0x149] = 0x02  # 8 KB RAM
    rom[0x14D] = (-sum(rom[0x134:0x14D]) - 25) & 0xFF
    gbx = bytearray(64)
    gbx[0:4] = b"MBC1"
    gbx[4] = 1  # battery
    gbx[8:12] = len(rom).to_bytes(4, "big")
    gbx[12:16] = (8192).to_bytes(4, "big")
    gbx[48:52] = (64).to_bytes(4, "big")  # footer size
    gbx[52:56] = (1).to_bytes(4, "big")  # major version
    gbx[60:64] = b"GBX!"
    return bytes(rom) + bytes(gbx)


def gba() -> bytes:
    """A 64 KB Game Boy Advance cartridge: a branch over the header to a loop, with SRAM named for save detection."""
    rom = bytearray(65536)
    rom[0:4] = (0xEA00002E).to_bytes(4, "little")  # B $080000C0
    rom[0xA0:0xAC] = b"KESTRELTEST\0"
    rom[0xAC:0xB0] = b"KTST"
    rom[0xB0:0xB2] = b"00"
    rom[0xB2] = 0x96  # fixed value
    rom[0xBD] = (-sum(rom[0xA0:0xBD]) - 0x19) & 0xFF
    rom[0xC0:0xC4] = (0xEAFFFFFE).to_bytes(4, "little")  # B to itself
    rom[0x100:0x10C] = b"SRAM_V113\0\0\0"
    return bytes(rom)


def main() -> None:
    out = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "selftest.nes"), "wb") as f:
        f.write(nes())
    with open(os.path.join(out, "selftest.sfc"), "wb") as f:
        f.write(snes())
    with open(os.path.join(out, "selftest.gb"), "wb") as f:
        f.write(gb())
    with open(os.path.join(out, "selftest.gba"), "wb") as f:
        f.write(gba())


if __name__ == "__main__":
    main()
