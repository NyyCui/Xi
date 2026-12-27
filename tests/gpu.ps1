param([switch]$Probe)
$ErrorActionPreference='Stop'
$work = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../obj/gpu-work'))
New-Item -ItemType Directory -Force -Path $work | Out-Null
$vs=& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'MSVC x64 Build Tools missing' }
& "$vs\Common7\Tools\Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
$exe=Join-Path $work 'gpu-check.exe'
cl.exe /nologo /std:c++20 /EHsc /O2 /MT /utf-8 /W3 "/Fo:$work\" "/Fe:$exe" "$PSScriptRoot/gpu.cpp" /link user32.lib gdi32.lib
if ($LASTEXITCODE) { throw 'GPU test build failed' }
$options = @()
if ($Probe) { $options += '--probe' }
& $exe @options
if ($LASTEXITCODE) { throw 'GPU checks failed' }
