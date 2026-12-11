#!/usr/bin/env bash
# blueMSX's support files, as the iPhone ships them (Cores/bluemsx_assets on kestrellab/switch-interp-lab): blueMSX's
# media databases, C-BIOS (a free MSX BIOS, BSD 2-clause licence, cbios.txt) for its MSX, MSX2 and MSX2+ machines, and
# its "MSX2+" machine trimmed to the three ROMs a player adds in System files (MSX2P.rom, MSX2PEXT.rom and
# PANASONICDISK.rom). Taken from the blueMSX source at the core's own pin in build-core-computers.sh; none of the
# proprietary ROMs in its tree. Run with any bash and git.
# Output: <core folder>/bluemsx_libretro_assets/bluemsx, which the app copies into System\bluemsx (CoreAssets.Install),
# the folder it gives blueMSX as its system directory (Computers.SystemFolder).
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
out=${1:-$root/build/cores/bluemsx}
rev=$(sed -nE 's/^ *bluemsx\).*rev=([0-9a-f]{40}).*/\1/p' cores/build-core-computers.sh)
[[ -n $rev ]] || { echo "error: no blueMSX pin in cores/build-core-computers.sh" >&2; exit 1; }

src="$root/build/src-bluemsx-assets"
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin https://github.com/libretro/blueMSX-libretro.git
fi
git -C "$src" config core.autocrlf false
git -C "$src" fetch -q --depth=1 origin "$rev"
git -C "$src" -c advice.detachedHead=false checkout -q --detach FETCH_HEAD

from="$src/system/bluemsx"
to="$out/bluemsx_libretro_assets/bluemsx"
rm -rf "$out/bluemsx_libretro_assets"
mkdir -p "$to/Databases" "$to/Machines/MSX2+"
cp "$from"/Databases/*.xml "$to/Databases/"

# The C-BIOS machines: their configuration, C-BIOS's ROMs and its licence, nothing else from the folder.
for machine in "MSX - C-BIOS" "MSX2 - C-BIOS" "MSX2+ - C-BIOS"; do
  mkdir -p "$to/Machines/$machine"
  cp "$from/Machines/$machine/config.ini" "$from/Machines/$machine/cbios.txt" "$from/Machines/$machine"/cbios_*.rom "$to/Machines/$machine/"
  if grep -E '\.rom"' "$to/Machines/$machine/config.ini" | grep -v '/cbios_'; then
    echo "error: $machine opens a ROM that isn't C-BIOS's" >&2
    exit 1
  fi
done

# The MSX2+ for the player's own BIOS: blueMSX's machine without the Kanji, MoonSound, MSX-Music and X-BASIC ROMs.
grep -v -E 'Shared Roms/(KANJI|MOONSOUND|MSX2PMUS|MSXKANJI|XBASIC2)\.rom' "$from/Machines/MSX2+/config.ini" > "$to/Machines/MSX2+/config.ini"
roms=$(grep -c 'Shared Roms/' "$to/Machines/MSX2+/config.ini" || true)
for rom in MSX2P MSX2PEXT PANASONICDISK; do
  grep -q "Shared Roms/$rom.rom" "$to/Machines/MSX2+/config.ini" || { echo "error: the MSX2+ machine doesn't open $rom.rom" >&2; exit 1; }
done
[[ $roms == 3 ]] || { echo "error: the MSX2+ machine opens $roms ROMs, not 3" >&2; cat "$to/Machines/MSX2+/config.ini"; exit 1; }

cp "$src/license.txt" "$to/LICENSE-blueMSX.txt"
cat > "$to/README.txt" <<EOF
Support files for blueMSX (bluemsx_libretro), copied by Kestrel Lab into its System\bluemsx folder.

Databases/      blueMSX's media databases (cartridge mapper types by checksum), from
                libretro/blueMSX-libretro $rev, system/bluemsx/Databases.
                blueMSX licence: LICENSE-blueMSX.txt.
Machines/MSX - C-BIOS, MSX2 - C-BIOS, MSX2+ - C-BIOS
                C-BIOS, a free substitute BIOS that runs cartridges (BSD 2-clause licence, cbios.txt in
                each folder), from the same revision.
Machines/MSX2+/config.ini
                blueMSX's "MSX2+" machine trimmed to the BIOS, its extension and the disk ROM, so it runs with
                the player's own MSX2P.rom, MSX2PEXT.rom and PANASONICDISK.rom (Settings > System files), which
                go in Machines/Shared Roms. None of those ROMs ship with Kestrel Lab.
EOF
find "$to" -type f | sort
du -sh "$to"
