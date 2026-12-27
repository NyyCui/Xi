param([string]$BinDir='out', [switch]$Extended)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$folder=Resolve-XiTestRoot $BinDir
$exe=Resolve-XiCenterPath $folder
$report=Join-Path $folder 'testdata/cycles.txt'
$since=Get-Date
$options = '--test --soak-test'
if ($Extended) { $options += ' --extended' }
$p=Start-Process -FilePath $exe -ArgumentList $options -WindowStyle Hidden -PassThru
if (!$p.WaitForExit(360000)) { throw "Navigation test timed out, PID $($p.Id)" }
if ($p.ExitCode -or !(Test-Path -LiteralPath $report) -or (Get-Item -LiteralPath $report).LastWriteTime -lt $since -or
    (Get-Content -LiteralPath $report -Tail 1) -ne 'PASS') {
    Get-Content -LiteralPath (Join-Path $folder 'testdata/error.txt') -ErrorAction SilentlyContinue
    throw 'Window stability test failed'
}
Get-Content -LiteralPath $report
