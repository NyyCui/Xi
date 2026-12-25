$ErrorActionPreference='Stop'
$work=Join-Path $PSScriptRoot '../obj/history-check'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$work=(Resolve-Path $work).Path
'<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework>
    <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../Center/HistoryIndex.cs" />
    <Compile Include="../../tests/HistoryTests.cs" />
    <PackageReference Include="Microsoft.Data.Sqlite.Core" Version="10.0.9" />
    <PackageReference Include="SQLitePCLRaw.provider.winsqlite3" Version="2.1.11" />
  </ItemGroup>
</Project>' | Set-Content -LiteralPath "$work/HistoryChecks.csproj" -Encoding utf8
dotnet run --project "$work/HistoryChecks.csproj" -c Release -- "$work"
if ($LASTEXITCODE) {throw 'History validation failed'}
