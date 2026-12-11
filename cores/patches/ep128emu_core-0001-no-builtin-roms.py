#!/usr/bin/env python3
"""ep128emu-core builds the Enterprise's and the Videoton TVC's ROMs into the core (roms/roms.hpp) as fallbacks for
files missing from <system>/ep128emu/roms/. Kestrel Lab ships no copyrighted firmware without a licence to share it:
this removes those images, so the player's own files are used (and a missing one stops the load). Kept: the emulator's
own file-I/O extension ROMs (GPL, assembled from epfileio.s and tvcfileio.s) and Amstrad's CPC and Spectrum ROMs, which
Amstrad allows to be shared (the note at the top of roms.hpp)."""
import pathlib, re, sys

roms = pathlib.Path(sys.argv[1]) / "roms/roms.hpp"
text = roms.read_text(encoding="latin-1")
removed = ["basic20", "basic21", "exdos13", "exos20", "exos21", "exos24uk", "exdos14isdos10uk", "zt19uk", "hun", "brd",
           "epdos16f", "tvc22_sys", "tvc22_ext", "tvc_dos12d"]
for name in removed:
    array = re.compile(r"const unsigned char %s_rom\[\] = \{.*?\};\n" % re.escape(name), re.S)
    text, count = array.subn("", text)
    assert count == 1, name
    text, count = re.subn(r"const unsigned int %s_rom_len = \d+;\n" % re.escape(name), "", text)
    assert count == 1, name
    text, count = re.subn(r'\s*\{ "_default_%s\.rom", %s_rom(_len)? \},' % (re.escape(name), re.escape(name)), "", text)
    assert count == 2, (name, count)
roms.write_text(text, encoding="latin-1")
print(f"ep128emu: {len(removed)} built-in ROM images removed")
