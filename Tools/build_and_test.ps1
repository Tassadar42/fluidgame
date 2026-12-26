# Builds the Windows player in batch mode and (optionally) runs the automated test.
# Usage:
#   .\Tools\build_and_test.ps1                      # build + 40 s autotest
#   .\Tools\build_and_test.ps1 -NoTest              # build only
#   .\Tools\build_and_test.ps1 -Seconds 60 -Extra "-heatshots -toolstest -showui"
# The test runs on a hidden desktop and does not take the focus (Tools\run_player.ps1); -Show opens a normal window.
# Autotest flags understood by the player: -autotest <s> -shotdir <dir> -shotevery <s>
#   -heatshots (extra temperature-view screenshots), -toolstest (brush checks),
#   -showui (keep the panel in screenshots), -novsync (measure raw FPS),
#   -radtest (empty world, finned copper box filled with steam: condensation / cooling check)
#   tuning without rebuilding: -set <ShaderUniform> <value>, -matk <materialId> <conductivity>
param([int]$Seconds = 40, [int]$Every = 10, [string]$Extra = "", [switch]$NoTest, [switch]$Show,
      [string]$Unity = "C:\Program Files\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe")

$root = Split-Path $PSScriptRoot -Parent
$log = Join-Path $root "Logs\build.log"
& $Unity -batchmode -projectPath $root -executeMethod BuildScript.BuildWindows -quit -logFile $log | Out-Null
$result = Select-String -Path $log -Pattern "error CS|Shader error|more than the 8|BUILD RESULT" | ForEach-Object { $_.Line }
$result
if (-not ($result -match "Succeeded")) { exit 1 }
if ($NoTest) { exit 0 }

$shots = Join-Path $root "shots"
Remove-Item $shots -Recurse -Force -ErrorAction SilentlyContinue
& (Join-Path $PSScriptRoot "run_player.ps1") -Show:$Show -Timeout ($Seconds + 60) -PlayerArgs "-autotest $Seconds -shotdir `"$shots`" -shotevery $Every -screen-width 1600 -screen-height 900 $Extra"
Get-Content (Join-Path $shots "log.txt")

