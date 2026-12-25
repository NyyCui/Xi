param([string]$BinDir='out')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$p=Start-Process -FilePath (Join-Path (Resolve-XiTestRoot $BinDir) 'Xi.exe') -ArgumentList '--bench strip check' -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(8000)){throw 'Core timeout'}
if($p.ExitCode){throw "Core check failed $($p.ExitCode)"}
'PASS strip left/right, expand, wheel, collapse, vertical, horizontal, sqlite'
