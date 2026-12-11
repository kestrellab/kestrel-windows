#!/usr/bin/env python3
"""b2-libretro builds Acorn's ROMs into the core (src/libretro/roms.hpp). Kestrel Lab ships no copyrighted firmware, so
this replaces every built-in image with an empty buffer that is filled from the player's own files in <system>/b2/ when a
game loads, and makes the load fail when the chosen machine's ROMs are not there."""
import pathlib, re, sys

root = pathlib.Path(sys.argv[1])
roms = root / "src/libretro/roms.hpp"
core = root / "src/libretro/core.cpp"
text = roms.read_text(encoding="latin-1")
names = re.findall(r"const std::array<unsigned char, 16384>\s*(\w+)\s*=", text)
assert "OS12_ROM" in names and "BASIC2_ROM" in names, names

# The files each image is read from, in <system>/b2/: Kestrel Lab's names first (SystemFilesView installs them).
files = {
    "OS12_ROM": ["os12.rom", "OS12.ROM", "os-1.20.rom"],
    "BASIC2_ROM": ["basic2.rom", "BASIC2.ROM", "basic-2.rom"],
    "Acorn1770DFS_ROM": ["dfs226.rom", "DFS-2.26.rom", "dfs-2.26.rom"],
    "BPlusMOS_ROM": ["bpmos.rom", "B+MOS.rom", "bplus.rom"],
    "WatfordDDFS_DDB2_ROM": ["ddfs-ddb2.rom"],
    "WatfordDDFS_DDB3_ROM": ["ddfs-ddb3.rom"],
    "OpusDDOS_ROM": ["opus-ddos.rom"],
    "OpusChallenger_ROM": ["opus-challenger.rom"],
    "MOS320_MOS_ROM": ["mos320.rom"],
    "MOS320_DFS_ROM": ["mos320-dfs.rom"],
    "MOS320_BASIC4_ROM": ["mos320-basic4.rom"],
    "MOS320_ADFS_ROM": ["mos320-adfs.rom"],
    "MOS320_TERMINAL_ROM": ["mos320-terminal.rom"],
}
out = ["// Kestrel Lab: no ROM images are built in. Each is read from the player's own file in <system>/b2/",
       "// (b2_kestrel_load_roms); a machine whose ROMs are missing does not start.",
       "#include <array>", "#include <cstdio>", "#include <initializer_list>", "#include <string>", ""]
for name in names:
    out.append(f"std::array<unsigned char, 16384> {name} = {{}};")
out += ["",
        "static bool b2_kestrel_read_rom(const std::string &dir, std::initializer_list<const char *> candidates,",
        "                                std::array<unsigned char, 16384> &rom) {",
        "  rom.fill(0);",
        "  for (const char *candidate : candidates) {",
        "    FILE *file = fopen((dir + \"/\" + candidate).c_str(), \"rb\");",
        "    if (!file) continue;",
        "    size_t read = fread(rom.data(), 1, rom.size(), file);",
        "    fclose(file);",
        "    if (read == rom.size()) return true;",
        "    rom.fill(0);",
        "  }",
        "  return false;",
        "}",
        "",
        "static void b2_kestrel_load_roms(const char *system_dir) {",
        "  std::string dir = std::string(system_dir && *system_dir ? system_dir : \".\") + \"/b2\";"]
for name in names:
    if name == "writeable_ROM":
        continue
    candidates = files.get(name, [name.lower() + ".rom"])
    quoted = ", ".join('"' + c + '"' for c in candidates)
    out.append(f"  b2_kestrel_read_rom(dir, {{{quoted}}}, {name});")
out += ["}", "",
        "static bool b2_kestrel_rom_present(const std::array<unsigned char, 16384> *rom) {",
        "  if (!rom) return true;",
        "  for (unsigned char byte : *rom) if (byte) return true;",
        "  return false;",
        "}", ""]
roms.write_text("\n".join(out), encoding="latin-1")

source = core.read_text(encoding="latin-1")
anchor = "  check_variables();\n\n  retro_vfs_init(environ_cb);\n"
assert source.count(anchor) == 1, "retro_load_game anchor not found"
check = anchor + """
  // Kestrel Lab: the machine's ROMs come from the player's own files.
  b2_kestrel_load_roms(retro_system_directory);
  {
    const machine_type &machine = machine_types[model_index];
    bool present = b2_kestrel_rom_present(machine.os_standard_rom);
    for (int k = 0; k < 16; k++)
      if (machine.rom_array[k] != nullptr && machine.rom_array[k] != &writeable_ROM)
        present = present && b2_kestrel_rom_present(machine.rom_array[k]);
    if (!present) {
      log_cb(RETRO_LOG_ERROR, "The ROMs for the %s are missing from system/b2.\\n", machine.name);
      return false;
    }
  }
"""
source = source.replace(anchor, check)
core.write_text(source, encoding="latin-1")
print(f"b2: {len(names) - 1} built-in ROM images removed")
