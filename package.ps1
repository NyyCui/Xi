#requires -Version 7.2
# Build from source into a fresh directory. Never package a development run or user profile.
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$work = Join-Path $PSScriptRoot ('obj/portable-' + [guid]::NewGuid().ToString('N'))
$folder = Join-Path $work 'Xi'
$runtime = Join-Path $folder 'runtime'
$archive = Join-Path $work 'Xi-Portable-x64.zip'
$release = Join-Path $PSScriptRoot 'Xi-Portable-x64.zip'
New-Item -Path $runtime -ItemType Directory | Out-Null

& "$PSScriptRoot/build.ps1" -BinDir $folder -CoreOnly -PortableCore
dotnet publish Center/XiCenter.csproj -c Release -r win-x64 --self-contained true -p:XiPortable=true -p:PublishTrimmed=false -warnaserror -o "$runtime/"
if ($LASTEXITCODE) { throw 'WinUI publish failed' }
Copy-Item -LiteralPath 'Portable.txt' -Destination (Join-Path $folder '使用说明.txt')

# Resolve the actual package versions used by this build, including the .NET runtime pack.
$assets = Get-Content -LiteralPath 'Center/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
$deps = Get-Content -LiteralPath "$runtime/XiCenter.deps.json" -Raw | ConvertFrom-Json -AsHashtable
$config = (Get-Content -LiteralPath "$runtime/XiCenter.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
if ($config.framework -or $config.frameworks -or 'Microsoft.NETCore.App' -notin $config.includedFrameworks.name) {
    throw 'The app requires a shared .NET runtime'
}
$licenses = Join-Path $runtime 'licenses'
New-Item -Path $licenses -ItemType Directory | Out-Null
Copy-Item -LiteralPath 'LICENSE' -Destination (Join-Path $licenses 'Xi-GPL-3.0.txt')
Copy-Item -LiteralPath 'THIRD_PARTY_NOTICES.md' -Destination (Join-Path $licenses 'Xi-Notices.txt')
'Source and build scripts: https://github.com/NyyCui/Xi (select the tag matching your release)' | Set-Content -LiteralPath "$licenses/Xi-Source.txt" -Encoding utf8
Copy-Item -LiteralPath 'SQLitePCLRaw-LICENSE.txt' -Destination $licenses
# References such as WebView2.Core.Projection are DLLs inside the parent
# package, not separate NuGet packages. Include the parent's notice once.
$packages = @($deps.libraries.Keys |
    Where-Object { $deps.libraries[$_].type -in 'package','runtimepack' } |
    ForEach-Object { $_ -replace '^runtimepack\.', '' })
$packages += $assets.libraries.Keys | Where-Object { $_ -like 'Microsoft.WindowsAppSDK.Base/*' }
foreach ($package in $packages) {
    $name, $version = $package.Split('/')
    $dir = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $package } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
    if (!$dir) { throw "Missing restored package $package" }
    foreach ($license in 'LICENSE.txt','NOTICE.txt','THIRD-PARTY-NOTICES.txt') {
        $path = Join-Path $dir $license
        if (Test-Path -LiteralPath $path) {
            Copy-Item -LiteralPath $path -Destination (Join-Path $licenses "$name-$license")
        }
    }
}
@(
    'Microsoft.Data.Sqlite.Core and System.Diagnostics.EventLog'
    'Copyright (c) Microsoft Corporation. Licensed under the MIT License.'
    'See Microsoft.NETCore.App.Runtime.win-x64-LICENSE.txt for the MIT terms.'
    ''
    $packages
) | Set-Content -LiteralPath "$licenses/Components.txt" -Encoding utf8

foreach ($file in 'XiCenter.exe','XiCenter.dll','App.xbf','XiCenter.pri','Microsoft.ui.xaml.dll',
    'Microsoft.WindowsAppRuntime.dll','Microsoft.UI.Xaml.Controls.pri','coreclr.dll','clrjit.dll',
    'hostfxr.dll','hostpolicy.dll','WinRT.Runtime.dll','Microsoft.Windows.SDK.NET.dll',
    'Microsoft.WinUI.dll','SQLitePCLRaw.provider.winsqlite3.dll','licenses/Microsoft.NETCore.App.Runtime.win-x64-LICENSE.txt') {
    if (!(Get-Item -LiteralPath (Join-Path $runtime $file)).Length) { throw "Missing $file" }
}
if (Select-String -LiteralPath "$runtime/XiCenter.deps.json" -Pattern 'AnalyticsTest' -Quiet) { throw 'Test reference in release dependency manifest' }
$files = Get-ChildItem -LiteralPath $folder -Recurse -File -Force
foreach ($file in $files) {
    if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
        $file.Extension -notin '.dll','.exe','.xbf','.pri','.winmd','.mui','.png','.html','.txt','.json' -or
        ($file.Extension -eq '.json' -and $file.Name -notin 'XiCenter.deps.json','XiCenter.runtimeconfig.json') -or
        ($file.Extension -eq '.txt' -and $file.DirectoryName -ne $licenses -and $file.Name -ne '使用说明.txt') -or
        $file.Name -match 'AnalyticsTest|Tests?\.(exe|dll)$' -or
        [IO.Path]::GetRelativePath($folder,$file.FullName) -match '(^|[\\/])(obj|tests|analytics-work|testdata|XiMonitor)[\\/]') { throw "Unexpected payload $file" }
}
[IO.Compression.ZipFile]::CreateFromDirectory($folder, $archive, [IO.Compression.CompressionLevel]::SmallestSize, $true)
# Validate every entry before replacing the last release.
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    $entries = @($zip.Entries | Where-Object Name)
    if ($entries.Count -ne $files.Count) { throw 'ZIP entry count mismatch' }
    foreach ($entry in $entries) {
        $path = Join-Path $work $entry.FullName
        $stream = $entry.Open()
        try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
        finally { $stream.Dispose() }
        if ($hash -ne (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash) { throw "ZIP mismatch $entry" }
    }
} finally { $zip.Dispose() }
[IO.File]::Move($archive, $release, $true)
[PSCustomObject]@{
    Path = $release
    Bytes = (Get-Item -LiteralPath $release).Length
    SHA256 = (Get-FileHash -LiteralPath $release -Algorithm SHA256).Hash
}
