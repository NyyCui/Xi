param([string]$BinDir='out')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$folder = Resolve-XiTestRoot $BinDir
$centerPath = Resolve-XiCenterPath $folder
$report=Join-Path $folder 'testdata/year-check.txt'
$start=Get-Date
$p=Start-Process -FilePath $centerPath -ArgumentList '--test --year-test' -WindowStyle Hidden -PassThru
if (!$p.WaitForExit(60000) -or $p.ExitCode -or (Get-Item -LiteralPath $report).LastWriteTime -lt $start) {throw 'Year test interrupted'}
Get-Content -LiteralPath $report
if ((Get-Content -LiteralPath $report -Tail 1) -ne 'PASS') {throw 'Year test failed'}
