$ErrorActionPreference = 'Stop'
$work = Join-Path $PSScriptRoot '../obj/external-work'
New-Item -ItemType Directory -Path $work -Force | Out-Null
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'MSVC x64 Build Tools missing' }
& "$vs\Common7\Tools\Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
$exe = Join-Path $work 'external-check.exe'
cl.exe /nologo /std:c++20 /EHsc /O2 /MT /utf-8 /W3 "/Fo:$work\" "/Fe:$exe" "$PSScriptRoot\cpu_external.cpp"
if ($LASTEXITCODE) { throw 'CPU provider test build failed' }
& $exe
if ($LASTEXITCODE) { throw 'CPU provider checks failed' }
