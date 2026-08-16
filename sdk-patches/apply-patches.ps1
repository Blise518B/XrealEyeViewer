# Rebuilds the patched SDK tarball this project needs from a pristine XREAL SDK.
#
#   1. Download "XREAL SDK for Unity 3.1.0" from developer.xreal.com
#   2. Save the package tarball as com.xreal.xr.orig.tar.gz in the project root
#   3. Run:  .\sdk-patches\apply-patches.ps1
#
# Produces com.xreal.xr.tar.gz (referenced by Packages/manifest.json) with the
# XREAL_NO_DISPLAY patches applied. Requires git (for git apply) and tar (both
# ship with Windows 10+ / Git for Windows).

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$orig = Join-Path $root "com.xreal.xr.orig.tar.gz"
$out  = Join-Path $root "com.xreal.xr.tar.gz"
$patch = Join-Path $PSScriptRoot "xreal-no-display.patch"

if (-not (Test-Path $orig)) { Write-Error "Missing $orig - download the SDK first (see header)." }

$work = Join-Path ([IO.Path]::GetTempPath()) "xreal-sdk-patch"
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory $work | Out-Null

tar -xzf $orig -C $work
Push-Location $work
git apply -p1 --verbose $patch
Pop-Location
tar -czf $out -C $work package
Remove-Item -Recurse -Force $work

# The camera runtime AAR ships inside the SDK but disabled for Android; the
# project bundles its own enabled copy (the .meta in the repo does the enabling).
$aarDir = Join-Path $root "Assets\Plugins\Android"
New-Item -ItemType Directory -Force $aarDir | Out-Null
tar -xzf $out --strip-components=4 -C $aarDir "package/Runtime/Plugins/Android/nr_api.aar"

Write-Host "Done: $out written and Assets/Plugins/Android/nr_api.aar extracted."
