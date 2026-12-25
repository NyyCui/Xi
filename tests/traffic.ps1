# Run after tests/core.ps1. --live-traffic logs only aggregate counts, never names or paths.
param([string]$BinDir='out', [switch]$LiveCheck)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$folder=Resolve-XiTestRoot $BinDir
$exe=Resolve-XiCenterPath $folder
$report=Join-Path $folder 'testdata/traffic-check.txt'
$since=Get-Date
$options='--test --traffic-test'
if($LiveCheck){$options+=' --live-traffic'}
$p=Start-Process -FilePath $exe -ArgumentList $options -WindowStyle Hidden -PassThru
if(!$p.WaitForExit(45000) -or $p.ExitCode -or !(Test-Path -LiteralPath $report) -or
   (Get-Item -LiteralPath $report).LastWriteTime -lt $since -or (Get-Content -LiteralPath $report -Tail 1) -ne 'PASS'){
    Get-Content -LiteralPath (Join-Path $folder 'testdata/error.txt') -ErrorAction SilentlyContinue
    throw 'Traffic checks failed'
}
foreach($name in 'traffic-1','traffic-2','traffic-slim','traffic-empty','traffic-tiny','heat-1','heat-2'){
    if((Get-Item -LiteralPath (Join-Path $folder "testdata/$name.png")).LastWriteTime -lt $since){throw "Missing render $name"}
}
Get-Content -LiteralPath $report
