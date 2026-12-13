#!/usr/bin/env bash
# Builds kestrel_ra.dll, RetroAchievements for the libretro cores: rcheevos v12.5.0 (MIT,
# github.com/RetroAchievements/rcheevos) from its sources at the tag, unchanged, with Kestrel Lab's own layer over its
# rc_client (kestrel_ra.c, from the iPhone app). libretro.h comes from libretro-common at a pinned commit. Statically
# linked with MinGW-w64: the DLL imports only Windows' own libraries. Then a small test loads it and calls kra_init
# and kra_user_agent_clause (no network). Output: build/cores/kestrel_ra/kestrel_ra.dll (it goes in cores\).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
rcheevos_tag=v12.5.0
rcheevos_rev=1433173220a7eaede6a9ed7a18e94117be1821e0
libretro_rev=ae22debd425c33fe355ac2e51d9a140d7e8b3fa6
# libchdr (BSD-3-Clause, github.com/rtissera/libchdr) with its bundled lzma, miniz and zstd: CHD discs for hashing.
libchdr_rev=72db197125ab29f1ef3bec4066884ec0e10851c8
chdr="$root/build/src-libchdr"
rc="$root/build/src-rcheevos"
lr="$root/build/src-libretro-common"
out="$root/build/cores/kestrel_ra"
mkdir -p "$out"

fetch() { # fetch <dir> <url> <revision> [sparse paths...]
  local dir=$1 url=$2 rev=$3
  shift 3
  if [[ ! -d "$dir/.git" ]]; then
    git init -q "$dir"
    git -C "$dir" remote add origin "$url"
  fi
  git -C "$dir" fetch -q --depth=1 --filter=blob:none origin "$rev"
  if (($#)); then git -C "$dir" sparse-checkout set --no-cone "$@"; fi
  git -C "$dir" -c advice.detachedHead=false checkout -q --detach "$rev"
  test "$(git -C "$dir" rev-parse HEAD)" = "$rev"
}
fetch "$rc" https://github.com/RetroAchievements/rcheevos.git "$rcheevos_rev" '/include/' '/src/' '/LICENSE'
fetch "$lr" https://github.com/libretro/libretro-common.git "$libretro_rev" '/include/libretro.h' '/include/retro_common_api.h'
fetch "$chdr" https://github.com/rtissera/libchdr.git "$libchdr_rev"
cmake -S "$chdr" -B "$chdr/out" -G "MSYS Makefiles" -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF \
  -DCHDR_WANT_TESTS=OFF -DWITH_SYSTEM_ZLIB=OFF -DWITH_SYSTEM_ZSTD=OFF -DCMAKE_POSITION_INDEPENDENT_CODE=ON >/dev/null
cmake --build "$chdr/out" --target chdr-static -j4 >/dev/null
mapfile -t chdr_libs < <(find "$chdr/out" -name '*.a' | sort)
echo "libchdr: ${#chdr_libs[@]} libraries"
git -C "$rc" fetch -q --depth=1 origin "refs/tags/$rcheevos_tag:refs/tags/$rcheevos_tag"
test "$(git -C "$rc" rev-parse "$rcheevos_tag^{commit}")" = "$rcheevos_rev"

mapfile -t sources < <(find "$rc/src" -name '*.c' | sort)
echo "rcheevos $rcheevos_tag: ${#sources[@]} source files"
flags=(-std=gnu11 -O2 -Wall -Wno-unused-function -DRC_CLIENT_SUPPORTS_HASH=1 -DKRA_BUILD_DLL
       -I"$here" -I"$rc/include" -I"$rc/src" -I"$lr/include" -I"$chdr/include")
gcc "${flags[@]}" -shared -o "$out/kestrel_ra.dll" "$here/kestrel_ra.c" "$here/kestrel_ra_discs.c" "${sources[@]}" \
  -Wl,--start-group "${chdr_libs[@]}" -l:libz.a -Wl,--end-group -static -static-libgcc
strip -s "$out/kestrel_ra.dll"
cp "$rc/LICENSE" "$out/kestrel_ra.rcheevos-LICENSE.txt"
cp "$chdr/LICENSE.txt" "$out/kestrel_ra.libchdr-LICENSE.txt"
{
  echo "rcheevos $rcheevos_tag: https://github.com/RetroAchievements/rcheevos/tree/$rcheevos_rev"
  echo "libretro.h: https://github.com/libretro/libretro-common/blob/$libretro_rev/include/libretro.h"
  echo "libchdr: https://github.com/rtissera/libchdr/tree/$libchdr_rev (with its bundled lzma, miniz and zstd)"
  echo "zlib: MSYS2's mingw-w64-x86_64-zlib, statically linked"
  echo "kestrel_ra_discs.c: from Texel 1.0.6's TexelCheevosDiscs.c (GPL-3.0, git.intrapixel.com/texel/Texel)"
  echo "kestrel_ra.c/.h: native/kestrel-ra in https://github.com/kestrellab/kestrel-windows"
} > "$out/kestrel_ra.SOURCE.txt"

# Only the kra_* functions are exported.
exports=$(objdump -p "$out/kestrel_ra.dll" | sed -n '/Ordinal\/Name Pointer/,/^$/p' | grep -E '^\s*\[ *[0-9]+\]' | awk '{print $NF}')
echo "$exports"
if echo "$exports" | grep -qv '^kra_'; then echo "kestrel_ra.dll exports more than kra_*"; exit 1; fi
for name in kra_init kra_http_done kra_user_agent_clause kra_set_hardcore kra_hardcore kra_load_game kra_do_frame; do
  echo "$exports" | grep -qx "$name" || { echo "kestrel_ra.dll doesn't export $name"; exit 1; }
done

# Statically linked: only Windows' own DLLs may be imported.
imports=$(objdump -p "$out/kestrel_ra.dll" | grep "DLL Name" | awk '{print $3}')
echo "$imports"
while read -r dll; do
  case "${dll,,}" in
    kernel32.dll|msvcrt.dll|ucrtbase.dll|api-ms-win-*.dll|advapi32.dll|user32.dll|ws2_32.dll|bcrypt.dll|shell32.dll|ole32.dll) ;;
    *) echo "kestrel_ra.dll imports $dll, which isn't part of Windows"; exit 1 ;;
  esac
done <<< "$imports"

# The layer's test: load the DLL, set it up, read the User-Agent clause. No network.
gcc -std=gnu11 -O2 -Wall -o "$root/build/test_kestrel_ra.exe" "$here/test_kestrel_ra.c"
"$root/build/test_kestrel_ra.exe" "$(cygpath -w "$out/kestrel_ra.dll")"
