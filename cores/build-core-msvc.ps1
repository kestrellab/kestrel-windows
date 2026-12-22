# Builds one of the large libretro cores whose Windows builds use Microsoft's compiler (PPSSPP, Dolphin, Play!,
# Azahar, PCSX2) as a Windows x64 DLL from source, at the revision the iOS app pins (kestrellab/switch-interp-lab, branch
# app, Tools/build_core_*.sh), with the iOS patches that apply off iOS. Run from a Visual Studio x64 developer
# shell. Output: build/cores/<core>/<core>_libretro.dll, LICENSE and SOURCE.
param([Parameter(Mandatory)][string]$Core)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/.."
$src = "$root/build/src-$Core"
$work = "$root/build/cmake-$Core"
$out = "$root/build/cores/$Core"
New-Item -ItemType Directory -Force $out | Out-Null

# Static C++ runtime: the DLL needs nothing beyond Windows itself.
$cxxflags = $null; $cflags = $null
$common = @('-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release', '-DCMAKE_POLICY_VERSION_MINIMUM=3.5',
  '-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded', '-DCMAKE_POLICY_DEFAULT_CMP0091=NEW', '-DCMAKE_C_COMPILER=cl', '-DCMAKE_CXX_COMPILER=cl')
switch ($Core) {
  'ppsspp' {
    $repo = 'hrydgard/ppsspp'; $rev = '77106069bf68fd80d4a7a5a519ae9d06b5677c4b'
    $modules = @('libretro/libretro-common', 'ext/armips', 'ext/glslang', 'ext/SPIRV-Cross', 'ext/rapidjson', 'ext/miniupnp',
      'ext/zstd', 'ext/cpu_features', 'ext/rcheevos', 'ext/libchdr', 'ext/lua', 'ext/freetype', 'ext/nanosvg',
      'ext/aemu_postoffice', 'ext/discord-rpc', 'ext/OpenXR-SDK')
    # PC: the x86-64 JIT (iPhone: IR interpreter only). FFmpeg for videos comes prebuilt in PPSSPP's own ffmpeg
    # submodule, which is source plus its build scripts; it is off until it can be built here from that source.
    $options = @('-DLIBRETRO=ON', '-DUSE_FFMPEG=OFF', '-DUSE_DISCORD=OFF', '-DUSE_MINIUPNPC=OFF', '-DUSE_SYSTEM_LIBPNG=OFF',
      '-DUSE_CCACHE=OFF', '-DHEADLESS=OFF', '-DUNITTEST=OFF')
    # draw_text_uwp.cpp, which a libretro build can't compile and doesn't use, is left out (see the file).
    $options += "-DCMAKE_PROJECT_INCLUDE=$root/cores/msvc/ppsspp-libretro.cmake"
    $target = 'ppsspp_libretro'; $patches = @('ppsspp-0002-*', 'ppsspp-0003-*'); $license = 'LICENSE.TXT'
  }
  'dolphin' {
    $repo = 'libretro/dolphin'; $rev = '0863ee3700978e826b0d95b72d4742e537a7325b'
    $modules = @('Externals/SFML/SFML', 'Externals/Vulkan-Headers', 'Externals/VulkanMemoryAllocator', 'Externals/bzip2/bzip2',
      'Externals/cpp-optparse/cpp-optparse', 'Externals/curl/curl', 'Externals/enet/enet', 'Externals/fmt/fmt',
      'Externals/glslang/glslang', 'Externals/imgui/imgui', 'Externals/implot/implot', 'Externals/libspng/libspng',
      'Externals/lz4/lz4', 'Externals/mGBA/mgba', 'Externals/minizip-ng/minizip-ng', 'Externals/pugixml/pugixml',
      'Externals/spirv_cross/SPIRV-Cross', 'Externals/tinygltf/tinygltf', 'Externals/xxhash/xxHash',
      'Externals/zlib-ng/zlib-ng', 'Externals/zstd/zstd', 'Externals/cpp-ipc/cpp-ipc', 'Externals/rcheevos/rcheevos',
      'Externals/cubeb/cubeb', 'Externals/hidapi/hidapi-src', 'Externals/libusb/libusb', 'Externals/watcher/watcher',
      'Externals/wil', 'Externals/miniupnpc/miniupnp', 'Externals/SDL/SDL')
    # Left out: Externals/Qt and Externals/FFmpeg-bin are prebuilt binaries; gtest and libadrenotools aren't used.
    # PC: the JIT and fastmem stay (iPhone: cached interpreter). The iOS-only patches (MoltenVK path, simulator
    # limits) are left out.
    $options = @('-DLIBRETRO=ON', '-DENABLE_VULKAN=ON', '-DUSE_MGBA=ON', '-DENABLE_QT=OFF', '-DENABLE_NOGUI=OFF',
      '-DENABLE_TESTS=OFF', '-DUSE_DISCORD_PRESENCE=OFF', '-DENABLE_AUTOUPDATE=OFF', '-DENCODE_FRAMEDUMPS=OFF',
      '-DENABLE_ANALYTICS=OFF', '-DUSE_UPNP=OFF')
    # [[clang::musttail]] is unknown to MSVC (warning C5030), and Dolphin builds with warnings as errors.
    $cxxflags = '/wd5030'
    $target = 'dolphin_libretro'
    $patches = @('dolphin-0003-*', 'dolphin-0004-*', 'dolphin-0005-*', 'dolphin-0006-*', 'dolphin-0007-*', 'dolphin-0008-*', 'dolphin-0009-*', 'dolphin-0010-*', 'dolphin-0011-*', 'dolphin-0012-*', 'dolphin-0013-*', 'dolphin-0014-*')
    $license = 'COPYING'
  }
  'play' {
    $repo = 'jpd002/Play-'; $rev = '1f27232772e484bfb79364b751b84f41f4c87481'; $modules = @('*')
    # PC: Play!'s x86-64 code generator (iPhone: the interpreter Tools/play-interp adds).
    # The runner's OpenSSL is a prebuilt binary; Play! finds it on its own, so it is hidden (cores are built from source).
    $options = @('-DBUILD_PLAY=OFF', '-DBUILD_TESTS=OFF', '-DBUILD_LIBRETRO_CORE=ON', '-DENABLE_AMAZON_S3=OFF',
      '-DCMAKE_DISABLE_FIND_PACKAGE_OpenSSL=ON')
    $target = 'play_libretro'; $patches = @(); $license = 'License.txt'
    # Its Framework tests a Windows SDK macro that current SDKs no longer define.
    $cxxflags = "/FI$root/cores/msvc/play-compat.h"; $cflags = $cxxflags
  }
  'azahar' {
    $repo = 'azahar-emu/azahar'; $rev = '6f293a24daa292bd02b4ffee1a2adb5435e1ae00'; $modules = @('*')
    # PC: Dynarmic JIT and the OpenGL renderer, with the Vulkan one too for games that choose it (citra_graphics_api;
    # OpenGL stays Kestrel Lab's default). The iPhone patches are for its JIT-less, Vulkan-on-Metal build; the ones
    # about screen layout apply everywhere, and so do two upstream renderer fixes and async shaders (0008-0010).
    $options = @('-DENABLE_LIBRETRO=ON', '-DENABLE_QT=OFF', '-DENABLE_SDL2=OFF', '-DENABLE_SDL2_FRONTEND=OFF',
      '-DENABLE_TESTS=OFF', '-DENABLE_ROOM=OFF', '-DENABLE_WEB_SERVICE=OFF', '-DENABLE_OPENGL=ON', '-DENABLE_VULKAN=ON',
      '-DENABLE_SOFTWARE_RENDERER=ON', '-DENABLE_CUBEB=OFF', '-DENABLE_OPENAL=OFF', '-DENABLE_LTO=OFF',
      '-DCITRA_WARNINGS_AS_ERRORS=OFF', '-DCITRA_USE_PRECOMPILED_HEADERS=OFF')
    # A header that uses std::string without including it; newer MSVC headers no longer bring it in.
    $cxxflags = "/FI$root/cores/msvc/std-compat.h"
    $target = 'azahar_libretro'; $patches = @('azahar-0003-*', 'azahar-0004-*', 'azahar-0006-*', 'azahar-0007-*', 'azahar-0008-*', 'azahar-0009-*', 'azahar-0010-*', 'azahar-0011-*', 'azahar-0015-*', 'azahar-0016-*'); $license = 'license.txt'
    # Upstream makes some warnings errors (/we4189...); the libretro build leaves variables unused that the desktop
    # build uses, so they stay warnings here.
    $prepare = { (Get-Content "$src/src/CMakeLists.txt") -replace '/we(\d{4})', '/w1$1' | Set-Content "$src/src/CMakeLists.txt" }
  }
  'pcsx2' {
    # PlayStation 2 with the player's own BIOS (the iPhone uses ARMSX2, PCSX2's ARM fork, the same way). This is the
    # libretro team's PCSX2 core: the x86-64 recompilers, and the OpenGL renderer through the host. No submodules;
    # its GameIndex is built in.
    $repo = 'libretro/ps2'; $rev = '6e8791da85006393d5d5f5af87457f68c3669338'; $modules = @()
    $options = @()
    $target = 'pcsx2_libretro'; $patches = @('pcsx2-0001-*', 'pcsx2-0002-*'); $license = 'COPYING.GPLv3'
  }
  default { throw "Unknown core $Core (ppsspp, dolphin, play, azahar, pcsx2)" }
}
$name = "${Core}_libretro"

if (-not (Test-Path "$src/.git")) {
  git init -q $src
  git -C $src remote add origin "https://github.com/$repo.git"
}
git -C $src fetch -q --depth=1 origin $rev
git -C $src -c advice.detachedHead=false checkout -q --detach $rev
if ($modules.Count -eq 0) { }
elseif ($modules -contains '*') { git -C $src submodule update -q --init --recursive --depth 1 --jobs 8 }
else { git -C $src submodule update -q --init --recursive --depth 1 --jobs 8 -- @modules }
if ($LASTEXITCODE -ne 0) { throw 'submodules' }

foreach ($pattern in $patches) {
  foreach ($patch in Get-ChildItem "$root/cores/patches/$pattern.patch") {
    git -C $src apply --reverse --check $patch 2>$null
    if ($LASTEXITCODE -ne 0) {
      "Applying $($patch.Name)"
      git -C $src apply $patch
      if ($LASTEXITCODE -ne 0) { throw "patch $($patch.Name)" }
    }
  }
}

if ($prepare) { & $prepare }

# Extra flags go through the environment, so CMake keeps its own defaults (/EHsc /GR...).
if ($cxxflags) { $env:CXXFLAGS = $cxxflags }
if ($cflags) { $env:CFLAGS = $cflags }
cmake -S $src -B $work @common @options
if ($LASTEXITCODE -ne 0) { throw 'configure' }
cmake --build $work --target $target --parallel
if ($LASTEXITCODE -ne 0) { throw 'build' }

$dll = Get-ChildItem $work -Recurse -Filter "$name.dll" | Select-Object -First 1
if (-not $dll) { throw "$name.dll not found" }
Copy-Item $dll.FullName $out/
# Support files the core reads from the system folder at run time (as the iPhone app ships them); Kestrel Lab copies
# cores/<core>_libretro_assets into the System folder the first time the core runs.
switch ($Core) {
  'dolphin' {
    $assets = New-Item -ItemType Directory -Force "$out/${name}_assets/dolphin-emu/Sys"
    foreach ($item in 'GameSettings', 'GC', 'Wii', 'Shaders', 'Maps', 'Load', 'codehandler.bin', 'totaldb.dsy', 'wiitdb-en.txt') {
      if (Test-Path "$src/Data/Sys/$item") { Copy-Item -Recurse "$src/Data/Sys/$item" $assets }
    }
  }
  'ppsspp' {
    $assets = New-Item -ItemType Directory -Force "$out/${name}_assets/PPSSPP"
    foreach ($item in 'compat.ini', 'flash0', 'ppge_atlas.meta', 'ppge_atlas.zim', 'font_atlas.meta', 'font_atlas.zim',
        'asciifont_atlas.meta', 'asciifont_atlas.zim', 'langregion.ini', 'adhoc-servers.json', 'infra-dns.json') {
      if (Test-Path "$src/assets/$item") { Copy-Item -Recurse "$src/assets/$item" $assets }
    }
    New-Item -ItemType Directory -Force "$assets/lang" | Out-Null
    if (Test-Path "$src/assets/lang/en_US.ini") { Copy-Item "$src/assets/lang/en_US.ini" "$assets/lang/" }
  }
  'pcsx2' {
    # PCSX2's own patch collection, for the widescreen and no-interlacing patches of games the core has none built in
    # for (pcsx2-0002): zipped flat from its source at a fixed revision, as PCSX2 reads it, into resources/patches.zip.
    $collection = "$root/build/src-pcsx2_patches"
    if (-not (Test-Path "$collection/.git")) {
      git init -q $collection
      git -C $collection remote add origin https://github.com/PCSX2/pcsx2_patches.git
    }
    git -C $collection fetch -q --depth=1 origin 835dc05900b9d2360eaccda5f7d75e94ed1241a3
    git -C $collection -c advice.detachedHead=false checkout -q --detach FETCH_HEAD
    if ($LASTEXITCODE -ne 0) { throw 'pcsx2_patches' }
    $assets = New-Item -ItemType Directory -Force "$out/${name}_assets/pcsx2/resources"
    $pnach = @(Get-ChildItem "$collection/patches" -File -Filter *.pnach | Sort-Object Name)
    if ($pnach.Count -lt 1000) { throw "pcsx2_patches: only $($pnach.Count) patches" }
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::Open("$assets/patches.zip", 'Create')
    try {
      foreach ($file in $pnach) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $file.Name, 'Optimal') | Out-Null
      }
    } finally { $zip.Dispose() }
    "patches.zip: $($pnach.Count) patches, $((Get-Item "$assets/patches.zip").Length) bytes"
  }
}

$licenseFile = Get-ChildItem $src -File | Where-Object Name -ieq $license | Select-Object -First 1
if ($licenseFile) { Copy-Item $licenseFile.FullName "$out/$name.LICENSE.txt" }
"https://github.com/$repo/tree/$rev" | Set-Content "$out/$name.SOURCE.txt"

"Imports of ${name}.dll:"
$imports = dumpbin /dependents "$out/$name.dll" | Where-Object { $_ -match '^\s+\S+\.dll$' } | ForEach-Object { $_.Trim() }
$imports
$runtime = $imports | Where-Object { $_ -match '^(vcruntime|msvcp|concrt|ucrtbase)' -or $_ -match '^api-ms-win-crt' }
if ($runtime) { "warning: $name.dll needs the Visual C++ runtime: $($runtime -join ', ')" }
