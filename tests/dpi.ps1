param([Alias('BinDir')][string]$Bin='out')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Probe {
[DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
[DllImport("user32.dll")] public static extern int GetAwarenessFromDpiAwarenessContext(IntPtr h);
[DllImport("user32.dll")] public static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out RECT r);
[StructLayout(LayoutKind.Sequential)] public struct RECT {public int x,y,right,bottom;}
}
"@
$Bin=Resolve-XiTestRoot $Bin
$exe=Resolve-XiCenterPath $Bin
$since=Get-Date
$p=Start-Process -FilePath $exe -ArgumentList '--test' -WindowStyle Hidden -PassThru
for($i=0;$i -lt 60;$i++){Start-Sleep -Milliseconds 100;$p.Refresh();if($p.MainWindowHandle -ne 0){break}}
$h=$p.MainWindowHandle
$ctx=[Probe]::GetWindowDpiAwarenessContext($h)
$r=New-Object Probe+RECT
[void][Probe]::GetWindowRect($h,[ref]$r)
$result=[pscustomobject]@{Dpi=[Probe]::GetDpiForWindow($h);Aware=[Probe]::GetAwarenessFromDpiAwarenessContext($ctx);PMv2=[Probe]::AreDpiAwarenessContextsEqual($ctx,[intptr](-4));Width=$r.right-$r.x;Height=$r.bottom-$r.y}
if(!$p.WaitForExit(55000)){throw "Smoke timed out pid=$($p.Id)"}
$result
$report=Join-Path $Bin 'testdata/smoke.txt'
if(!$result.PMv2 -or $result.Dpi -lt 96 -or $p.ExitCode -or !(Test-Path -LiteralPath $report) -or (Get-Item -LiteralPath $report).LastWriteTime -lt $since -or (Get-Content -LiteralPath $report -Tail 1) -ne 'PASS'){
    Get-Content -LiteralPath (Join-Path $Bin 'testdata/error.txt') -ErrorAction SilentlyContinue
    throw 'DPI or page test failed'
}
