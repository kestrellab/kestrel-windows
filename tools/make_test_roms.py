"""Writes two tiny test programs for the CI self-test: an NES and a Super NES cartridge image whose code only
loops. They are written from scratch here (no game data), with battery RAM so battery saves can be checked.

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


def main() -> None:
    out = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "selftest.nes"), "wb") as f:
        f.write(nes())
    with open(os.path.join(out, "selftest.sfc"), "wb") as f:
        f.write(snes())


if __name__ == "__main__":
    main()
