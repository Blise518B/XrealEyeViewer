# Deploy over wireless debugging (the glasses occupy the only USB-C port).
#
#   First time (or after Samsung forgets the pairing post-reboot):
#     .\deploy.ps1 -Pair 192.168.x.x:PAIRPORT        # then enter the 6-digit code
#   Normal deploy:
#     .\deploy.ps1 -Ip 192.168.x.x:MAINPORT          # install + launch + logcat
#   Diagnostic builds instead of the main app:
#     .\deploy.ps1 -Ip 192.168.x.x:MAINPORT -Sample   (or -Cube)
#
# PAIRPORT comes from "Pair device with pairing code"; MAINPORT is shown on the
# Wireless debugging main screen. They are different ports.

param(
    [string]$Ip,
    [string]$Pair,
    [switch]$Sample,   # unmodified SDK camera sample (diagnostic)
    [switch]$Cube,     # static cube scene (diagnostic)
    [switch]$NoLogcat
)

$adbCmd = Get-Command adb -ErrorAction SilentlyContinue
$adb = if ($adbCmd) { $adbCmd.Source }
       elseif (Test-Path "C:\platform-tools\adb.exe") { "C:\platform-tools\adb.exe" }
       else { Write-Host "adb not found - install Android platform-tools and put adb on PATH."; exit 1 }
$pkg = "com.blise.xrealeyeviewer"
$apk = if ($Sample)   { "$PSScriptRoot\Builds\XrealEyeViewer-M2-sample.apk" }
       elseif ($Cube) { "$PSScriptRoot\Builds\XrealEyeViewer-cube-diagnostic.apk" }
       else           { "$PSScriptRoot\Builds\XrealEyeViewer.apk" }

if ($Pair) {
    & $adb pair $Pair   # prompts for the 6-digit code interactively
    exit $LASTEXITCODE
}

if (-not $Ip) {
    # Maybe we're already connected from a previous run
    $devices = & $adb devices | Select-String "\bdevice$"
    if (-not $devices) { Write-Host "No device. Use -Ip IP:MAINPORT (and -Pair first if needed)."; exit 1 }
} else {
    & $adb connect $Ip
    if ($LASTEXITCODE -ne 0) { exit 1 }
}

if (-not (Test-Path $apk)) { Write-Host "APK not found: $apk"; exit 1 }

& $adb install -r $apk
if ($LASTEXITCODE -ne 0) { Write-Host "Install failed."; exit 1 }

& $adb shell monkey -p $pkg -c android.intent.category.LAUNCHER 1 | Out-Null
Write-Host "Launched $pkg"

if (-not $NoLogcat) {
    Write-Host "--- logcat (Ctrl+C to stop) ---"
    & $adb logcat -T 1 -v time Unity:V XREAL:V NRSDK:V AndroidRuntime:E ActivityManager:I *:S
}
