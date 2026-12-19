param(
    [Parameter(Mandatory = $true)][string]$PlayerPath,
    [string]$ReplayPath,
    [string]$SaveDirectory,
    [switch]$Projects
)
$ErrorActionPreference = 'Stop'
$player = (Resolve-Path -LiteralPath $PlayerPath).Path
if (!$SaveDirectory) {
    $SaveDirectory = Join-Path $env:LOCALAPPDATA 'OIS Combined Review\projects'
}
# Windows PowerShell 5.1 does not expose Path.IsPathFullyQualified.
if ($SaveDirectory -notmatch '^[A-Za-z]:[\\/]' -or $SaveDirectory.Contains('"')) { throw 'Use an absolute local save directory.' }
$SaveDirectory = [IO.Path]::GetFullPath($SaveDirectory).TrimEnd('\','/')
if ($SaveDirectory.Length -le 2) { throw 'Choose a project folder.' }
$quoted = @('-oisSaveDirectory', ('"' + $SaveDirectory + '"'),
    '-ois-phone-preview', '-screen-width', '390', '-screen-height', '844', '-screen-fullscreen', '0')
if (!$Projects) {
    if (!$ReplayPath) { $ReplayPath = Join-Path $PSScriptRoot 'asymmetric.oisreplay' }
    $replay = (Resolve-Path -LiteralPath $ReplayPath).Path
    $quoted += @('-oisScanReplay', ('"' + $replay + '"'))
}
# The user invokes this launcher to open the interactive review window.
Start-Process -FilePath $player -ArgumentList $quoted -PassThru
