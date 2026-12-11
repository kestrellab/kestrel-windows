# Builds Ryujinx's libraries (Nintendo Switch, MIT, the Ryubing project at git.ryujinx.app) from source at a pinned
# revision, for Kestrel Lab to run inside its own process (the way the iPhone app runs MeloNX): Kestrel Lab's bridge
# (emulators/ryujinx-host) is copied into the source tree as src/Kestrel.RyujinxHost and published framework-dependent
# for win-x64, which brings Ryujinx.HLE, the Vulkan renderer, the OpenAL audio backend and their NuGet libraries beside
# it. No Ryujinx.exe, no updater (DISABLE_UPDATER), no controller-database download, no Avalonia UI. The patches keep
# the update checker and the controller-database download out of the shared libraries too.
# Output: build/emulators/ryujinx (Kestrel.RyujinxHost.dll and Ryujinx's libraries, LICENSE, SOURCE.txt).
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/.."
$url = 'https://git.ryujinx.app/ryubing/ryujinx.git'
$rev = 'c2c26dee1a1af592e254baecc0bb7322b2f31ca8'
$src = "$root/build/src-ryujinx"
$out = "$root/build/emulators/ryujinx"
if (-not (Test-Path "$src/.git")) {
  git init -q $src
  git -C $src config core.autocrlf false
  git -C $src remote add origin $url
}
git -C $src fetch -q --depth=1 origin $rev
if ($LASTEXITCODE -ne 0) { throw 'fetch' }
git -C $src -c advice.detachedHead=false checkout -q --force --detach $rev
if ($LASTEXITCODE -ne 0) { throw 'checkout' }
foreach ($patch in Get-ChildItem "$PSScriptRoot/patches/ryujinx-*.patch" | Sort-Object Name) {
  git -C $src apply --ignore-whitespace $patch.FullName
  if ($LASTEXITCODE -ne 0) { throw "patch $($patch.Name)" }
}
Remove-Item -Recurse -Force "$src/src/Kestrel.RyujinxHost" -ErrorAction SilentlyContinue
Copy-Item -Recurse "$PSScriptRoot/ryujinx-host" "$src/src/Kestrel.RyujinxHost"
Push-Location $src
dotnet publish src/Kestrel.RyujinxHost -c Release -r win-x64 --self-contained false -o "$src/publish-host" -p:Version=1.3.0-kestrel `
  -p:SourceRevisionId=$($rev.Substring(0, 7)) -p:DebugType=embedded -p:ExtraDefineConstants=DISABLE_UPDATER
if ($LASTEXITCODE -ne 0) { throw 'build' }
Pop-Location
$dll = "$src/publish-host/Kestrel.RyujinxHost.dll"
if (-not (Test-Path $dll)) { throw 'Kestrel.RyujinxHost.dll is missing' }
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item "$src/publish-host/*" $out -Recurse
Copy-Item "$src/LICENSE.txt" "$out/LICENSE.txt"
Copy-Item "$src/distribution/legal/THIRDPARTY.md" "$out/THIRDPARTY.md"
"$url (Ryubing) at $rev, with emulators/patches/ryujinx-*.patch and emulators/ryujinx-host from Kestrel Lab" | Set-Content "$out/SOURCE.txt"
# The libraries Kestrel Lab loads (checked again in the package job, by loading them: KestrelLab.exe --switch-check).
foreach ($name in 'Ryujinx.HLE.dll', 'Ryujinx.Graphics.Vulkan.dll', 'Ryujinx.Audio.Backends.OpenAL.dll', 'LibHac.dll') {
  if (-not (Test-Path "$out/$name")) { throw "$name is missing" }
}
Get-ChildItem $out -Recurse -Filter *.dll | Where-Object { $_.Name -match 'openal|soft_oal|avcodec|avutil' } | ForEach-Object { "native: $($_.FullName.Substring($out.Length))" }
Get-ChildItem $out -Recurse -File | Measure-Object -Sum Length | ForEach-Object { "{0} files, {1:N0} MB" -f $_.Count, ($_.Sum / 1MB) }
