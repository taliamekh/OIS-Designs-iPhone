param(
    [Parameter(Mandatory = $true)][string]$Package,
    [Parameter(Mandatory = $true)][string]$Evidence,
    [string]$Fixture = (Join-Path $Package 'asymmetric.oisreplay')
)
$ErrorActionPreference = 'Stop'
$player = (Resolve-Path -LiteralPath (Join-Path $Package 'OisScan.exe')).Path
$inputPath = (Resolve-Path -LiteralPath $Fixture).Path
# A new evidence directory owns both player processes and the synthetic home sentinel.
$root = (New-Item -ItemType Directory -Path $Evidence).FullName
$store = Join-Path $root 'player-store'
foreach ($mode in 'Verify', 'Reopen') {
    $report = Join-Path $root "$mode.json"
    $log = Join-Path $root "$mode.log"
    $arguments = @("-ois${mode}Scan", ('"' + $report + '"'), '-oisScanFixture', ('"' + $inputPath + '"'),
        '-oisSaveDirectory', ('"' + $store + '"'), '-logFile', ('"' + $log + '"'),
        '-ois-phone-preview', '-screen-width', '390', '-screen-height', '844', '-screen-fullscreen', '0')
    $playerProcess = Start-Process -FilePath $player -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (!$playerProcess.WaitForExit(180000)) {
        $playerProcess.Kill()
        throw "$mode timed out. See $log"
    }
    if ($playerProcess.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) { throw "$mode failed. See $log" }
    $result = Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
    if ($result.passed -ne $true) { throw "$mode failed. See $report" }
    $result | ConvertTo-Json
}
