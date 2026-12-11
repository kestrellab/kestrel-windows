#!/usr/bin/env python3
"""M2000's libretro core builds Philips' monitor ROM and the BASIC cartridge into the core (m2000_roms.h). Kestrel Lab
ships no copyrighted firmware: this reads both from the player's own files in <system>/m2000/ instead (P2000ROM.bin,
4 KB, and BASIC.bin, 16 KB) and makes the load fail without them."""
import pathlib, sys

core = pathlib.Path(sys.argv[1]) / "src/libretro/m2000_libretro.c"
source = core.read_text(encoding="latin-1")
include = '#include "m2000_roms.h"\n'
assert source.count(include) == 1
source = source.replace(include, "/* Kestrel Lab: no built-in ROMs; m2000_kestrel_load_roms reads the player's own. */\n"
                                 "static unsigned char monitor_rom[0x1000];\nstatic unsigned char basic_nl_rom[0x4000];\n"
                                 "static int m2000_kestrel_roms_loaded = 0;\n")
init = "void retro_init(void)\n{\n"
assert source.count(init) == 1
loader = r'''static int m2000_kestrel_read(const char *dir, const char *name, unsigned char *buffer, size_t size)
{
   char path[1024];
   FILE *file;
   size_t read;
   snprintf(path, sizeof(path), "%s/m2000/%s", dir, name);
   file = fopen(path, "rb");
   if (!file)
      return 0;
   read = fread(buffer, 1, size, file);
   fclose(file);
   return read == size;
}

static void m2000_kestrel_load_roms(void)
{
   const char *dir = NULL;
   if (!environ_cb(RETRO_ENVIRONMENT_GET_SYSTEM_DIRECTORY, &dir) || !dir)
      dir = ".";
   m2000_kestrel_roms_loaded = m2000_kestrel_read(dir, "P2000ROM.bin", monitor_rom, sizeof(monitor_rom))
      && m2000_kestrel_read(dir, "BASIC.bin", basic_nl_rom, sizeof(basic_nl_rom));
}

'''
source = source.replace(init, loader + init)
call = "   InitP2000(monitor_rom, basic_nl_rom);\n"
assert source.count(call) == 1
source = source.replace(call, "   m2000_kestrel_load_roms();\n" + call)
load = "   environ_cb(RETRO_ENVIRONMENT_SET_INPUT_DESCRIPTORS, (void*)desc);\n"
assert source.count(load) == 1
source = source.replace(load, load + "   if (!m2000_kestrel_roms_loaded)\n      return false; /* P2000ROM.bin and BASIC.bin are missing from system/m2000 */\n")
core.write_text(source, encoding="latin-1")
(pathlib.Path(sys.argv[1]) / "src/libretro/m2000_roms.h").write_text("/* Removed by Kestrel Lab: no built-in ROMs. */\n")
print("m2000: built-in ROMs removed")
