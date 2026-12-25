param([switch]$InspectShell)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..')
$vs=& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
& "$vs\Common7\Tools\Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
New-Item -ItemType Directory -Force -Path obj | Out-Null
foreach ($name in 'activity','taskbar'){
    cl.exe /nologo /std:c++20 /EHsc /O2 /MT /utf-8 /W3 /Fo:obj\ "/Fe:obj\$name-check.exe" "tests\$name.cpp" /link /SUBSYSTEM:CONSOLE user32.lib gdi32.lib shell32.lib iphlpapi.lib advapi32.lib winsqlite3.lib pdh.lib wtsapi32.lib uuid.lib
    if($LASTEXITCODE){throw "$name build failed"}
    $options = @()
    if($InspectShell -and $name -eq 'taskbar'){ $options += '--inspect-shell' }
    & "./obj/$name-check.exe" @options
    if($LASTEXITCODE){throw "$name test failed"}
}
