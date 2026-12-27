param([string]$BinDir='out')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$folder=Resolve-XiTestRoot $BinDir
$exe=Resolve-XiCenterPath $folder
$report=Join-Path $folder 'testdata/language.txt'
$since=Get-Date
$p=Start-Process -FilePath $exe -ArgumentList '--test --language-test' -WindowStyle Hidden -PassThru
if (!$p.WaitForExit(260000)) { throw "Language test timed out, PID $($p.Id)" }
if ($p.ExitCode -or !(Test-Path -LiteralPath $report) -or (Get-Item -LiteralPath $report).LastWriteTime -lt $since -or
    (Get-Content -LiteralPath $report -Tail 1) -ne 'PASS') {
    Get-Content -LiteralPath (Join-Path $folder 'testdata/error.txt') -ErrorAction SilentlyContinue
    throw 'Language or sidebar test failed'
}
Get-Content -LiteralPath $report
