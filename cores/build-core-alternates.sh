#!/usr/bin/env bash
# Builds the iPhone app's alternative cores (the second and third engines players can choose per console or per game,
# CoreChoice) as Windows x64 DLLs from their source, at the revisions the iPhone pins (kestrellab/switch-interp-lab:
# Tools/build_core_alternates.sh, and SameBoy and Yabause from Tools/build_core_consoles3.sh and build_core_saturn.sh).
# iOS gives an app no JIT, so the iPhone builds every one of them as an interpreter; a PC gets each core's own speed:
# gpSP's and DeSmuME's recompilers, SwanStation's x64 recompiler, fastmem and GPU renderers, Beetle PSX HW's Lightrec
# and OpenGL renderer. JollyCV is not here: cores/build-core-more.sh already builds it with the ColecoVision patch
# (cores/patches/jollycv-0001), and the same DLL serves the ColecoVision choice.
# Kept apart from the other build-core-*.sh so adding a core here never rebuilds those: their cache keys hash them.
# Run in MSYS2's MINGW64 shell. Output: build/cores/<core>/<name>.dll, its LICENSE and SOURCE.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
jobs=${JOBS:-$(nproc)}
makefile=
args=()
license=
case "${1:-}" in
  # NES and the Famicom Disk System (GPL-2). Disk games need the player's own disksys.rom.
  fceumm)      url=https://github.com/libretro/libretro-fceumm;      rev=fb919fb6fa881aaa6279b765d480220579e5c606; dir=.; makefile=Makefile.libretro; license=Copying ;;
  nestopia)    url=https://github.com/libretro/nestopia;             rev=42058b8d0dd3f1cad84dce3ada9cc42724b57e69; dir=libretro; license=COPYING ;;
  # bsnes 115 with the fast PPU and HD Mode 7 (GPL-3).
  bsnes)       url=https://github.com/libretro/bsnes-libretro;       rev=f9344df74b3a6de49996cd4841038443ef595502; dir=.; license=LICENSE.txt ;;
  # Game Boy Advance (GPL-2). The makefile's Windows build has the x86-64 dynamic recompiler (iPhone: HAVE_DYNAREC=0).
  # Its own free BIOS replacement is built in; the player's gba_bios.bin is used when present.
  gpsp)        url=https://github.com/libretro/gpsp;                 rev=5819380c2ffb0900219d700a382ee68c464ebb99; dir=.; license=COPYING ;;
  gambatte)    url=https://github.com/libretro/gambatte-libretro;    rev=b14881d382d251c75dcf465ccc9e0f1e1bb39ca9; dir=.; makefile=Makefile.libretro; license=COPYING ;;
  # PlayStation (GPL-3). Its static libretro makefile builds with MinGW: the x64 recompiler and fastmem, and the OpenGL,
  # D3D11 and Vulkan renderers (iPhone: CMake, the cached interpreter only, software renderer; patches/swanstation-0001
  # is iOS-only and not applied). Its free OpenBIOS (MIT, from PCSX-Redux) is part of its source, for players without
  # their own PS1 BIOS.
  swanstation) url=https://github.com/libretro/swanstation;          rev=631f0fb31b809e0f889d7c551fe695788e39c1d3; dir=.; makefile=Makefile.libretro; license=LICENSE ;;
  # Beetle PSX HW (GPL-2): the OpenGL renderer (opengl32 is Windows' own) and Lightrec, its recompiler, on a thread of
  # its own (iPhone: OpenGL ES 3, no Lightrec). No Vulkan: Kestrel Lab's GPU host is OpenGL. Needs the player's BIOS.
  mednafen_psx_hw) url=https://github.com/libretro/beetle-psx-libretro; rev=f7878da1395dafc42c1d096d71956c67e152bbeb; dir=.; license=COPYING
               args=(HAVE_OPENGL=1 HAVE_VULKAN=0 HAVE_LIGHTREC=1) ;;
  # Nintendo DS (GPL-2). The makefile's Windows build has the x86-64 JIT and the OpenGL 3D renderer (iPhone: the
  # interpreter; its ARM JIT is 32-bit only).
  desmume)     url=https://github.com/libretro/desmume;              rev=95b4d798731caa809125b6c3c11d17cc332ff6ef; dir=desmume/src/frontend/libretro; makefile=Makefile.libretro; license=desmume/COPYING ;;
  # PC Engine, SuperGrafx and CD-ROM² (GPL-3). CD games need the player's System Card.
  geargrafx)   url=https://github.com/drhelius/Geargrafx;             rev=d86e6254dd4a30d32a4c3fe3959a3b48f71e07e7; dir=platforms/libretro; license=LICENSE ;;
  # Beetle Lynx (GPL-2; Handy-derived parts zlib). Needs the player's own lynxboot.img.
  mednafen_lynx) url=https://github.com/libretro/beetle-lynx-libretro; rev=fcdefcfb3c11d6d2e71be076a5d3df2e88ab73ed; dir=.; license=COPYING ;;
  # Game Boy, Game Boy Color and Super Game Boy (MIT). Its own free boot ROMs (assembled from BootROMs/*.asm in its
  # source, as shipped there) are built in, as on iPhone.
  sameboy)     url=https://github.com/libretro/SameBoy;              rev=aa158a889a48b538a0302873704a34577c8eb67d; dir=libretro; license=LICENSE ;;
  # Sega Saturn (GPL-2), with a built-in stand-in BIOS for players without one. Its SH-2 dynarec stays off, as on iPhone
  # and in its own libretro makefile for every platform: it is written for the System V calling convention and maps
  # its code at fixed addresses with mmap, so it doesn't build for Windows. SSE math is on.
  yabause)     url=https://github.com/libretro/yabause;              rev=8926b0c6c347f8c5c755911ddb0ac695420ffbf8; dir=yabause/src/libretro; license=yabause/COPYING ;;
  *) echo "Usage: $0 <core> (see the list in this script)" >&2; exit 2 ;;
esac
core=$1
src="$root/build/src-$core"
out="$root/build/cores/$core"
mkdir -p "$out"

if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin "$url.git"
fi
git -C "$src" fetch -q --depth=1 origin "$rev"
# No game files from the source tree ever reach a build; the cores here build none of them.
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"
git -C "$src" submodule update -q --init --recursive --depth 1 2>/dev/null || git -C "$src" submodule update -q --init --recursive

for patch in "$root"/cores/patches/"$core"-*.patch; do
  [[ -f "$patch" ]] || continue
  if ! git -C "$src" apply --reverse --check "$patch" 2>/dev/null; then
    echo "Applying $(basename "$patch")"
    git -C "$src" apply "$patch"
  fi
done

if [[ $core == sameboy ]]; then
  # The makefile turns the boot ROMs into C arrays with hexdump, which MSYS2's base doesn't have; od makes the same.
  for bin in "$src"/BootROMs/prebuilt/*_boot.bin; do
    name=$(basename "$bin" .bin)
    {
      echo "/* AUTO-GENERATED */"
      echo "const unsigned char $name[] = {"
      od -An -v -tx1 "$bin" | awk '{ for (i = 1; i <= NF; i++) printf "0x%s, ", $i }'
      echo "};"
      echo "const unsigned ${name}_length = sizeof($name);"
    } > "$src/libretro/$name.c"
  done
fi

# Static C and C++ runtimes and winpthreads, so the DLL needs nothing beyond Windows itself.
export LDFLAGS="-static -static-libgcc -static-libstdc++"
[[ -n $makefile ]] && args=(-f "$makefile" ${args[@]+"${args[@]}"})
make -C "$src/$dir" -j"$jobs" platform=win ${args[@]+"${args[@]}"}
dll=$(find "$src/$dir" -maxdepth 1 -name '*_libretro.dll' | head -1)
[[ -f $dll ]] || { echo "error: no DLL built for $core" >&2; exit 1; }
name=$(basename "$dll"); name=${name%.*}
[[ $name == "${core}_libretro" ]] || { echo "error: $core built $name.dll" >&2; exit 1; }
strip -s "$dll"
cp "$dll" "$out/$name.dll"
for candidate in $license LICENSE LICENSE.md LICENSE.txt COPYING COPYING.txt License.txt license.txt; do
  if [[ -f "$src/$candidate" ]]; then cp "$src/$candidate" "$out/$name.LICENSE.txt"; break; fi
done
echo "$url/tree/$rev" > "$out/$name.SOURCE.txt"

echo "Imports of $name.dll:"
objdump -p "$out/$name.dll" | grep "DLL Name" | sort -u
if objdump -p "$out/$name.dll" | grep "DLL Name" | grep -Eiq "libstdc|libgcc|libwinpthread|zlib1|libz|libpng|libicu|libfmt|libexpat|libssp|SDL2|libGLESv2|libEGL|glew|vulkan"; then
  echo "error: $name.dll still needs a MinGW runtime or library DLL" >&2
  exit 1
fi
ls -la "$out"
