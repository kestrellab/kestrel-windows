#!/usr/bin/env bash
# Builds one libretro core as a Windows x64 DLL from its source, at the revision the iOS app pins
# (kestrellab/switch-interp-lab, branch app, Tools/build_core_*.sh), with the iOS app's patches.
# Run in MSYS2's MINGW64 shell. Output: build/cores/<core>/<core>_libretro.dll, LICENSE and SOURCE.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
keep=()
jobs=${JOBS:-$(nproc)}
case "${1:-}" in
  mesen)  repo=libretro/Mesen;   rev=0102910c39ad1a62bc3f784466f3f67ca9eae335 ;;
  mesens) repo=libretro/Mesen-S; rev=9e4fdeb9b336470bc96beb8765b2e79c86a2da1e ;;
  # Tag 0.10.5, as Tools/build_core_mgba.sh. CMake build with the same switches as on iPhone.
  mgba)   repo=mgba-emu/mgba;    rev=26b7884bc25a5933960f3cdcd98bac1ae14d42e2
          # Test-runner source only (no game files); its CMakeLists always adds the folder.
          keep=('/src/platform/test/') ;;
  *) echo "Usage: $0 {mesen|mesens|mgba}" >&2; exit 2 ;;
esac
core=$1
name=${core}_libretro
src="$root/build/src-$core"
out="$root/build/cores/$core"
mkdir -p "$out"

if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
git -C "$src" fetch -q --depth=1 --filter=blob:none origin "$rev"
# No game files from the source tree (test ROMs and the like) ever reach a build.
git -C "$src" sparse-checkout set --no-cone '/*' '!**/tests/' '!**/test/' '!**/samples/' '!**/demos/' '!/cinema/' \
  "${keep[@]}" '!*.nes' '!*.sfc' '!*.smc' '!*.gb' '!*.gbc' '!*.gba'
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"

for patch in "$root"/cores/patches/"$core"-*.patch; do
  [[ -f "$patch" ]] || continue
  if ! git -C "$src" apply --reverse --check "$patch" 2>/dev/null; then
    echo "Applying $(basename "$patch")"
    git -C "$src" apply "$patch"
  fi
done

# Static C and C++ runtimes and winpthreads, so the DLL needs nothing beyond Windows itself.
export LDFLAGS="-static -static-libgcc -static-libstdc++"
case "$core" in
  mgba)
    work="$root/build/cmake-$core"
    cmake -S "$src" -B "$work" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
      -DCMAKE_SHARED_LINKER_FLAGS="$LDFLAGS" \
      -DBUILD_LIBRETRO=ON -DBUILD_QT=OFF -DBUILD_SDL=OFF -DBUILD_SHARED=OFF -DBUILD_STATIC=OFF \
      -DBUILD_GL=OFF -DBUILD_GLES2=OFF -DBUILD_GLES3=OFF -DBUILD_TEST=OFF -DBUILD_SUITE=OFF \
      -DBUILD_PERF=OFF -DBUILD_EXAMPLE=OFF -DBUILD_PYTHON=OFF -DBUILD_HEADLESS=OFF -DBUILD_UPDATER=OFF \
      -DUSE_FFMPEG=OFF -DUSE_ZLIB=OFF -DUSE_MINIZIP=OFF -DUSE_PNG=OFF -DUSE_LIBZIP=OFF -DUSE_SQLITE3=OFF \
      -DUSE_ELF=OFF -DUSE_LUA=OFF -DUSE_JSON_C=OFF -DUSE_LZMA=OFF -DUSE_DISCORD_RPC=OFF -DUSE_EPOXY=OFF \
      -DUSE_GDB_STUB=OFF -DUSE_EDITLINE=OFF -DUSE_DEBUGGERS=OFF -DENABLE_SCRIPTING=OFF -DSKIP_GIT=ON \
      -DSKIP_LIBRARY=ON
    cmake --build "$work" --target "$name" -j "$jobs"
    dll="$work/$name.dll"
    ;;
  *)
    make -C "$src/Libretro" -j"$jobs" platform=win
    dll="$src/Libretro/$name.dll"
    ;;
esac
strip -s "$dll"
cp "$dll" "$out/"
for license in LICENSE LICENSE.txt COPYING; do
  if [[ -f "$src/$license" ]]; then cp "$src/$license" "$out/$name.LICENSE.txt"; break; fi
done
echo "https://github.com/$repo/tree/$rev" > "$out/$name.SOURCE.txt"

echo "Imports of $name.dll:"
objdump -p "$out/$name.dll" | grep "DLL Name" | sort -u
if objdump -p "$out/$name.dll" | grep "DLL Name" | grep -Eiq "libstdc|libgcc|libwinpthread"; then
  echo "error: $name.dll still needs a MinGW runtime DLL" >&2
  exit 1
fi
