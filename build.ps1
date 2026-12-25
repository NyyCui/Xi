param([string]$BinDir='out',[switch]$CoreOnly,[switch]$CenterOnly,[switch]$PortableCore)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Path $BinDir,obj -Force | Out-Null
if (!$CenterOnly){
 $vs=& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
 if(!$vs){throw 'MSVC x64 Build Tools missing'}
 & "$vs\Common7\Tools\Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
 rc.exe /nologo /I Core /fo obj\Xi.res Core\Xi.rc
 if($LASTEXITCODE){throw 'Icon resource build failed'}
 $defines = @()
 if ($PortableCore) { $defines += '/DXI_PORTABLE' }
 cl.exe @defines /nologo /std:c++20 /EHsc /O2 /MT /utf-8 /W3 /Fo:obj\ "/Fe:$BinDir\Xi.exe" Core\main.cpp obj\Xi.res /link /SUBSYSTEM:WINDOWS user32.lib gdi32.lib shell32.lib iphlpapi.lib advapi32.lib winsqlite3.lib pdh.lib wtsapi32.lib uuid.lib
 if($LASTEXITCODE){throw 'C++ build failed'}
}
if(!$CoreOnly){
 dotnet build Center -c Release -o "$BinDir/"
 if($LASTEXITCODE){throw 'WinUI build failed'}
}
