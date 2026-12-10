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
    # $C000: wait two vertical blanks, set the backdrop colour ($3F00) to blue ($11), turn the background on, then
    # loop. The picture is a known solid blue, so the self-test and the screenshots can check colours. $C100: RTI.
    code = bytes([
        0x78, 0xD8,                    # SEI, CLD
        0xA9, 0x00, 0x8D, 0x00, 0x20,  # LDA #0, STA $2000
        0x8D, 0x01, 0x20,              # STA $2001
        0x2C, 0x02, 0x20, 0x10, 0xFB,  # $C00A: BIT $2002, BPL $C00A
        0x2C, 0x02, 0x20, 0x10, 0xFB,  # $C00F: BIT $2002, BPL $C00F
        0xA9, 0x3F, 0x8D, 0x06, 0x20,  # LDA #$3F, STA $2006
        0xA9, 0x00, 0x8D, 0x06, 0x20,  # LDA #$00, STA $2006
        0xA9, 0x11, 0x8D, 0x07, 0x20,  # LDA #$11, STA $2007
        0xA9, 0x08, 0x8D, 0x01, 0x20,  # LDA #$08, STA $2001
        0x4C, 0x28, 0xC0,              # $C028: JMP $C028
    ])
    prg[0:len(code)] = code
    prg[0x100] = 0x40
    vectors = bytes([0x00, 0xC1, 0x00, 0xC0, 0x00, 0xC1])  # NMI, RESET, IRQ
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


def iso(system_id: str, files: dict, raw: bool = False) -> bytes:
    """A minimal ISO 9660 image: volume descriptors, a root directory and small files. raw=True writes 2352-byte
    MODE2 sectors (data at 24), as CD rips of PlayStation discs often are."""
    sectors = {}

    def both16(n):
        return n.to_bytes(2, "little") + n.to_bytes(2, "big")

    def both32(n):
        return n.to_bytes(4, "little") + n.to_bytes(4, "big")

    def record(name: bytes, lba: int, size: int, directory: bool) -> bytes:
        body = bytes([0]) + both32(lba) + both32(size) + bytes(7) + bytes([2 if directory else 0, 0, 0]) + both16(1)
        body += bytes([len(name)]) + name
        if len(body) % 2 == 0:
            body += b"\0"
        rec = bytes([len(body) + 1]) + body
        return rec

    root_lba = 18
    entries = [record(b"\0", root_lba, 2048, True), record(b"\1", root_lba, 2048, True)]
    lba = 19
    for name, data in files.items():
        entries.append(record(name.encode() + b";1", lba, len(data), False))
        sectors[lba] = data.ljust(2048, b"\0")
        lba += 1
    sectors[root_lba] = b"".join(entries).ljust(2048, b"\0")
    pvd = bytearray(2048)
    pvd[0] = 1
    pvd[1:6] = b"CD001"
    pvd[6] = 1
    pvd[8:40] = system_id.encode().ljust(32, b" ")
    pvd[40:72] = b"KESTREL_TEST".ljust(32, b" ")
    pvd[80:88] = both32(lba)
    pvd[128:132] = both16(2048)
    pvd[156:156 + 34] = record(b"\0", root_lba, 2048, True)
    sectors[16] = bytes(pvd)
    sectors[17] = bytes([255]) + b"CD001" + bytes([1]) + bytes(2041)
    out = bytearray()
    for i in range(lba):
        data = sectors.get(i, bytes(2048))
        if raw:
            out += bytes([0] + [0xFF] * 10 + [0]) + bytes(4) + bytes(8) + data + bytes(280)
        else:
            out += data
    return bytes(out)


def disc_header(offset: int, magic: bytes, size: int = 0x8000) -> bytes:
    image = bytearray(size)
    image[offset:offset + len(magic)] = magic
    return bytes(image)


def genesis() -> bytes:
    """Mega Drive: TMSS unlock, palette colour 0 blue, display on, background colour 0. Expected middle pixel: blue."""
    import struct
    rom = bytearray(0x20000)
    struct.pack_into(">II", rom, 0, 0x00FFFE00, 0x200)  # stack, entry
    for v in range(2, 64):
        struct.pack_into(">I", rom, v * 4, 0x300)  # every other vector: an RTE, clear of the code
    rom[0x100:0x110] = b"SEGA MEGA DRIVE "
    rom[0x120:0x150] = b"KESTREL LAB SELF TEST".ljust(0x30)
    rom[0x150:0x180] = b"KESTREL LAB SELF TEST".ljust(0x30)
    rom[0x180:0x18E] = b"GM 00000000-00"
    struct.pack_into(">II", rom, 0x1A0, 0, len(rom) - 1)
    rom[0x1F0:0x1F3] = b"JUE"
    code = bytes.fromhex(
        "23FC5345474100A14000"   # move.l #'SEGA',$A14000 (TMSS)
        "33FC800400C00004"       # move.w #$8004,$C00004 (full colour; without it colours keep only their low bit)
        "33FC814400C00004"       # move.w #$8144,$C00004 (mode 5, display on)
        "33FC870000C00004"       # move.w #$8700,$C00004 (background: palette 0 colour 0)
        "23FCC000000000C00004"   # move.l #$C0000000,$C00004 (CRAM write, address 0)
        "33FC0E0000C00000"       # move.w #$0E00,$C00000 (blue)
        "60FE")                  # bra.s *                  # bra.s *
    rom[0x200:0x200 + len(code)] = code
    rom[0x300:0x302] = bytes.fromhex("4E73")  # rte
    return bytes(rom)


def ps1_exe() -> bytes:
    """PlayStation PS-X EXE: sets up the GPU and fills the screen blue. Expected middle pixel: blue."""
    import struct
    words = []

    def gpu(port_offset: int, value: int) -> None:
        words.extend([0x3C090000 | (value >> 16), 0x35290000 | (value & 0xFFFF), 0xAD090000 | port_offset])

    words.append(0x3C081F80)  # lui t0, 0x1F80
    for value in (0x00000000, 0x03000000, 0x08000001, 0x06C60260, 0x07042018, 0x05000000):
        gpu(0x1814, value)  # GP1: reset, display on, 320x240 NTSC 15-bit, ranges, start
    for value in (0xE1000400, 0x02FF0000, 0x00000000, 0x00F00140):
        gpu(0x1810, value)  # GP0: draw to display area, fill blue (BGR 0xFF0000) at 0,0 size 320x240
    words += [0x1000FFFF, 0]  # b . ; nop
    code = b"".join(struct.pack("<I", w) for w in words)
    code += bytes(-len(code) % 0x800)
    header = bytearray(0x800)
    header[0:8] = b"PS-X EXE"
    struct.pack_into("<IIIIII", header, 0x10, 0x80010000, 0, 0x80010000, len(code), 0, 0)
    struct.pack_into("<II", header, 0x30, 0x801FFF00, 0)
    header[0x4C:0x4C + 55] = b"Sony Computer Entertainment Inc. for North America area"
    return bytes(header) + code


def nds() -> bytes:
    """Nintendo DS: both 2D engines on, backdrop blue on both screens. Expected middle pixel: blue."""
    import struct

    def arm(words):
        return b"".join(struct.pack("<I", w) for w in words)

    # ldr r0,[pc,#..]/ldr r1,[pc,#..]/str|strh r1,[r0] for each (address, value), then b . ; literal pool after.
    pairs = [(0x04000304, 0x0203, False), (0x04000000, 0x00010000, False), (0x04001000, 0x00010000, False),
             (0x05000000, 0x7C00, True), (0x05000400, 0x7C00, True)]
    count = len(pairs) * 3 + 1
    words = []
    for i, (_, _, half) in enumerate(pairs):
        at = len(words)
        pool = count + i * 2
        words.append(0xE59F0000 | ((pool - at - 2) * 4))        # ldr r0, =address
        words.append(0xE59F1000 | ((pool + 1 - at - 1 - 2) * 4))  # ldr r1, =value
        words.append(0xE1C010B0 if half else 0xE5801000)      # strh/str r1, [r0]
    words.append(0xEAFFFFFE)  # b .
    for address, value, _ in pairs:
        words += [address, value]
    arm9 = arm(words)
    arm7 = arm([0xEAFFFFFE])
    # Code goes past 0x8000: below that is the secure area, which loaders treat as encrypted.
    rom = bytearray(0xC000)
    rom[0:12] = b"KESTRELTEST "
    rom[0x0C:0x10] = b"####"
    struct.pack_into("<IIII", rom, 0x20, 0x8000, 0x02000000, 0x02000000, len(arm9))
    struct.pack_into("<IIII", rom, 0x30, 0xA000, 0x02380000, 0x02380000, len(arm7))
    struct.pack_into("<I", rom, 0x80, len(rom))
    struct.pack_into("<I", rom, 0x84, 0x4000)
    rom[0x8000:0x8000 + len(arm9)] = arm9
    rom[0xA000:0xA000 + len(arm7)] = arm7
    crc = 0xFFFF  # header CRC-16 (MODBUS) over 0x000-0x15D
    for byte in rom[:0x15E]:
        crc ^= byte
        for _ in range(8):
            crc = (crc >> 1) ^ 0xA001 if crc & 1 else crc >> 1
    struct.pack_into("<H", rom, 0x15E, crc)
    return bytes(rom)


def n64() -> bytes:
    """Nintendo 64: the cartridge boot code (run from SP memory) fills a 320x240 16-bit framebuffer with blue and
    starts the video interface. Expected middle pixel: blue."""
    import struct
    t0, t1, t2, t3 = 8, 9, 10, 11

    def lui(rt, imm): return 0x3C000000 | rt << 16 | imm
    def ori(rt, rs, imm): return 0x34000000 | rs << 21 | rt << 16 | imm
    def sw(rt, off, base): return 0xAC000000 | base << 21 | rt << 16 | off
    def addiu(rt, rs, imm): return 0x24000000 | rs << 21 | rt << 16 | (imm & 0xFFFF)

    code = [lui(t0, 0xA010), lui(t1, 0x003F), ori(t1, t1, 0x003F), ori(t2, 0, 0x9600),
            sw(t1, 0, t0), addiu(t2, t2, -1), 0x14000000 | t2 << 21 | (-3 & 0xFFFF), addiu(t0, t0, 4),
            lui(t3, 0xA440)]
    vi = [(0x00, 0x00003202), (0x04, 0x00100000), (0x08, 320), (0x0C, 2), (0x14, 0x03E52239), (0x18, 0x20D),
          (0x1C, 0x00000C15), (0x20, 0x0C150C15), (0x24, 0x006C02EC), (0x28, 0x002501FF), (0x2C, 0x000E0204),
          (0x30, 0x200), (0x34, 0x400)]
    for register, value in vi:
        code += [lui(t1, value >> 16), ori(t1, t1, value & 0xFFFF), sw(t1, register, t3)]
    code += [0x1000FFFF, 0]  # b . ; nop
    rom = bytearray(0x100000)
    struct.pack_into(">IIII", rom, 0, 0x80371240, 0x0000000F, 0x80000400, 0x00001444)
    rom[0x20:0x34] = b"KESTREL SELF TEST".ljust(20)
    rom[0x3B:0x3F] = b"NKLE"
    for i, word in enumerate(code):
        struct.pack_into(">I", rom, 0x40 + i * 4, word)
    return bytes(rom)


def sms() -> bytes:
    """Master System: fills colour RAM with blue ($30), turns the display on and loops. VRAM is zero, so every
    background pixel is colour 0: the screen is blue."""
    rom = bytearray(32768)
    code = bytes([
        0xF3,                    # DI
        0x31, 0xF0, 0xDF,        # LD SP,$DFF0
        0x3E, 0x00, 0xD3, 0xBF,  # LD A,0 ; OUT ($BF),A
        0x3E, 0xC0, 0xD3, 0xBF,  # LD A,$C0 ; OUT ($BF),A   (colour RAM, address 0)
        0x06, 0x20,              # LD B,32
        0x3E, 0x30,              # LD A,$30 (blue)
        0xD3, 0xBE,              # loop: OUT ($BE),A
        0x10, 0xFC,              # DJNZ loop
        0x3E, 0x40, 0xD3, 0xBF,  # LD A,$40 ; OUT ($BF),A
        0x3E, 0x81, 0xD3, 0xBF,  # LD A,$81 ; OUT ($BF),A   (register 1: display on)
        0x18, 0xFE,              # JR $
    ])
    rom[0:len(code)] = code
    rom[0x7FF0:0x7FF8] = b"TMR SEGA"
    rom[0x7FFF] = 0x4C  # export Master System, 32 KB
    return bytes(rom)


def pce() -> bytes:
    """PC Engine HuCard: 8 KB, bank 0 at $E000 on reset; disables interrupts and loops."""
    rom = bytearray(8192)
    rom[0:6] = bytes([0x78, 0xD4, 0xD8, 0x80, 0xFE, 0x00])  # SEI, CSH, CLD, BRA *
    rom[0x10] = 0x40  # RTI
    for vector in range(0x1FF6, 0x1FFE, 2):
        rom[vector:vector + 2] = bytes([0x10, 0xE0])
    rom[0x1FFE:0x2000] = bytes([0x00, 0xE0])
    return bytes(rom)


def a26() -> bytes:
    """Atari 2600: 2 KB at $F800; sets the background colour to blue and loops."""
    rom = bytearray(2048)
    code = bytes([0x78, 0xD8, 0xA9, 0x84, 0x85, 0x09, 0x4C, 0x02, 0xF8])  # SEI, CLD, loop: LDA #$84, STA COLUBK, JMP loop
    rom[0:len(code)] = code
    rom[0x7FC:0x800] = bytes([0x00, 0xF8, 0x00, 0xF8])  # RESET, IRQ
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
    for name, maker in (("selftest.md", genesis), ("selftest.exe", ps1_exe), ("selftest.nds", nds), ("selftest.z64", n64),
                        ("selftest.sms", sms), ("selftest.pce", pce), ("selftest.a26", a26)):
        with open(os.path.join(out, name), "wb") as f:
            f.write(maker())
    # Disc images for the identifier check (`KestrelLab.exe --identify`): each names its console as real discs do.
    discs = os.path.join(out, "discs")
    os.makedirs(discs, exist_ok=True)
    images = {
        "ps2.iso": iso("PLAYSTATION", {"SYSTEM.CNF": b"BOOT2 = cdrom0:\\SLUS_000.00;1\r\nVER = 1.00\r\n"}),
        "ps1-raw.iso": iso("PLAYSTATION", {"SYSTEM.CNF": b"BOOT = cdrom:\\SLUS_000.00;1\r\nTCB = 4\r\n"}, raw=True),
        "psp.iso": iso("PSP GAME", {"UMD_DATA.BIN": b"KTST-00000|0000000000000000|0001|G"}),
        "installer.iso": iso("LINUX", {"README.TXT": b"not a game"}),
        "gamecube.iso": disc_header(0x1C, bytes([0xC2, 0x33, 0x9F, 0x3D])),
        "wii.iso": disc_header(0x18, bytes([0x5D, 0x1C, 0x9E, 0xA3])),
        "segacd.iso": disc_header(0, b"SEGADISCSYSTEM  "),
    }
    for name, data in images.items():
        with open(os.path.join(discs, name), "wb") as f:
            f.write(data)
    # Cue sheets: a PlayStation track and a Mega CD track, and a playlist naming the first.
    with open(os.path.join(discs, "ps1-raw.iso"), "rb") as f:
        track = f.read()
    with open(os.path.join(discs, "ps1-track.bin"), "wb") as f:
        f.write(track)
    with open(os.path.join(discs, "ps1.cue"), "w") as f:
        f.write('FILE "ps1-track.bin" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n')
    with open(os.path.join(discs, "segacd.iso"), "rb") as f:
        track = f.read()
    with open(os.path.join(discs, "segacd-track.bin"), "wb") as f:
        f.write(track)
    with open(os.path.join(discs, "segacd.cue"), "w") as f:
        f.write('FILE "segacd-track.bin" BINARY\n  TRACK 01 MODE1/2048\n    INDEX 01 00:00:00\n')
    with open(os.path.join(discs, "ps1.m3u"), "w") as f:
        f.write("ps1.cue\n")
    # A PlayStation BIOS dump's shape: 512 KiB with Sony's notice; it is not a Mega Drive game.
    with open(os.path.join(discs, "SCPH1001.bin"), "wb") as f:
        bios = bytearray(512 * 1024)
        notice = b"Sony Computer Entertainment Inc."
        bios[0x108:0x108 + len(notice)] = notice
        bios[0x200] = 0x7f
        f.write(bytes(bios))
    # Zipped cartridges: one with a game inside, one with only a text file.
    import zipfile
    with zipfile.ZipFile(os.path.join(discs, "nes-game.zip"), "w") as z:
        z.write(os.path.join(out, "selftest.nes"), "Some Game (USA).nes")
        z.writestr("readme.txt", "not a game")
    with zipfile.ZipFile(os.path.join(discs, "notes.zip"), "w") as z:
        z.writestr("notes.txt", "not a game")


if __name__ == "__main__":
    main()
