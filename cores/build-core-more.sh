#!/usr/bin/env bash
# Builds one of the iPhone app's later libretro cores as a Windows x64 DLL from its source, at the revision the iPhone
# pins (kestrellab/switch-interp-lab, branch app: Tools/build_core_extra.sh on cores/consoles-2 and cores/neogeo,
# Tools/build_core_consoles3.sh, Tools/build_core_consoles4.sh, Tools/build_core_arcade.sh), with its patches.
# Kept apart from build-core.sh so adding a core here never rebuilds the first ones (their cache keys hash that script).
# Run in MSYS2's MINGW64 shell. Output: build/cores/<core>/<name>.dll, its LICENSE and SOURCE.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
jobs=${JOBS:-$(nproc)}
# build: make (the core's libretro makefile, platform=win), cmake, rust (cargo, GNU target) or zig.
build=make
makefile=
args=()
license=
case "${1:-}" in
  # Neo Geo AES/MVS cartridges and the Neo Geo CD, with the player's own BIOS zips (cores/neogeo).
  geolith)    url=https://github.com/libretro/geolith-libretro;     rev=b165a0dfbfcb3b048f6da3f61cbeab2cc57f9a43; dir=libretro ;;
  # The second batch of consoles (cores/consoles-2).
  prosystem)  url=https://github.com/libretro/prosystem-libretro;   rev=8a88014287c7a01cd568067e5a557d0a2b2a051f; dir=. ;;
  a5200)      url=https://github.com/libretro/a5200;                rev=40c6f2f1ad4a3145b328d5baaf010fae6c7e752b; dir=. ;;
  gearcoleco) url=https://github.com/drhelius/Gearcoleco;           rev=cc4bea36410d185f97a706f78caf0a96b2d59095; dir=platforms/libretro ;;
  freeintv)   url=https://github.com/libretro/FreeIntv;             rev=23fdc03330c31dc7c866ef216a74baf25e4095e5; dir=. ;;
  mednafen_pcfx) url=https://github.com/libretro/beetle-pcfx-libretro; rev=c1650bad5fbdcc3c3ccd45e29e3983e1ccf16cff; dir=. ;;
  pokemini)   url=https://github.com/libretro/PokeMini;             rev=132111b76343559860532a1ccc094f93f1ed5650; dir=.; makefile=Makefile.libretro ;;
  # The third batch, and the fantasy consoles (cores/consoles-3).
  vecx)       url=https://github.com/libretro/libretro-vecx;        rev=dccff5402a16d1ea7c112095a8e42632bf149506; dir=.; makefile=Makefile.libretro; args=(HAS_GPU=0) ;;
  gw)         url=https://github.com/libretro/gw-libretro;          rev=91d599b951e7bfe7e040347f58667cba20074adc; dir=.; makefile=Makefile.libretro ;;
  mednafen_supergrafx) url=https://github.com/libretro/beetle-supergrafx-libretro; rev=9c11dcd213a79d57d2c86313971631af801f2cdc; dir=. ;;
  o2em)       url=https://github.com/libretro/libretro-o2em;        rev=679d6fec04963f6e70a7ec217e3d0ebb1fe472fc; dir=. ;;
  freechaf)   url=https://github.com/libretro/FreeChaF;             rev=76c7a84f1f7e80f3e6f2bba96fe100cb24e99124; dir=. ;;
  potator)    url=https://github.com/libretro/potator;              rev=227c5f6f3ce74d32e9002ce24c1420288559a860; dir=platform/libretro ;;
  uzem)       url=https://github.com/libretro/libretro-uzem;        rev=d991ee94547c8294abc1c4cb73d63116aa58b5bc; dir=.; makefile=Makefile.libretro; license=avr8.cpp ;;
  sameduck)   url=https://github.com/libretro/sameduck;             rev=040e19c379f00dae10afe0eb0c1b2b019b985bbe; dir=libretro ;;
  fake08)     url=https://github.com/jtothebell/fake-08;            rev=814991a2571ad3970e386cef48f3b148aa1c27b9; dir=platform/libretro ;;
  # Plain Lua (no LuaJIT), as on iPhone.
  lutro)      url=https://github.com/libretro/libretro-lutro;       rev=7784e02033bf9d786ba55ea1fd33cb0c06fc66b4; dir=.; args=(WANT_JIT=0) ;;
  lowresnx)   url=https://github.com/timoinutilis/lowres-nx;        rev=12aeb1690108c5fe3f404475d59f86a12a21949d; dir=platform/LibRetro ;;
  jaxe)       url=https://github.com/kurtjd/jaxe;                   rev=c767afd785e01a15bcd575a2d93b737add82b675; dir=.; makefile=Makefile.libretro ;;
  # Its makefile sets its own link flags, so the static runtimes come in through the compiler drivers.
  emuscv)     url=https://gitlab.com/MaaaX-EmuSCV/libretro-emuscv;  rev=33900ce24f45c429b533fdae7844e04d64a9a1b9; dir=.; makefile=Makefile.libretro; license=licence.txt
              args=("CC=gcc -static" "CXX=g++ -static") ;;
  arduous)    url=https://github.com/libretro/arduous;              rev=831b83e67ad46e8c86b8165649ff81bc6fc6c157; dir=.; build=cmake; args=(-DWERROR=OFF) ;;
  wasm4)      url=https://github.com/aduros/wasm4;                  rev=a79314df03c7c859239f81a3958152c09c3aeaf9; dir=runtimes/native; build=cmake; args=(-DLIBRETRO=ON -DWASM_BACKEND=wasm3) ;;
  # Desktop OpenGL through Kestrel Lab's GL host (iPhone: OpenGL ES 3).
  vircon32)   url=https://github.com/vircon32/vircon32-libretro;    rev=8b4ff35efb0f3a4c2599fa85ec0e588713f83182; dir=.; build=cmake ;;
  tic80)      url=https://github.com/nesbox/TIC-80;                 rev=f0b6a95eb1c1ae8d522ec9468cadb810abdd4f3a; dir=.; build=cmake
              args=(-DBUILD_PLAYER=OFF -DBUILD_SOKOL=OFF -DBUILD_SDL=OFF -DBUILD_DEMO_CARTS=OFF -DBUILD_LIBRETRO=ON
                    -DBUILD_WITH_MRUBY=OFF -DBUILD_TOOLS=OFF -DBUILD_STATIC=ON) ;;
  # The fourth batch (cores/consoles-4).
  zcdi)       url=https://github.com/pastisme/zcdi;                 rev=59deaf8e378113af126a66c449d0ab3002a25594; dir=.; build=cmake; args=(-DZCDI_ENABLE_LIBRETRO=ON -DZCDI_BUILD_TESTS=OFF) ;;
  jollycv)    url=https://github.com/libretro/jollycv;              rev=2790d59c7194d29e83f8603ffd7e9da17f11575e; dir=libretro ;;
  vemulator)  url=https://github.com/libretro/vemulator-libretro;   rev=27a062f6ae532e5028e4fb54f523cc689e78146a; dir=. ;;
  uw8)        url=https://github.com/libretro/uw8-libretro;         rev=1a64f4bde9662cb3dc04214d2b9f8ead19c85f0a; dir=.; license=UNLICENSE ;;
  gametank)   url=https://github.com/SundownerSport/gametank-libretro; rev=b9d0436ba70786912e9ef2dda9b3b3ee8e1c3c13; dir=. ;;
  uxn)        url=https://codeberg.org/iyzsong/uxn-libretro;        rev=2037b34ee0bf5f3914c38e0aafd145ece170b0f6; dir=.; build=zig ;;
  hyperscanemu) url=https://github.com/AloysHF/HyperScanEmu;        rev=704a6eba6a4d9327eaa3c33caebb84c4fe2d296d; dir=.; build=rust ;;
  playdiaemu) url=https://github.com/AloysHF/PlaydiaEmu;            rev=9fd4ee03487eccd24642d233642787ec692cb41f; dir=.; build=rust ;;
  # Arcade: MAME 0.289 (libretro port) with the iPhone's set of drivers (cores/mame-sources.txt). A PC keeps MAME's
  # recompilers (the iPhone builds NOASM=1).
  mame)       url=https://github.com/libretro/mame;                 rev=cbcc82810e126c0fdb6fbae4ecef66bf71ff3dde; dir=.; build=mame; license=COPYING ;;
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
# No game files from the source tree (test ROMs and the like) ever reach a build; the cores here build none of them.
git -C "$src" -c advice.detachedHead=false checkout -q --detach "$rev"
git -C "$src" submodule update -q --init --recursive --depth 1 2>/dev/null || git -C "$src" submodule update -q --init --recursive

for patch in "$root"/cores/patches/"$core"-*.patch; do
  [[ -f "$patch" ]] || continue
  if ! git -C "$src" apply --reverse --check "$patch" 2>/dev/null; then
    echo "Applying $(basename "$patch")"
    git -C "$src" apply "$patch"
  fi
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
  cmake)
    work="$root/build/cmake-$core"
    cmake -S "$src/$dir" -B "$work" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
      -DCMAKE_SHARED_LINKER_FLAGS="$LDFLAGS" -DCMAKE_EXE_LINKER_FLAGS="$LDFLAGS" ${args[@]+"${args[@]}"}
    cmake --build "$work" --target "${core}_libretro" -j "$jobs"
    dll=$(find "$work" -name "${core}_libretro.dll" | head -1)
    ;;
  rust)
    # The GNU target links with MinGW like the other cores; its own runtime is static.
    (cd "$src" && RUSTFLAGS="-C target-feature=+crt-static" cargo build --release --locked -p "$core-libretro" \
      --target x86_64-pc-windows-gnu --target-dir "$root/build/cargo-$core")
    dll=$(find "$root/build/cargo-$core/x86_64-pc-windows-gnu/release" -maxdepth 1 -name '*.dll' | head -1)
    ;;
  zig)
    # Zig isn't an MSYS2 package for MINGW64: its own release, the compiler only (a build tool, like CMake).
    if ! command -v zig >/dev/null; then
      zigver=0.17.1
      curl -sSfL -o "$root/build/zig.zip" "https://ziglang.org/download/$zigver/zig-x86_64-windows-$zigver.zip"
      (cd "$root/build" && unzip -q -o zig.zip)
      export PATH="$root/build/zig-x86_64-windows-$zigver:$PATH"
    fi
    zig version
    # Uxn's zuxn library comes from Zig's own fetch (into zig-pkg), so its patches apply there: cores/patches/zuxn.
    (cd "$src" && zig build --fetch)
    for patch in "$root"/cores/patches/zuxn/*.patch; do
      [[ -f "$patch" ]] || continue
      for pkg in "$src"/zig-pkg/zuxn-*/; do
        rel="zig-pkg/$(basename "$pkg")"
        git -C "$src" apply --reverse --check --directory="$rel" "$patch" 2>/dev/null \
          || { echo "Applying zuxn/$(basename "$patch") in $rel"; git -C "$src" apply --directory="$rel" "$patch"; }
      done
    done
    (cd "$src" && zig build --release=fast -Dtarget=x86_64-windows-gnu --prefix "$root/build/zig-$core")
    # build.zig names the library uxn_libretro.so whatever the target; on Windows it is a DLL all the same.
    dll=$(find "$root/build/zig-$core" \( -name '*.dll' -o -name '*.so' \) | head -1)
    ;;
  mame)
    # The runner's ANDROID_NDK_HOME (a Windows path) makes Makefile.libretro stop, even for a Windows build.
    unset ANDROID_NDK_HOME ANDROID_NDK_ROOT ANDROID_NDK ANDROID_NDK_LATEST_HOME
    sources=$(grep -v '^\s*#' "$root/cores/mame-sources.txt" | grep . | paste -sd, -)
    echo "MAME drivers: $sources"
    # ccache (restored by the workflow) makes a rebuild after a small change take minutes, not an hour.
    # Makefile.libretro passes CC on as one word (OVERRIDE_CC=$(CC)), so ccache comes in by masquerading as gcc and g++
    # (copies of ccache.exe under those names, first on the PATH; ccache then finds the real compiler after itself).
    if command -v ccache >/dev/null; then
      mkdir -p "$root/build/ccache-bin"
      cp "$(command -v ccache)" "$root/build/ccache-bin/gcc.exe"
      cp "$(command -v ccache)" "$root/build/ccache-bin/g++.exe"
      export PATH="$root/build/ccache-bin:$PATH"
      ccache -z >/dev/null || true
    fi
    make -C "$src" -f Makefile.libretro -j"$jobs" platform=win CC=gcc CXX=g++ AR=ar SUBTARGET=arcade "SOURCES=$sources" \
      PYTHON_EXECUTABLE=python3 PTR64=1
    command -v ccache >/dev/null && ccache -s || true
    # The arcade subtarget links arcade_libretro.dll (a full build, mame_libretro.dll).
    dll=$(find "$src" -maxdepth 1 \( -name 'mame*_libretro.dll' -o -name 'arcade_libretro.dll' \) | head -1)
    ;;
esac
[[ -f $dll ]] || { echo "error: no DLL built for $core" >&2; exit 1; }
name=$(basename "$dll"); name=${name%.*}
# The cores load by their libretro names (mame_libretro, uxn_libretro...), whatever the build calls the file.
case $core in
  mame) name=mame_libretro ;;
  uxn|hyperscanemu|playdiaemu|uw8) name=${core}_libretro ;;
esac
strip -s "$dll"
cp "$dll" "$out/$name.dll"
for candidate in $license LICENSE LICENSE.md LICENSE.MD LICENSE.txt LICENCE.txt COPYING License.txt licence.txt UNLICENSE; do
  if [[ -f "$src/$candidate" ]]; then cp "$src/$candidate" "$out/$name.LICENSE.txt"; break; fi
done
echo "$url/tree/$rev" > "$out/$name.SOURCE.txt"

echo "Imports of $name.dll:"
objdump -p "$out/$name.dll" | grep "DLL Name" | sort -u
if objdump -p "$out/$name.dll" | grep "DLL Name" | grep -Eiq "libstdc|libgcc|libwinpthread|zlib1|libssp|SDL2"; then
  echo "error: $name.dll still needs a MinGW runtime DLL" >&2
  exit 1
fi
ls -la "$out"
