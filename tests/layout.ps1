# Resolve test paths independently of the caller's current working directory.
function Resolve-XiTestRoot([string]$BinDir) {
    if (![IO.Path]::IsPathRooted($BinDir)) {
        $projectPath = Join-Path $PSScriptRoot "../$BinDir"
        if (Test-Path -LiteralPath $projectPath -PathType Container) { $BinDir = $projectPath }
    }
    return (Resolve-Path -LiteralPath $BinDir -ErrorAction Stop).ProviderPath
}

function Resolve-XiCenterPath([string]$Root) {
    foreach ($relative in 'runtime/XiCenter.exe', 'XiCenter.exe') {
        $exe = Join-Path $Root $relative
        if (Test-Path -LiteralPath $exe -PathType Leaf) { return $exe }
    }
    throw "XiCenter.exe not found in $Root or its runtime directory."
}

# Enumerate only the program payload. Never follow links, test databases or
# user-selected data folders. Preserve subdirectories for WinUI XAML assets,
# localized MUI files and the native dependencies of self-contained builds.
function Get-XiProgramFiles([string]$Folder) {
    foreach ($item in (Get-ChildItem -LiteralPath $Folder -Force -ErrorAction Stop)) {
        if ($item.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { continue }
        if ($item.PSIsContainer) {
            if ($item.Name -in 'testdata','data','XiMonitor' -or
                (Test-Path -LiteralPath (Join-Path $item.FullName 'activity.db')) -or
                (Test-Path -LiteralPath (Join-Path $item.FullName 'xi.ini'))) { continue }
            Get-XiProgramFiles $item.FullName
        } elseif ($item.Extension -in '.dll','.winmd','.pri','.xbf','.mui','.xaml','.manifest','.dat' -or
            $item.Name -in 'Xi.exe','XiCenter.exe','createdump.exe','restartAgent.exe',
                'XiCenter.deps.json','XiCenter.runtimeconfig.json','LICENSE.txt','THIRD-PARTY-NOTICES.txt','WindowsAppRuntime.png' -or
            ($item.Extension -in '.html','.png' -and $item.FullName -like '*\Microsoft.UI.Xaml\*') -or
            $item.Name -like 'workloads*.json') {
            $item
        }
    }
}

function Copy-XiTestPackage([string]$Source, [string]$Destination) {
    $center = Resolve-XiCenterPath $Source
    $payload = (Get-Item -LiteralPath $center -ErrorAction Stop).Directory
    $root = Get-Item -LiteralPath $Source
    if ($payload.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected runtime link.' }
    $files = @(Get-XiProgramFiles $payload.FullName)
    if ($payload.FullName.TrimEnd('\') -ne $root.FullName.TrimEnd('\')) {
        $files += Get-Item -LiteralPath (Join-Path $root.FullName 'Xi.exe') -ErrorAction Stop
    }
    $offset = $root.FullName.TrimEnd('\').Length + 1
    foreach ($file in $files) {
        if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw "Unexpected link: $file" }
        $target = Join-Path $Destination $file.FullName.Substring($offset)
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::Copy($file.FullName, $target)
    }
}
