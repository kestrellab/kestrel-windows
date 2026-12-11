#!/usr/bin/env bash
# Builds the iPhone app's last libretro cores as Windows x64 DLLs from their source, at the revisions the iPhone pins
# (kestrellab/switch-interp-lab: Tools/build_core_extras5.sh on cores/extras-5), with their make arguments.
# Kept apart from build-core-more.sh and build-core-computers.sh so adding a core here never rebuilds those (or MAME):
# their cache keys hash them.
# Run in MSYS2's MINGW64 shell. Output: build/cores/<core>/<name>.dll, its LICENSE and SOURCE.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
jobs=${JOBS:-$(nproc)}
# build: make (the core's libretro makefile, platform=win) or virtualxt (its own makefile).
build=make
makefile=
args=()
license=
# Patches are cores/patches/<patchset>-*.patch, and <patchset>-*.py scripts that take the source folder.
patchset=${1:-}
case "${1:-}" in
  # Epoch Cassette Vision (MIT). Its zlib is MSYS2's, linked statically.
  pd777)      url=https://github.com/mittonk/PD777;                 rev=13910d1cf8b139b7560fc61f7a2e0f6c95e407e5; dir=source/libretro; makefile=Makefile.libretro ;;
  # IBM PC/XT (BSD-1-Clause; its BIOS is public domain and BSD). Its own makefile: a freestanding core library plus
  # the libretro frontend, built without the default FreeDOS disk (its contents have no licence list) and without the
  # drive sound samples, as on iPhone. Its link line takes no LDFLAGS, so the static runtime comes through the driver.
  virtualxt)  url=https://codeberg.org/virtualxt/virtualxt;         rev=c6dbc6465f0ff19fcc3788c008098e30f77f270b; dir=.; build=virtualxt ;;
  # TI-83 family (GPL-2, from Wabbitemu). The player's own ti83*.rom from the System folder.
  numero)     url=https://github.com/nbarkhina/numero;              rev=c0b07a39782feafebcde0c8ccfa91fc92732c999; dir=.; makefile=Makefile.libretro ;;
  # Quake II and its mission packs (GPL-2): one source, one core per game (basegame=), each named as on iPhone. The
  # Windows build has vitaQuake II's OpenGL renderer beside the software one (opengl32 is Windows' own).
  vitaquake2|vitaquake2_rogue|vitaquake2_xatrix|vitaquake2_zaero)
              url=https://github.com/libretro/vitaquake2;           rev=058bbf257d0e517426ba445dd2d47b3a90a5c977; dir=.; patchset=vitaquake2
              args=("TARGET_NAME=$1")
              if [[ $1 == vitaquake2_* ]]; then args+=("basegame=${1#vitaquake2_}"); fi ;;
  # Craft (MIT): desktop OpenGL (the core's own Windows build), not the iPhone's FORCE_GLES.
  craft)      url=https://github.com/libretro/Craft;                rev=f30e7b4b1d1406c750a504583adf0cc88449a699; dir=.; makefile=Makefile.libretro; license=LICENSE.md ;;
  # 2048 (Unlicense).
  2048)       url=https://github.com/libretro/libretro-2048;        rev=39333f7b13dc4daea7c151d9c38d22b961246343; dir=.; makefile=Makefile.libretro; license=COPYING ;;
  # Game Music Emu (libretro-gme GPL-3; Game_Music_Emu LGPL-2.1), with its own zlib.
  gme)        url=https://github.com/libretro/libretro-gme;         rev=1562f6207a066e9807243c89648d1cb44e411971; dir=. ;;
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

for patch in "$root"/cores/patches/"$patchset"-*.patch; do
  [[ -f "$patch" ]] || continue
  if ! git -C "$src" apply --reverse --check "$patch" 2>/dev/null; then
    echo "Applying $(basename "$patch")"
    git -C "$src" apply "$patch"
  fi
done
for script in "$root"/cores/patches/"$patchset"-*.py; do
  [[ -f "$script" ]] || continue
  echo "Running $(basename "$script")"
  python3 "$script" "$src"
done

# Static C and C++ runtimes and winpthreads, so the DLL needs nothing beyond Windows itself.
export LDFLAGS="-static -static-libgcc -static-libstdc++"
dll=
case "$build" in
  make)
    [[ -n $makefile ]] && args=(-f "$makefile" ${args[@]+"${args[@]}"})
    make -C "$src/$dir" -j"$jobs" platform=win ${args[@]+"${args[@]}"}
    dll=$(find "$src/$dir" -maxdepth 1 -name '*_libretro.dll' | head -1)
    ;;
  virtualxt)
    make -C "$src" -j"$jobs" release "CC=gcc -static -static-libgcc" AR=ar NO_DEFAULT_DISK=1 NO_SAMPLES=1 \
      LIBRETRO_OUT=virtualxt_libretro.dll LIBRETRO_LINK_MODE=-shared
    dll="$src/virtualxt_libretro.dll"
    ;;
esac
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
if objdump -p "$out/$name.dll" | grep "DLL Name" | grep -Eiq "libstdc|libgcc|libwinpthread|zlib1|libz|libpng|libicu|libfmt|libexpat|libssp|SDL2|libGLESv2|libEGL|glew"; then
  echo "error: $name.dll still needs a MinGW runtime or library DLL" >&2
  exit 1
fi
ls -la "$out"
