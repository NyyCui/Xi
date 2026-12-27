# Exercise the same WM_CLOSE posted by "退出汐", only against the test HWND.
param([string]$BinDir='out')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$folder=Resolve-XiTestRoot $BinDir
$centerPath = Resolve-XiCenterPath $folder
$ready=Join-Path $folder 'testdata/center-ready.txt'
Add-Type -TypeDefinition @"
public static class XiLifetimeProbe {
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    public static extern System.IntPtr FindWindow(string cls, System.IntPtr title);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern int GetWindowThreadProcessId(System.IntPtr window, out int id);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool PostMessage(System.IntPtr hwnd, int msg, System.IntPtr w, System.IntPtr l);
}
"@

function Get-XiTestWindow([int]$ProcessId) {
    $h = [XiLifetimeProbe]::FindWindow('XiTest.v1',[IntPtr]::Zero)
    $owner=0
    [void][XiLifetimeProbe]::GetWindowThreadProcessId($h,[ref]$owner)
    if($h -ne [IntPtr]::Zero -and $owner -eq $ProcessId) {return $h}
    return 0
}
function Start-XiTestCenter([string]$Options) {
    $app=Start-Process -FilePath $centerPath -ArgumentList "--test --lifetime-test $Options" -WindowStyle Hidden -PassThru
    for ($i=0;$i -lt 220;$i++) {
        if ($app.HasExited) {throw "Center exited early ($($app.ExitCode))"}
        if ((Test-Path -LiteralPath $ready) -and (Get-Content -LiteralPath $ready -ErrorAction SilentlyContinue) -eq $app.Id) {return $app}
        Start-Sleep -Milliseconds 75
    }
    throw "Center did not signal readiness. Check isolated testdata/error.txt."
}
function Close-XiTestWindow([IntPtr]$Handle,[Diagnostics.Process]$App) {
    $owner=0
    [void][XiLifetimeProbe]::GetWindowThreadProcessId($Handle,[ref]$owner)
    if ($Handle -eq [IntPtr]::Zero -or $owner -ne $App.Id) {throw 'Test HWND changed'}
    [void][XiLifetimeProbe]::PostMessage($Handle,0x0010,0,0)
    if (!$App.WaitForExit(7000) -or $App.ExitCode) {throw "Unclean shutdown $($App.Id)"}
}
if ([XiLifetimeProbe]::FindWindow('XiTest.v1',[IntPtr]::Zero) -ne [IntPtr]::Zero) {throw 'Another benchmark is running'}
& (Join-Path $PSScriptRoot 'core.ps1') -BinDir $BinDir
foreach ($case in 'normal','minimized','dialog') {
    $monitor = Start-Process -FilePath (Join-Path $folder 'Xi.exe') -ArgumentList '--bench tray' -WindowStyle Hidden -PassThru
    $center = $null
    try {
        for ($i=0;$i -lt 100;$i++) {
            $hwnd=Get-XiTestWindow $monitor.Id
            if ($hwnd) {break}
            Start-Sleep -Milliseconds 70
        }
        if (!$hwnd) {throw 'Test monitor failed to start'}
        if ($case -eq 'normal') {
            $center=Start-XiTestCenter '--language-sync'
            $center.Refresh()
            Close-XiTestWindow $center.MainWindowHandle $center
            if ($monitor.HasExited) {throw 'Closing the center stopped the monitor'}
            'PASS closing center only preserves monitoring'
        }
        $argsForCenter="--monitor $($monitor.Id)"
        if ($case -eq 'normal') {$argsForCenter+=' --language-restore'}
        if ($case -eq 'dialog') {$argsForCenter+=' --with-dialog'}
        $center=Start-XiTestCenter $argsForCenter
        if ($case -eq 'normal') { 'PASS English and Chinese monitor sync, language and sidebar restored on restart' }
        if ($case -eq 'minimized') {
            $center.Refresh()
            if (!$center.MainWindowHandle) {throw 'No center HWND'}
            [void][XiLifetimeProbe]::PostMessage($center.MainWindowHandle,0x112,0xF020,0)
            Start-Sleep -Milliseconds 200
        }
        $timer=[Diagnostics.Stopwatch]::StartNew()
        Close-XiTestWindow $hwnd $monitor
        if (!$center.WaitForExit(6000) -or $center.ExitCode) {throw "Center survived or crashed in $case"}
        "PASS $case both exited in $($timer.ElapsedMilliseconds) ms"
    } finally {
        if (!$monitor.HasExited -and (Get-XiTestWindow $monitor.Id)) {Close-XiTestWindow $hwnd $monitor}
        if ($center -and !$center.HasExited -and $center.MainWindowHandle) {Close-XiTestWindow $center.MainWindowHandle $center}
    }
}
$late=Start-Process -FilePath $centerPath -ArgumentList "--test --lifetime-test --monitor $($monitor.Id)" -WindowStyle Hidden -PassThru
if (!$late.WaitForExit(8000) -or $late.ExitCode -or [XiLifetimeProbe]::FindWindow('XiTest.v1',[IntPtr]::Zero) -ne [IntPtr]::Zero) {throw 'Orphaned launch'}
'PASS late center does not restart a stopped monitor'
