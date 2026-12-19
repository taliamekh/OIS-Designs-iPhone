param(
    [string]$FixtureManifest,
    [string]$DotNet = 'C:\Program Files\Unity\Hub\Editor\6000.6.5f1\Editor\Data\DotNetSdk\dotnet.exe',
    [string]$NativePreviewOutput
)

$ErrorActionPreference = 'Stop'
if ($NativePreviewOutput -and !$FixtureManifest) { throw 'A fixture manifest is required for native preview capture.' }
$source = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$workspace = Join-Path ([IO.Path]::GetTempPath()) ('OisPhase13Checks-' + [Guid]::NewGuid().ToString('N'))
New-Item -Path $workspace -ItemType Directory | Out-Null
$recognition = [Security.SecurityElement]::Escape((Join-Path $source 'Assets\OIS\Recognition\*.cs'))
$recognitionFloor = [Security.SecurityElement]::Escape((Join-Path $source 'Assets\OIS\RecognitionFloor\*.cs'))
$rooms = [Security.SecurityElement]::Escape((Join-Path $source 'Assets\OIS\Domain\*.cs'))
$checks = [Security.SecurityElement]::Escape((Join-Path $PSScriptRoot '*.cs'))
$matcher = [Security.SecurityElement]::Escape((Join-Path $source 'Assets\OIS\Tests\PlayMode\PlanAccuracyMatch.cs'))
$targetFramework = if ($NativePreviewOutput) { 'net8.0-windows' } else { 'net8.0' }
$nativeProperties = $null
$nativeSources = $null
if ($NativePreviewOutput) {
    $runtime = [Security.SecurityElement]::Escape((Join-Path $source 'Assets\OIS\Runtime\FloorPlans'))
    $capture = [Security.SecurityElement]::Escape((Join-Path $PSScriptRoot 'native\*.cs'))
    $nativeProperties = @'
    <DefineConstants>UNITY_STANDALONE_WIN;NATIVE_PREVIEW_CHECKS</DefineConstants>
    <UseWindowsForms>true</UseWindowsForms>
    <NoWarn>CS0649</NoWarn>
'@
    $nativeSources = "    <Compile Include=""$runtime\PlanInput.cs;$runtime\WindowsPlan*.cs;$capture"" />"
}
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$targetFramework</TargetFramework>
    <UseAppHost>false</UseAppHost>
    <LangVersion>9</LangVersion>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <RestoreSources>`$(MSBuildThisFileDirectory)</RestoreSources>
$nativeProperties
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$recognition" />
    <Compile Include="$recognitionFloor" />
    <Compile Include="$rooms" />
    <Compile Include="$checks" />
    <Compile Include="$matcher" />
$nativeSources
    <Reference Include="Newtonsoft.Json">
      <HintPath>`$(MSBuildToolsPath)\Newtonsoft.Json.dll</HintPath>
    </Reference>
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $workspace 'RecognitionChecks.csproj') -Encoding utf8

try {
    $previousTelemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
    $previousWorkloadCheck = $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
    $options = @('run','--project',(Join-Path $workspace 'RecognitionChecks.csproj'),'--configuration','Release')
    if ($FixtureManifest) { $options += @('--', (Resolve-Path -LiteralPath $FixtureManifest).Path) }
    if ($NativePreviewOutput) { $options += $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($NativePreviewOutput) }
    & $DotNet @options
    if ($LASTEXITCODE -ne 0) { throw "Recognition checks exited with code $LASTEXITCODE." }
} finally {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $previousTelemetry
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = $previousWorkloadCheck
    $target = Get-Item -LiteralPath $workspace
    $tempParent = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\', '/')
    if ($target.Parent.FullName -eq $tempParent -and
        $target.Name -match '^OisPhase13Checks-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $target.FullName -Recurse -Force
    }
}
