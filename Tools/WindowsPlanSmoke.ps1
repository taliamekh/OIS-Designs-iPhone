param(
    [Parameter(Mandatory = $true)][string]$DotNetPath,
    [ValidateSet('fixtures', 'benchmark', 'picker')][string]$Mode = 'fixtures'
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$dotNet = (Resolve-Path -LiteralPath $DotNetPath).Path
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("OisWindowsPlanBuild-" + [Guid]::NewGuid().ToString('N'))
$previousTelemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
$previousWorkloadCheck = $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
    $rootForXml = [Security.SecurityElement]::Escape($repo)
    $project = Join-Path $tmp 'WindowsPlanSmoke.csproj'
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <UseAppHost>false</UseAppHost>
    <DefineConstants>UNITY_STANDALONE_WIN</DefineConstants>
    <RestoreSources>$(MSBuildThisFileDirectory)</RestoreSources>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <NoWarn>CS0649</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="REPO/Assets/OIS/Runtime/FloorPlans/PlanInput.cs;REPO/Assets/OIS/Runtime/FloorPlans/WindowsPlan*.cs;REPO/Tools/WindowsPlanSmoke.cs"/>
  </ItemGroup>
</Project>
'@.Replace('REPO', $rootForXml) | Set-Content -LiteralPath $project -Encoding utf8
    $fixtures = Join-Path $PSScriptRoot 'FloorPlanFixtures'
    $arguments = @('run', '--project', $project, '-c', 'Release', '--', $fixtures)
    if ($Mode -ne 'fixtures') { $arguments += "--$Mode" }
    & $dotNet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Windows plan smoke failed with exit code $LASTEXITCODE." }
} finally {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $previousTelemetry
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = $previousWorkloadCheck
    $resolved = (Resolve-Path -LiteralPath $tmp).Path
    $parent = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\', '/')
    if ([IO.Path]::GetDirectoryName($resolved) -eq $parent -and
        [IO.Path]::GetFileName($resolved) -match '^OisWindowsPlanBuild-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
