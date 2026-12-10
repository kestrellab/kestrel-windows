#!/usr/bin/env bash
# Builds n3ds_crypto.dll, the iPhone app's 3DS game decryption library (kestrellab/switch-interp-lab,
# Tools/n3ds-crypto, GPL-3.0-or-later), for Windows with MinGW-w64, at a pinned revision and with its sources
# unchanged: win/ supplies CommonCrypto (on Windows CNG) and the POSIX file calls. Then builds and runs the library's
# own test, which uses only made-up keys. Output: build/cores/n3ds_crypto/n3ds_crypto.dll (beside the cores).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
rev=0f21c31dcbae5bdbc48990070ed06be19e646922
src="$root/build/src-n3ds-crypto"
out="$root/build/cores/n3ds_crypto"
mkdir -p "$out"
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin https://github.com/kestrellab/switch-interp-lab.git
fi
git -C "$src" fetch -q --depth=1 --filter=blob:none origin "$rev"
git -C "$src" sparse-checkout set --no-cone '/Tools/n3ds-crypto/' '/LICENSE'
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"
lib="$src/Tools/n3ds-crypto"
flags=(-std=gnu11 -O2 -Wall -D_FILE_OFFSET_BITS=64 -DWIN32_LEAN_AND_MEAN -I"$here/win" -include "$here/win/n3ds_win.h")
sources=("$lib/n3c_common.c" "$lib/n3c_ncch.c" "$lib/n3c_inplace.c" "$lib/n3c_cia.c")
gcc "${flags[@]}" -shared -o "$out/n3ds_crypto.dll" "${sources[@]}" -Wl,--export-all-symbols -static-libgcc -lbcrypt
strip -s "$out/n3ds_crypto.dll"
cp "$lib/NOTICE.md" "$out/n3ds_crypto.NOTICE.md"
echo "https://github.com/kestrellab/switch-interp-lab/tree/$rev/Tools/n3ds-crypto" > "$out/n3ds_crypto.SOURCE.txt"
# The library's test: synthetic games encrypted and decrypted with made-up keys, compared byte for byte.
test_dir="$root/build/n3ds-test"
gcc "${flags[@]}" -o "$root/build/test_n3ds_crypto.exe" "$lib/test_n3ds_crypto.c" "$lib/n3ds_fixture.c" "${sources[@]}" -lbcrypt
rm -rf "$test_dir"
"$root/build/test_n3ds_crypto.exe" "$(cygpath -m "$test_dir")"
# A test-only tool (never shipped): a synthetic encrypted game and made-up keys, for trying decryption in the app.
mkdir -p "$root/build/n3ds-testtool"
gcc "${flags[@]}" -I"$lib" -o "$root/build/n3ds-testtool/make_test_game.exe" "$here/make_test_game.c" "$lib/n3ds_fixture.c" "${sources[@]}" -lbcrypt
objdump -p "$out/n3ds_crypto.dll" | grep "DLL Name"
