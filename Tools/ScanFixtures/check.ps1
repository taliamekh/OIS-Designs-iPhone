param([string]$EditorData = 'C:\Program Files\Unity\Hub\Editor\6000.6.5f1\Editor\Data', [switch]$CompileOnly)
$ErrorActionPreference = 'Stop'
$scanRepo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$scanOutput = Join-Path ([IO.Path]::GetTempPath()) ('ois-scan-csharp-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scanOutput | Out-Null
try {
    $scanSdk = Join-Path $EditorData 'DotNetSdk'
    $scanDotnet = Join-Path $scanSdk 'dotnet.exe'
    $scanCompiler = Join-Path $scanSdk 'sdk\8.0.318\Roslyn\bincore\csc.dll'
    $scanReferences = Join-Path $scanSdk 'packs\Microsoft.NETCore.App.Ref\8.0.21\ref\net8.0'
    $scanNewtonsoft = Join-Path $EditorData 'Managed\Newtonsoft.Json.dll'
    $scanNunit = Join-Path $EditorData 'Resources\PackageManager\BuiltInPackages\com.unity.ext.nunit\net472\unity-custom\nunit.framework.dll'
    $scanAssembly = Join-Path $scanOutput 'ScanFixtureChecks.dll'
    $scanArgs = @('/nologo', '/target:exe', '/langversion:9.0', "/out:$scanAssembly")
    $scanArgs += Get-ChildItem -LiteralPath $scanReferences -Filter '*.dll' | ForEach-Object { '/reference:' + $_.FullName }
    $scanArgs += @("/reference:$scanNewtonsoft", "/reference:$scanNunit")
    $scanArgs += Get-ChildItem -LiteralPath (Join-Path $scanRepo 'Assets\OIS\Domain') -Filter '*.cs' | ForEach-Object { $_.FullName }
    $scanArgs += Get-ChildItem -LiteralPath (Join-Path $scanRepo 'Assets\OIS\Scanning\Core') -Filter '*.cs' | ForEach-Object { $_.FullName }
    $scanArgs += Get-ChildItem -LiteralPath (Join-Path $scanRepo 'Assets\OIS\Tests\EditMode') -Filter 'Scan*.cs' | ForEach-Object { $_.FullName }
    $scanArgs += Join-Path $PSScriptRoot 'Program.cs'
    & $scanDotnet $scanCompiler @scanArgs
    if ($LASTEXITCODE -ne 0) { throw 'Scan C# compilation failed.' }
    Write-Output 'Scan domain, canonical processor and focused NUnit sources compiled successfully.'
    if ($CompileOnly) { return }
    Copy-Item -LiteralPath $scanNewtonsoft -Destination $scanOutput
    Copy-Item -LiteralPath $scanNunit -Destination $scanOutput
    Set-Content -LiteralPath (Join-Path $scanOutput 'ScanFixtureChecks.runtimeconfig.json') -Encoding UTF8 -Value '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.21"}}}'
    Push-Location $scanRepo
    try {
        & $scanDotnet $scanAssembly
        if ($LASTEXITCODE -ne 0) { throw 'Scan C# regression checks failed.' }
    } finally { Pop-Location }
} finally {
    # Delete only this checked, uniquely allocated temporary output directory.
    $scanResolvedOutput = [IO.Path]::GetFullPath($scanOutput)
    $scanTempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if (!$scanResolvedOutput.StartsWith($scanTempRoot, [StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetFileName($scanResolvedOutput) -notlike 'ois-scan-csharp-*') { throw 'Unexpected scan check output path.' }
    Remove-Item -LiteralPath $scanResolvedOutput -Recurse -Force
}
