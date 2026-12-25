# Run against private fixture files only. Never points at the user's local Xi database.
param([string]$BinDir=(Join-Path $PSScriptRoot '../out'))
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$out = Resolve-XiTestRoot $BinDir
$work = Join-Path $PSScriptRoot ('../obj/storage-' + [guid]::NewGuid().ToString('N'))
$work = [IO.Path]::GetFullPath($work)
New-Item -ItemType Directory -Path $work | Out-Null
Copy-XiTestPackage -Source $out -Destination $work
$data = Join-Path $work 'testdata'
New-Item -ItemType Directory -Path $data | Out-Null
New-Item -ItemType File -Path (Join-Path $data 'storage-test.flag') | Out-Null
Add-Type -TypeDefinition @"
public static class XiStoreWindow {
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    public static extern System.IntPtr FindWindow(string cls, System.IntPtr title);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern int GetWindowThreadProcessId(System.IntPtr window, out int id);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool PostMessage(System.IntPtr hwnd, int msg, System.IntPtr w, System.IntPtr l);
}
"@
if ([XiStoreWindow]::FindWindow('XiTest.v1',[IntPtr]::Zero) -ne [IntPtr]::Zero) { throw 'Run when other Xi benchmark windows have closed.' }
$hostProcess = Start-Process -FilePath "$work/Xi.exe" -ArgumentList '--bench strip' -WindowStyle Hidden -PassThru
$owner = 0
try {
    for ($i=0; $i -lt 80; $i++) {
        $h = [XiStoreWindow]::FindWindow('XiTest.v1',[IntPtr]::Zero)
        if ($h -ne [IntPtr]::Zero) {
            [void][XiStoreWindow]::GetWindowThreadProcessId($h,[ref]$owner)
            if ($owner -eq $hostProcess.Id) {break}
        }
        Start-Sleep -Milliseconds 100
    }
    if (Test-Path -LiteralPath "$data.notice") {throw 'Unexpected warning on fresh launch.'}
    if ($owner -ne $hostProcess.Id) { throw 'The isolated monitor did not start.' }
    $center = Start-Process -FilePath (Resolve-XiCenterPath $work) -ArgumentList '--test --storage-test' -WindowStyle Hidden -PassThru
    if (!$center.WaitForExit(25000)) {throw 'Storage test timed out.'}
    $result = Get-Content -LiteralPath "$data/storage-result.txt" -Raw
    if ($result -ne 'PASS') {throw $result}
    if (!(Test-Path -LiteralPath "$data/storage-test.flag")) {throw 'Unrelated file moved'}
} finally {
    if ($owner -eq $hostProcess.Id -and !$hostProcess.HasExited) {
        [void][XiStoreWindow]::PostMessage($h,0x10,0,0)
        if (!$hostProcess.WaitForExit(6000)) {throw 'Test monitor still running'}
    }
}
# Remove only the generated fixture DB, then restart the test core.
$db = Join-Path $data "迁移目录/activity.db"
if (!(Test-Path -LiteralPath $db)) {throw 'Database missing from new folder'}
Move-Item -LiteralPath $db -Destination "$data/previous-test.db"
$p = Start-Process -FilePath "$work/Xi.exe" -ArgumentList '--bench strip check' -WindowStyle Hidden -PassThru
if (!$p.WaitForExit(10000) -or $p.ExitCode -ne 0 -or !(Test-Path -LiteralPath $db)) {throw 'Missing database restart failed.'}
if (!(Test-Path -LiteralPath "$data.notice")) {throw 'Missing database must trigger a warning.'}
# Only discard the successful run's isolated copy, never an existing data folder.
$parent = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../obj'))
$temp = Get-Item -LiteralPath $work -Force
if ($temp.Parent.FullName -ne $parent -or $temp.Name -notmatch '^storage-[a-f0-9]{32}$' -or
    $temp.Parent.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
    $temp.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
    !(Test-Path -LiteralPath (Join-Path $temp.FullName 'testdata/storage-test.flag')) -or
    (Get-ChildItem -LiteralPath $temp.FullName -Recurse -Force -Attributes ReparsePoint)) {
    throw 'Unexpected test directory, refusing to remove it.'
}
Remove-Item -LiteralPath $temp.FullName -Recurse -Force
'PASS: fresh start, move, collision, WAL, config, JSON, saved path, missing file warning + restart'
