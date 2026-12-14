#!/usr/bin/env bash
# Builds RPCS3 (PlayStation 3, GPL-2.0-only, github.com/RPCS3/rpcs3) from source at a pinned revision, the way its own
# Windows clang CI does (.ci/build-windows-clang.sh): MSYS2 clang64 with MSYS2's Qt 6, LLVM and FFmpeg packages.
# Differences: no Discord presence, and nothing downloaded at build time (no compatibility list, controller database
# or translations). Kestrel Lab starts it as a separate program on the player's own games and firmware.
# Output: build/emulators/rpcs3 (rpcs3.exe and the libraries it needs, LICENSE.txt, SOURCE.txt).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
repo=RPCS3/rpcs3
rev=33afa21ffc9df88724b54fe610661dff569353ef
src="$root/build/src-rpcs3"
out="$root/build/emulators/rpcs3"
git config --global --add safe.directory '*'
if [[ ! -d "$src/.git" ]]; then
  git init -q "$src"
  git -C "$src" remote add origin "https://github.com/$repo.git"
fi
git -C "$src" fetch -q --depth=1 origin "$rev"
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"
cd "$src"
# shellcheck disable=SC2046
git submodule -q update --init --depth=1 $(awk '/path/ && !/llvm/ && !/ffmpeg/ && !/curl/ && !/FAudio/ && !/zlib/ { print $3 }' .gitmodules)
mkdir -p build && cd build
cmake .. -G Ninja \
  -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_C_COMPILER=clang -DCMAKE_CXX_COMPILER=clang++ \
  -DCMAKE_PREFIX_PATH=/clang64 \
  -DCMAKE_INSTALL_PREFIX=/usr \
  -DUSE_NATIVE_INSTRUCTIONS=OFF \
  -DUSE_PRECOMPILED_HEADERS=OFF \
  -DCMAKE_EXE_LINKER_FLAGS=-fuse-ld=lld -DCMAKE_MODULE_LINKER_FLAGS=-fuse-ld=lld -DCMAKE_SHARED_LINKER_FLAGS=-fuse-ld=lld \
  -DCMAKE_AR="$(command -v llvm-ar)" -DCMAKE_RANLIB="$(command -v llvm-ranlib)" \
  -DUSE_SYSTEM_CURL=ON \
  -DUSE_FAUDIO=OFF \
  -DUSE_SDL=ON -DUSE_SYSTEM_SDL=OFF \
  -DUSE_SYSTEM_FFMPEG=ON \
  -DUSE_SYSTEM_OPENAL=OFF \
  -DUSE_DISCORD_RPC=OFF \
  -DOpenGL_GL_PREFERENCE=LEGACY \
  -DWITH_LLVM=ON -DLLVM_DIR=/clang64/lib/cmake/llvm -DSTATIC_LINK_LLVM=ON \
  -DVulkan_LIBRARY=/clang64/lib/libvulkan-1.dll.a \
  -DBUILD_RPCS3_TESTS=OFF -DRUN_RPCS3_TESTS=OFF
ninja
# The libraries rpcs3.exe needs (Qt, FFmpeg, ...), copied beside it by upstream's own script.
cmake -DMSYS2_CLANG_BIN="$(cygpath -w /clang64/bin)" -DMSYS2_USR_BIN="$(cygpath -w /usr/bin)" -Dexe=./bin/rpcs3.exe \
  -P ../buildfiles/cmake/CopyRuntimeDependencies.cmake
rm -rf "$out"
mkdir -p "$out"
cp -r ./bin/. "$out/"
# The Vulkan loader comes with the graphics driver (System32). RPCS3 stops with "vulkan-1.dll was incorrectly
# installed" when it finds its own copy beside it, which the dependency script copies from MSYS2.
rm -f "$out/vulkan-1.dll"
cp ../LICENSE "$out/LICENSE.txt"
echo "https://github.com/$repo/tree/$rev" > "$out/SOURCE.txt"
du -sh "$out"
ls "$out"
