# Builds the pure display model against synthetic daily counters only. No
# application launch or connection to an existing database is required.
$ErrorActionPreference = 'Stop'
$work = Join-Path $PSScriptRoot '../obj/heat-study'
[void][IO.Directory]::CreateDirectory($work)
$work = (Resolve-Path -LiteralPath $work).Path
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../Center/HeatmapData.cs" />
    <Compile Include="../../Center/Loc*.cs" />
    <Compile Include="HeatTest.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath "$work/HeatTest.csproj" -Encoding utf8
@'
using Xi;
using System.Globalization;
static void Check(bool condition, string what)
{
    if (!condition) throw new InvalidOperationException(what);
}
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
Check(HeatmapData.Day(new DateTime(2026, 12, 25)) == "2026-12-25", "invariant storage date");
var data = new HeatmapData();
Check(data.Status(true, false, false).Contains("未开启"), "per-key recording disabled");
Check(data.Status(false, true, false).Contains("暂停"), "keyboard disabled");
Check(data.Status(true, true, false).Contains("等待"), "enabled with no samples yet");
Check(data.Status(true, true, true).Contains("没有"), "historical period without records");
data.Add(0x41, 5);
data.Add(0x41, 3);
data.Add(0x61, 4);
data.Add(0x11, 3);
data.Add(0xA2, 3);
data.Add(0xA3, 4);
data.Add(0x20, 1);
data.Add(0xBD, 2);
Check(data["A"] == 8 && data["小键盘"] == 4 && data["Ctrl"] == 10 && data["空格"] == 1 && data["其他"] == 2, "key labels");
Check(data.Total == 25 && data.Peak == 10, "sum and peak");
Check(data.Status(true, false, false).Contains("已有"), "historical data preserved when disabled");
var labels = HeatmapData.Rows.SelectMany(row => row).ToList();
Check(labels.Count == labels.Distinct().Count(), "no duplicate labels");
for (var code = 0; code < 255; code++) data.Add(code, 1);
Check(labels.Sum(label => data[label]) == data.Total, "every key accounted for exactly once");
Console.WriteLine("PASS heatmap empty states, switch dependency, history, locale, key grouping and totals");
'@ | Set-Content -LiteralPath "$work/HeatTest.cs" -Encoding utf8
dotnet run --project "$work/HeatTest.csproj" -c Release -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Heatmap model check failed.' }
