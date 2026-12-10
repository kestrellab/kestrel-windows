#!/usr/bin/env bash
# Builds one libretro core as a Windows x64 DLL from its source, at the revision the iOS app pins
# (kestrellab/switch-interp-lab, branch app, Tools/build_core_classic.sh), with the iOS app's patches.
# Run in MSYS2's MINGW64 shell. Output: build/cores/<core>/<core>_libretro.dll, LICENSE and SOURCE.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
jobs=${JOBS:-$(nproc)}
case "${1:-}" in
  mesen)  repo=libretro/Mesen;   rev=0102910c39ad1a62bc3f784466f3f67ca9eae335 ;;
  mesens) repo=libretro/Mesen-S; rev=9e4fdeb9b336470bc96beb8765b2e79c86a2da1e ;;
  *) echo "Usage: $0 {mesen|mesens}" >&2; exit 2 ;;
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
git -C "$src" sparse-checkout set --no-cone '/*' '!**/tests/' '!**/test/' '!**/samples/' '!**/demos/' \
  '!*.nes' '!*.sfc' '!*.smc' '!*.gb' '!*.gbc' '!*.gba'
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
make -C "$src/Libretro" -j"$jobs" platform=win
dll="$src/Libretro/$name.dll"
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
