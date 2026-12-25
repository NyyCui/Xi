param([string]$BinDir='out')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$folder=Resolve-XiTestRoot $BinDir
$exe=Resolve-XiCenterPath $folder
$since=Get-Date
$p=Start-Process -FilePath $exe -ArgumentList '--test' -WindowStyle Hidden -PassThru
if(!$p.WaitForExit(55000)){throw "Smoke timed out, pid=$($p.Id)"}
"Exit $($p.ExitCode)"
$report=Join-Path $folder "testdata/smoke.txt"
if($p.ExitCode -or !(Test-Path -LiteralPath $report) -or (Get-Item -LiteralPath $report).LastWriteTime -lt $since){Get-Content -LiteralPath (Join-Path $folder "testdata/error.txt") -ErrorAction SilentlyContinue;throw 'Smoke failed'}
$log=Get-Content -LiteralPath $report
if($log[-1] -ne 'PASS' -or @($log -match '^Light ').Count -ne 12 -or @($log -match '^Dark ').Count -ne 12) {throw 'Missing pages'}
$widths=@($log -match '^Width=')
if($widths.Count -ne 2 -or $widths[0] -notmatch '^Width=8[0-6][0-9]' -or $widths[1] -notmatch '^Width=[56][0-9][0-9]'){throw "Compact layouts were not exercised: $widths"}
$log
