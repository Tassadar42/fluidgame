# Shoots the films of the build menu and the guide anew: Assets/StreamingAssets/clips/<id>.jpg (about two minutes).
# Run after a change of the graphics or of a building; the scenes are in Assets/Scripts/Clips.cs, the rules in docs/CLIPS.md.
# Usage:  .\Tools\make_clips.ps1 [-Only sawmill,drill] [-Exe Build\FluidSandbox.exe]      (without -Exe the player is built first)
param([string]$Only = "all", [string]$Exe = "")

$root = Split-Path $PSScriptRoot -Parent
if (!$Exe) {
    & (Join-Path $PSScriptRoot "build_and_test.ps1") -NoTest
    if ($LASTEXITCODE -ne 0) { exit 1 }
    $Exe = Join-Path $root "Build\FluidSandbox.exe"
}
$to = Join-Path $root "Assets\StreamingAssets\clips"
$shots = Join-Path $root "shots\clips"
New-Item -ItemType Directory -Force $to, $shots | Out-Null
# the window is four times the film: 320 x 200
$p = Start-Process -FilePath $Exe -PassThru -ArgumentList "-autotest 2000 -fast -shotdir `"$shots`" -shotevery 5000 -screen-fullscreen 0 -screen-width 1280 -screen-height 800 -clip $Only -clipdir `"$to`""
$p.WaitForExit(600000) | Out-Null
if (!$p.HasExited) { $p.Kill(); "player killed (timeout)" }
Get-Content (Join-Path $shots "log.txt") -Encoding UTF8 | Select-Object -Last 1
Get-ChildItem $to -Filter *.jpg | Format-Table Name, Length
