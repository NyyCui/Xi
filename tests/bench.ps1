param([string]$BinDir='out',[string]$Mode='strip')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'layout.ps1')
$folder=Resolve-XiTestRoot $BinDir
$bin=Join-Path $folder 'Xi.exe'
$p=Start-Process -FilePath $bin -ArgumentList "--bench $Mode" -PassThru -WindowStyle Hidden
Start-Sleep 4
$p.Refresh()
if($p.HasExited){throw "Exit $($p.ExitCode)"}
$time=$p.TotalProcessorTime
$start=Get-Date
$samples=1..12 | ForEach-Object {
 Start-Sleep 5
 $p.Refresh()
 if($p.HasExited){throw "benchmark ended before sample"}
 $w=Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "IDProcess=$($p.Id)" -ErrorAction SilentlyContinue
 [PSCustomObject]@{RSS=[math]::Round($p.WorkingSet64/1MB,2);PrivateMB=[math]::Round($p.PrivateMemorySize64/1MB,2);PrivateWS=[math]::Round($w.WorkingSetPrivate/1MB,2)}
}
$p.Refresh()
if($p.HasExited){throw "benchmark ended too soon"}
$cpu=($p.TotalProcessorTime-$time).TotalSeconds/((Get-Date)-$start).TotalSeconds
[pscustomobject]@{Mode=$Mode;CpuPercent=[math]::Round(100*$cpu/[Environment]::ProcessorCount,4);CorePercent=[math]::Round(100*$cpu,4);Samples=$samples} | ConvertTo-Json -Depth 4 | Tee-Object -FilePath (Join-Path $folder "bench-$Mode.json")

if(!$p.WaitForExit(45000)){throw 'Benchmark did not exit'}
