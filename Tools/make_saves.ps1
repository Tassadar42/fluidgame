# Writes the worlds for tests anew: Assets/StreamingAssets/saves/{start,base,caves,big}.fgs (about a minute).
# Run after the format of saves or the machines in these worlds changed; old files must still load, so check them first:
#   Build\FluidSandbox.exe -load base
# Usage:  .\Tools\make_saves.ps1 [-World base] [-Exe Build\FluidSandbox.exe]
param([string]$World = "", [string]$Exe = "")

$root = Split-Path $PSScriptRoot -Parent
if (!$Exe) { $Exe = Join-Path $root "Build\FluidSandbox.exe" }
if (!(Test-Path $Exe)) { "no player at $Exe : run Tools\build_and_test.ps1 -NoTest first"; exit 1 }
$to = Join-Path $root "Assets\StreamingAssets\saves"
$shots = Join-Path $root "shots\saves"
New-Item -ItemType Directory -Force $to, $shots | Out-Null
$only = if ($World) { "-onlyworld $World" } else { "" }
$p = Start-Process -FilePath $Exe -PassThru -ArgumentList "-autotest 900 -fast -shotdir `"$shots`" -shotevery 1000 -screen-width 1280 -screen-height 720 -makesaves `"$to`" $only"
$p.WaitForExit(300000) | Out-Null
if (!$p.HasExited) { $p.Kill(); "player killed (timeout)" }
Get-Content (Join-Path $shots "log.txt") -Encoding UTF8 | Select-Object -Last 1
Get-ChildItem $to -Filter *.fgs | Format-Table Name, Length
