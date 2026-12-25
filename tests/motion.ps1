$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$vs=& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
& "$vs\Common7\Tools\Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
New-Item -ItemType Directory -Force -Path outmotion | Out-Null
cl.exe /nologo /std:c++20 /EHsc /O2 /MT /utf-8 /W3 /Fo:outmotion\ /Fe:outmotion\motion-check.exe tests\motion.cpp /link /SUBSYSTEM:CONSOLE user32.lib gdi32.lib shell32.lib iphlpapi.lib advapi32.lib winsqlite3.lib pdh.lib wtsapi32.lib uuid.lib
if($LASTEXITCODE){throw 'motion build failed'}
& ./outmotion/motion-check.exe
if($LASTEXITCODE){throw 'motion test failed'}
