# Pure analytics model. Uses in-memory SQLite, synthetic identities and a
# randomly named INI beside the test binary. No monitoring instance is launched.
$ErrorActionPreference = 'Stop'
$work = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../obj/analytics-work'))
[void][IO.Directory]::CreateDirectory($work)
$project = Join-Path $work 'AnalyticsTest.csproj'
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../Center/AnalyticsModel.cs" />
    <Compile Include="../../Center/HistoryIndex.cs" />
    <Compile Include="../../Center/SoftwareLedger.cs" />
    <Compile Include="../../Center/FocusAnalysis.cs" />
    <Compile Include="../../Center/HeatmapData.cs" />
    <Compile Include="../../Center/Loc*.cs" />
    <Compile Include="../../tests/AnalyticsTests.cs" />
    <PackageReference Include="Microsoft.Data.Sqlite.Core" Version="10.0.9" />
    <PackageReference Include="SQLitePCLRaw.provider.winsqlite3" Version="2.1.11" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath $project -Encoding utf8
dotnet run --project $project -c Release -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Analytics model checks failed.' }
