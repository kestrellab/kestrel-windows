# Builds Cemu (Wii U, MPL-2.0, github.com/cemu-project/Cemu) from source at a pinned revision, the way its own Windows
# CI does: Visual Studio and Cemu's vcpkg submodule (every library built from source, x64-windows-static, so Cemu.exe
# needs no DLLs). Discord rich presence is off; patches: KESTREL_CEMU_DATA (a full path) is used as the portable folder
# for settings, mlc01 and caches (0001) and the cemu.info update check is gone (0002). Kestrel Lab starts it as a
# separate program on the player's own games and keys. VCPKG_DEFAULT_BINARY_CACHE (set by the workflow) keeps the
# built libraries between runs. Output: build/emulators/cemu (Cemu.exe, resources/, gameProfiles/, LICENSE.txt,
# SOURCE.txt).
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/.."
$repo = 'cemu-project/Cemu'
$rev = 'fa7a265e0370d7d740917b1b5a23bae7978133c4'
$src = "$root/build/src-cemu"
$out = "$root/build/emulators/cemu"
if (-not (Test-Path "$src/.git")) {
  git init -q $src
  git -C $src config core.autocrlf false
  git -C $src remote add origin "https://github.com/$repo.git"
}
git -C $src fetch -q --depth=1 origin $rev
git -C $src -c advice.detachedHead=false checkout -q --force --detach $rev
if ($LASTEXITCODE -ne 0) { throw 'checkout' }
Push-Location $src
# vcpkg needs its history (vcpkg.json pins a baseline); the other submodules are shallow. The Apple and ARM64 ones are
# not needed.
git submodule update --init dependencies/vcpkg
if ($LASTEXITCODE -ne 0) { throw 'vcpkg submodule' }
git submodule update --init --depth=1 dependencies/ZArchive dependencies/cubeb dependencies/Vulkan-Headers dependencies/imgui
if ($LASTEXITCODE -ne 0) { throw 'submodules' }
git -C dependencies/cubeb submodule update --init --depth=1
foreach ($patch in Get-ChildItem "$PSScriptRoot/patches/cemu-*.patch" | Sort-Object Name) {
  git apply --ignore-whitespace $patch.FullName
  if ($LASTEXITCODE -ne 0) { throw "patch $($patch.Name)" }
}
# The Visual Studio x64 developer environment (cl, link, cmake and ninja).
$vs = & "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
Import-Module "$vs/Common7/Tools/Microsoft.VisualStudio.DevShell.dll"
Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
& ./dependencies/vcpkg/bootstrap-vcpkg.bat -disableMetrics
if ($LASTEXITCODE -ne 0) { throw 'vcpkg bootstrap' }
$env:VCPKG_DISABLE_METRICS = '1'
cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=Release `
  -DENABLE_VCPKG=ON -DALLOW_PORTABLE=ON -DENABLE_DISCORD_RPC=OFF `
  '-DVCPKG_INSTALL_OPTIONS=--clean-after-build' '-DCMAKE_EXE_LINKER_FLAGS_RELEASE=/INCREMENTAL:NO'
if ($LASTEXITCODE -ne 0) { throw 'configure' }
cmake --build build --config Release
if ($LASTEXITCODE -ne 0) { throw 'build' }
Pop-Location
$exe = "$src/bin/Cemu_release.exe"
if (-not (Test-Path $exe) -or (Get-Item $exe).Length -le 1000000) { throw 'Cemu_release.exe is missing or too small' }
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item $exe "$out/Cemu.exe"
Copy-Item -Recurse "$src/bin/resources" "$out/resources"
Copy-Item -Recurse "$src/bin/gameProfiles" "$out/gameProfiles"
Copy-Item "$src/LICENSE.txt" "$out/LICENSE.txt"
"https://github.com/$repo/tree/$rev (built with emulators/build-cemu.ps1 from Kestrel Lab)" | Set-Content "$out/SOURCE.txt"
# The DLLs Cemu.exe imports must all be Windows' own (the libraries are linked in statically).
$imports = (dumpbin /nologo /dependents "$out/Cemu.exe") -match '^\s+\S+\.dll$' | ForEach-Object { $_.Trim() }
"Cemu.exe imports: $($imports -join ', ')"
# Smoke test: the exe starts, prints its version and exits; its data goes to a scratch folder, not beside the exe.
$smoke = New-Item -ItemType Directory -Force "$env:RUNNER_TEMP/cemu-smoke"
$env:KESTREL_CEMU_DATA = $smoke.FullName
$p = Start-Process -FilePath "$out/Cemu.exe" -ArgumentList '--version' -PassThru -NoNewWindow `
  -RedirectStandardOutput "$smoke/version.txt" -RedirectStandardError "$smoke/version-err.txt"
if (-not $p.WaitForExit(60000)) { $p.Kill(); throw 'Cemu.exe --version did not exit within 60 s' }
"Cemu.exe --version exit code $($p.ExitCode): $(Get-Content -Raw "$smoke/version.txt")$(Get-Content -Raw "$smoke/version-err.txt")"
if ($p.ExitCode -ne 0) { throw 'Cemu.exe --version failed' }
Remove-Item Env:KESTREL_CEMU_DATA
if (Test-Path "$out/settings.xml") { throw 'Cemu wrote settings.xml beside the exe' }
"{0:N1} MB in all" -f ((Get-ChildItem -Recurse -File $out | Measure-Object Length -Sum).Sum / 1MB)
Get-ChildItem $out | Format-Table Name, Length
