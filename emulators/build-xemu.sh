#!/usr/bin/env bash
# Builds xemu (original Xbox, github.com/xemu-project/xemu, QEMU-based: GPL-2.0 as a whole, its files GPL-2.0-or-later
# or more permissive) from source at a pinned release with MSYS2 clang64: its own build.sh, the i386 system emulator
# only. Its other libraries (SDL 3, imgui, glslang, volk and the rest) come as source through its meson wraps, at the
# versions it pins (libslirp too); MSYS2 supplies glib, pixman, libepoxy, libsamplerate, libusb, OpenSSL and curl. It runs
# as a program of its own beside Kestrel Lab (not inside it). Kestrel Lab starts it on the player's own games, BIOS,
# MCPX boot ROM and hard disk image; none of them is downloaded or included.
# Output: build/emulators/xemu (xemu.exe and the libraries it needs, LICENSE.txt, SOURCE.txt).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
repo=xemu-project/xemu
tag=v0.8.140
rev=04ff7fb4a750496e311498550bfb8ce5f54b7534
src="$root/build/src-xemu"
out="$root/build/emulators/xemu"
git config --global --add safe.directory '*'
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" config core.autocrlf false
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
# The tag too, so its version script (git describe) names the release.
git -C "$src" fetch -q --depth=1 origin "refs/tags/$tag:refs/tags/$tag"
git -C "$src" -c advice.detachedHead=false checkout -q --force --detach "$rev"
for patch in "$here"/patches/xemu-*.patch; do
  [[ -e "$patch" ]] || continue
  git -C "$src" apply --ignore-whitespace "$patch"
done
# dsp56300 (the MCPX audio DSP, MIT, Rust), which xemu would otherwise download ready-made: built here from its tagged
# source with MSYS2's Rust, its crates fetched as source by cargo at the versions its Cargo.lock pins (xemu-0002).
dsp_tag=v0.1.3
dsp_rev=bde7c233a447d32d558c48cb4438e1425fe0bbcc
dsp_src="$root/build/src-dsp56300"
if [[ ! -d "$dsp_src/.git" ]]; then
  git init -q "$dsp_src"
  git -C "$dsp_src" config core.autocrlf false
  git -C "$dsp_src" remote add origin https://github.com/xemu-project/dsp56300.git
fi
git -C "$dsp_src" fetch -q --depth=1 origin "$dsp_rev"
git -C "$dsp_src" -c advice.detachedHead=false checkout -q --force --detach "$dsp_rev"
(cd "$dsp_src" && rm -f rust-toolchain.toml && cargo build --release --locked -p dsp56300-emu-ffi)
dsp_lib=$(find "$dsp_src/target" -path '*/release/libdsp56300_emu_ffi.a' | head -1)
[[ -n "$dsp_lib" ]] || { echo "libdsp56300_emu_ffi.a is missing"; exit 1; }
dsp_out="$src/subprojects/dsp56300/dsp56300-${dsp_tag#v}-x86_64-pc-windows-gnu"
mkdir -p "$dsp_out/lib" "$dsp_out/include"
cp "$dsp_lib" "$dsp_out/lib/"
cp "$dsp_src/crates/emu-ffi/include/dsp56300.h" "$dsp_out/include/"
cd "$src"
# The version xemu shows, as its own source packages carry it (xemu-0003 reads these first).
printf '%s' "${tag#v}" > XEMU_VERSION
printf '%s' "$rev" > XEMU_COMMIT
# Its build.sh: configure for i386-softmmu with -DXBOX=1, make qemu-system-i386w.exe, and copy it to dist/xemu.exe with
# the DLLs it loads (get_deps.py). No update check: Kestrel Lab's builds carry the version they were made with.
./build.sh --disable-werror
rm -rf "$out" && mkdir -p "$out"
cp -r dist/. "$out/"
[[ -f "$out/xemu.exe" ]] || { echo "xemu.exe is missing"; exit 1; }
python3 ./scripts/gen-license.py --platform windows > "$out/LICENSE.txt" 2>/dev/null || cp LICENSE "$out/LICENSE.txt"
cp COPYING "$out/COPYING.txt"
cp "$dsp_src/LICENSE" "$out/dsp56300.LICENSE.txt"
echo "https://github.com/$repo/tree/$rev ($tag, built with emulators/build-xemu.sh from Kestrel Lab)" > "$out/SOURCE.txt"
ls -la "$out"
