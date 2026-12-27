param([switch]$Probe,[switch]$Amd)
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).ProviderPath
$work = Join-Path $project 'obj/sensor-work'
New-Item -ItemType Directory -Path $work -Force | Out-Null
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) {throw 'MSVC x64 Build Tools missing'}
& "$vs\Common7\Tools\Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
$exe = Join-Path $work 'sensor-check.exe'
cl.exe /nologo /std:c++20 /EHsc /O2 /MT /utf-8 /W3 "/Fo:$work\" "/Fe:$exe" "$PSScriptRoot\sensors.cpp" /link user32.lib gdi32.lib pdh.lib winsqlite3.lib
if ($LASTEXITCODE) {throw 'Sensor test build failed'}
& $exe
if ($LASTEXITCODE) {throw 'Sensor checks failed'}
if ($Probe) {
    $report = @(& $exe --sensor-query)
    if ($LASTEXITCODE -or !$report -or $report[0] -notmatch '^XI4( -?\d+){18}$') {throw 'Sensor query failed'}
    $report
    $live = @(& $exe --sensor-live)
    if ($LASTEXITCODE -or $live.Count -ne 1 -or $live[0] -notmatch '^XI4( -?\d+){13} 0 [0-8] [0-5] [0-4] \d+$') {throw 'Live sensor mode must skip storage queries'}
    $live
}
& $exe --test-timeout
if ($LASTEXITCODE) {throw 'Isolated timeout handling failed'}
if ($Amd) {
    & $exe --test-adl
    if ($LASTEXITCODE) {throw 'CPU temperature from the installed AMD driver unavailable'}
}
