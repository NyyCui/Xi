# Run against private fixture files only. Never points at the user's local Xi database.
param([string]$BinDir=(Join-Path $PSScriptRoot '../out'))
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$out = Resolve-XiTestRoot $BinDir
$work = Join-Path $PSScriptRoot ('../obj/software-' + [guid]::NewGuid().ToString('N'))
$work = [IO.Path]::GetFullPath($work)
New-Item -ItemType Directory -Path $work | Out-Null
Copy-XiTestPackage -Source $out -Destination $work
$data = Join-Path $work 'testdata'
New-Item -ItemType Directory -Path $data | Out-Null
New-Item -ItemType File -Path (Join-Path $data 'software-test.flag') | Out-Null
& (Join-Path $PSScriptRoot 'core.ps1') -BinDir $work
$db = Join-Path $data 'activity.db'
if (!(Test-Path -LiteralPath $db)) {throw 'Missing test database'}
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class XiSoftwareFixture {
    [DllImport("winsqlite3", CharSet=CharSet.Unicode, ExactSpelling=true)]
    public static extern int sqlite3_open16(string file, out IntPtr db);
    [DllImport("winsqlite3")]
    public static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr cb, IntPtr data, IntPtr err);
    [DllImport("winsqlite3")]
    public static extern int sqlite3_close(IntPtr db);
}
"@
function Write-XiFixture([string]$sql) {
    $connection = [IntPtr]::Zero
    try {
        if ([XiSoftwareFixture]::sqlite3_open16($db,[ref]$connection)) {throw 'Cannot open isolated database'}
        if ([XiSoftwareFixture]::sqlite3_exec($connection,$sql,0,0,0)) {throw 'Fixture insertion failed'}
    } finally {
        if ($connection -ne [IntPtr]::Zero) { [void][XiSoftwareFixture]::sqlite3_close($connection) }
    }
}
$t = [DateTimeOffset]::Now.ToUnixTimeSeconds()
Write-XiFixture @"
BEGIN;
INSERT INTO process_image(id,path,pid,born) VALUES
(11,'C:\Sample\Weixin.exe',7050,133000000000000000),
(12,'C:\Sample\WeChatAppEx.exe',7051,133000000000000010),
(13,'C:\Sample\WeChatAppEx.exe',7051,133000000000000020),
(14,'C:\First\helper.exe',1130,133000000000000000),
(15,'C:\Second\helper.exe',1140,133000000000000010);
INSERT INTO usage(t,app,ms,k,l,r,mid,wheel,px,entries,image_id) VALUES
($t,'Weixin.exe',1000,1,1,0,0,0,0,1,11),
($t,'WeChatAppEx.exe',2000,2,0,2,0,0,0,1,12),
($t,'WeChatAppEx.exe',3000,3,0,0,3,0,0,0,13),
($t,'WeChat.exe',4000,4,4,0,0,0,0,1,NULL),
($t,'wechat.EXE',5000,5,5,0,0,0,0,0,NULL),
($t,'helper.exe',6000,6,6,0,0,0,0,0,14),
($t,'helper.exe',7000,7,7,0,0,0,0,0,15);
COMMIT;
"@
$log = & (Join-Path $PSScriptRoot 'smoke.ps1') -BinDir $work
if (@($log -eq 'Group 微信 4 15000 15 15').Count -ne 2 -or @($log -match '^Group helper\.exe 1 ').Count -ne 4) {
    throw "Failed to group process instances or separated unrelated processes. $log"
}
# Recreate only the pre-upgrade columns in this temporary database.
Write-XiFixture @"
BEGIN;
ALTER TABLE usage RENAME TO new_usage;
CREATE TABLE usage AS SELECT t,app,ms,k,l,r,mid,wheel,px,entries FROM new_usage;
ALTER TABLE snapshot RENAME TO new_snapshot;
CREATE TABLE snapshot AS SELECT t,app,ram,cpu,rd,wr,alert FROM new_snapshot;
ALTER TABLE process_image RENAME TO new_images;
COMMIT;
"@
$legacy = & (Join-Path $PSScriptRoot 'smoke.ps1') -BinDir $work
if (@($legacy -eq 'Group 微信 3 15000 15 15').Count -ne 2) {throw "Legacy grouping failed. $legacy"}
# Only discard the successful run's isolated copy, never an existing data folder.
$parent = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../obj'))
$temp = Get-Item -LiteralPath $work -Force
if ($temp.Parent.FullName -ne $parent -or $temp.Name -notmatch '^software-[a-f0-9]{32}$' -or
    $temp.Parent.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
    $temp.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
    !(Test-Path -LiteralPath (Join-Path $temp.FullName 'testdata/software-test.flag')) -or
    (Get-ChildItem -LiteralPath $temp.FullName -Recurse -Force -Attributes ReparsePoint)) {
    throw 'Unexpected test directory, refusing to remove it.'
}
Remove-Item -LiteralPath $temp.FullName -Recurse -Force
'PASS process grouping, PID reuse, same name across folders, legacy data, theme and disclosure'
