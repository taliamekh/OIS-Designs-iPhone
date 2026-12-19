param([string]$UnityEditorData = 'C:/Program Files/Unity/Hub/Editor/6000.6.5f1/Editor/Data')
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$editorData = (Resolve-Path -LiteralPath $UnityEditorData).Path
$dotNet = Join-Path $editorData 'DotNetSdk/dotnet.exe'
$taskTemp = Join-Path ([IO.Path]::GetTempPath()) ('ois-scan-transport-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskTemp | Out-Null
$repoXml = [Security.SecurityElement]::Escape($repo)
$jsonXml = [Security.SecurityElement]::Escape((Join-Path $editorData 'Managed/Newtonsoft.Json.dll'))
$project = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><UseAppHost>false</UseAppHost>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems><RestoreSources>$(MSBuildThisFileDirectory)</RestoreSources>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="REPO/Assets/OIS/Runtime/Scanning/ScanStreamProtocol.cs" />
    <Compile Include="REPO/Assets/OIS/Runtime/Scanning/ScanStreamReceiver.cs" />
    <Compile Include="REPO/Tools/Scanning/ScanTransportSmoke.cs" />
    <Reference Include="Newtonsoft.Json"><HintPath>JSONDLL</HintPath></Reference>
  </ItemGroup>
</Project>
'@.Replace('REPO', $repoXml).Replace('JSONDLL', $jsonXml)
try {
    $projectPath = Join-Path $taskTemp 'Smoke.csproj'
    [IO.File]::WriteAllText($projectPath, $project)
    & $dotNet run --project $projectPath --configuration Release -- (Join-Path $PSScriptRoot 'asymmetric.oisreplay')
    if ($LASTEXITCODE -ne 0) { throw "Transport smoke failed with exit code $LASTEXITCODE." }
} finally {
    $resolved = [IO.Path]::GetFullPath($taskTemp)
    if ([IO.Path]::GetDirectoryName($resolved) -eq [IO.Path]::GetTempPath().TrimEnd('\', '/') -and
        [IO.Path]::GetFileName($resolved) -match '^ois-scan-transport-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
