# Builds the Windows player in batch mode and (optionally) runs the automated test.
# Usage:
#   .\Tools\build_and_test.ps1                      # build + 40 s autotest
#   .\Tools\build_and_test.ps1 -NoTest              # build only
#   .\Tools\build_and_test.ps1 -Seconds 60 -Extra "-heatshots -toolstest -showui"
# Autotest flags understood by the player: -autotest <s> -shotdir <dir> -shotevery <s>
#   -heatshots (extra temperature-view screenshots), -toolstest (brush checks),
#   -showui (keep the panel in screenshots), -novsync (measure raw FPS),
#   -radtest (empty world, finned copper box filled with steam: condensation / cooling check)
#   tuning without rebuilding: -set <ShaderUniform> <value>, -matk <materialId> <conductivity>
param([int]$Seconds = 40, [int]$Every = 10, [string]$Extra = "", [switch]$NoTest,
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
$exe = Join-Path $root "Build\FluidSandbox.exe"
$p = Start-Process -FilePath $exe -ArgumentList "-autotest $Seconds -shotdir `"$shots`" -shotevery $Every -screen-width 1600 -screen-height 900 $Extra" -PassThru
$p.WaitForExit(($Seconds + 60) * 1000) | Out-Null
if (!$p.HasExited) { $p.Kill(); "player killed (timeout)" }
Get-Content (Join-Path $shots "log.txt")

