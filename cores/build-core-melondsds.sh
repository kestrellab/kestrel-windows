#!/usr/bin/env bash
# Builds melonDS DS (Nintendo DS with Wi-Fi to the internet, GPL-3.0, github.com/JesseTG/melonds-ds) as a Windows x64
# DLL from source at the revision the iPhone app pins (Tools/build_core_melondsds.sh: 1.4.0). Kestrel Lab plays DS
# games online on it (OnlinePlay, Nintendo Wi-Fi Connection through community servers); the usual DS core stays
# melonDS. Its own script, so building it never rebuilds the cores of cores/build-core.sh. Its CMake project fetches
# melonDS and its libraries as source at the versions it pins. Run in MSYS2's MINGW64 shell.
# Output: build/cores/melondsds/melondsds_libretro.dll, LICENSE and SOURCE.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
jobs=${JOBS:-$(nproc)}
repo=JesseTG/melonds-ds
rev=f394adbacb5722ee97c1b37c8064da9a25818310
name=melondsds_libretro
src="$root/build/src-melondsds"
work="$root/build/cmake-melondsds"
out="$root/build/cores/melondsds"
mkdir -p "$out"

if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
git -C "$src" fetch -q --depth=1 origin "$rev"
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"

for patch in "$root"/cores/patches/melondsds-*.patch; do
  [[ -f "$patch" ]] || continue
  if ! git -C "$src" apply --reverse --check "$patch" 2>/dev/null; then
    echo "Applying $(basename "$patch")"
    git -C "$src" apply "$patch"
  fi
done

# Static C++ runtime and winpthreads, so the DLL needs nothing beyond Windows itself. Software rendering, as on the
# iPhone (the picture matches the usual DS core's); the x86-64 JIT is on; networking (libslirp) is what online needs.
export LDFLAGS="-static -static-libgcc -static-libstdc++"
cmake -S "$src" -B "$work" -G Ninja -Wno-deprecated -DCMAKE_BUILD_TYPE=Release -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
  -DCMAKE_SHARED_LINKER_FLAGS="$LDFLAGS" -DENABLE_JIT=ON -DENABLE_OPENGL=OFF -DENABLE_NETWORKING=ON \
  -DTRACY_ENABLE=OFF -DBUILD_TESTING=OFF
cmake --build "$work" --target "$name" -j "$jobs"
dll=$(find "$work" -name "$name.dll" | head -1)
[[ -n "$dll" ]] || { echo "error: $name.dll wasn't built" >&2; exit 1; }

strip -s "$dll"
cp "$dll" "$out/"
cp "$src/LICENSE" "$out/$name.LICENSE.txt"
echo "https://github.com/$repo/tree/$rev" > "$out/$name.SOURCE.txt"

echo "Imports of $name.dll:"
objdump -p "$out/$name.dll" | grep "DLL Name" | sort -u
if objdump -p "$out/$name.dll" | grep "DLL Name" | grep -Eiq "libstdc|libgcc|libwinpthread"; then
  echo "error: $name.dll still needs a MinGW runtime DLL" >&2
  exit 1
fi
