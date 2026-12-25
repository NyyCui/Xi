param([string]$BinDir='out')
. (Join-Path $PSScriptRoot 'layout.ps1')
$ErrorActionPreference='Stop'
$folder=Resolve-XiTestRoot $BinDir
$exe=Resolve-XiCenterPath $folder
$start=Get-Date
$p=Start-Process -FilePath $exe -ArgumentList '--test --feature-test' -WindowStyle Hidden -PassThru
$report=Join-Path $folder 'testdata/features.txt'
if(!$p.WaitForExit(40000) -or $p.ExitCode -or !(Test-Path -LiteralPath $report) -or (Get-Item -LiteralPath $report).LastWriteTime -lt $start){
 Get-Content -LiteralPath (Join-Path $folder 'testdata/error.txt') -ErrorAction SilentlyContinue
 throw 'Interactive features test failed'
}
Get-Content -LiteralPath $report
if((Get-Content -LiteralPath $report -Tail 1) -ne 'PASS'){throw 'Feature tests incomplete'}
