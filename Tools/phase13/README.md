# Recognition checks

Run from the repository root in PowerShell. The runner compiles the local C# sources with Unity's bundled .NET SDK and its local Newtonsoft.Json reference. It does not open Unity or restore packages from the network. All inputs are synthetic. Keep the original fixture manifest and its scoring tolerances intact.

```powershell
$python = 'python'
$fixtureManifest = Join-Path $env:TEMP 'ois-phase13-fixtures\manifest.json'
# Keep an existing frozen pack and only generate when it is absent.
if (!(Test-Path -LiteralPath $fixtureManifest)) {
    & $python .\Tools\phase13\generate_fixtures.py --output (Split-Path $fixtureManifest)
}
& .\Tools\phase13\Run-RecognitionChecks.ps1 -FixtureManifest $fixtureManifest

# A separate generator varies stroke weights, resolution, rotation and symbol placement.
$variantManifest = & $python .\Tools\phase13\generate_variations.py $fixtureManifest
& .\Tools\phase13\Run-RecognitionChecks.ps1 -FixtureManifest $variantManifest

# Reproduce Windows provider rasters and capture the scaled calibration.
$capture = Join-Path $env:TEMP ('ois-phase13-native-capture-' + [Guid]::NewGuid().ToString('N'))
& .\Tools\phase13\Run-RecognitionChecks.ps1 -FixtureManifest $fixtureManifest -NativePreviewOutput $capture
# Reuse exactly those captures for later runs without rendering again.
& .\Tools\phase13\Run-RecognitionChecks.ps1 -FixtureManifest (Join-Path $capture 'manifest.json')
```
