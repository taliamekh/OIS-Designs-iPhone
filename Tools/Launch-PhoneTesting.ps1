param([string]$UnityEditorPath, [string]$SaveDirectory, [switch]$VerifyContracts, [ValidateSet('PNG','JPEG')][string]$Compression, [switch]$CaptureCpu, [switch]$LocalPreparationOnly)
$ErrorActionPreference = 'Stop'
if ($LocalPreparationOnly -and ($VerifyContracts -or $CaptureCpu)) { throw 'Local preparation does not run tests or capture real phone input.' }
$testingProjectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!$UnityEditorPath) {
    $versionLine = Get-Content -LiteralPath (Join-Path $testingProjectRoot 'ProjectSettings/ProjectVersion.txt') | Where-Object { $_ -like 'm_EditorVersion: *' } | Select-Object -First 1
    $editorVersion = $versionLine.Substring('m_EditorVersion: '.Length).Trim()
    $UnityEditorPath = Join-Path $env:ProgramFiles ('Unity/Hub/Editor/' + $editorVersion + '/Editor/Unity.exe')
}
if (!(Test-Path -LiteralPath $UnityEditorPath)) { throw 'Pass -UnityEditorPath with the installed Unity Editor executable matching ProjectVersion.txt.' }
$rememberedPath = Join-Path $testingProjectRoot 'UserSettings/OisPhoneTesting.json'
if (!$SaveDirectory -and (Test-Path -LiteralPath $rememberedPath)) { $SaveDirectory = (Get-Content -LiteralPath $rememberedPath -Raw | ConvertFrom-Json).saveDirectory }
if (!$SaveDirectory) { $SaveDirectory = 'Logs/phone-testing/saves' }
if (![IO.Path]::IsPathRooted($SaveDirectory)) { $SaveDirectory = Join-Path $testingProjectRoot $SaveDirectory }
$testingLogDirectory = Join-Path $testingProjectRoot 'Logs/phone-testing'
New-Item -ItemType Directory -Path $testingLogDirectory -Force | Out-Null
$runningEditor = Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object { $_.CommandLine -and $_.CommandLine -notmatch '"?-adb2' -and $_.CommandLine.Replace('\','/') -like ('*' + $testingProjectRoot.Replace('\','/') + '*') }
if ($runningEditor) { throw 'This project already has an Editor. Save/close its app project, stop Play and use OIS > Phone testing > Prepare saved iPhone13 Remote profile, or close that Editor before launching.' }
$entrypoint = if ($LocalPreparationOnly) { 'Ois.RoomPreview.Editor.PhoneTestingSession.PrepareLocal' } elseif ($VerifyContracts) { 'Ois.Rooms.Tests.PhoneTestingProfileTests.CheckAndPrepare' } else { 'Ois.RoomPreview.Editor.PhoneTestingSession.Prepare' }
$editorArguments = @('--burst-disable-compilation','-force-d3d11','-projectPath',('"'+$testingProjectRoot+'"'),'-buildTarget','iOS','-executeMethod',$entrypoint,'-ois-demo','-oisSaveDirectory',('"'+$SaveDirectory+'"'),'-logFile',('"'+(Join-Path $testingLogDirectory 'editor.log')+'"'))
if ($Compression) { $editorArguments += @('-oisPhoneTestingCompression',$Compression) }
if ($CaptureCpu) { $editorArguments += '-oisCapturePhoneCpu' }
# The user explicitly opens this interactive testing app. No mouse/keyboard control.
$process = Start-Process -FilePath $UnityEditorPath -ArgumentList $editorArguments -WindowStyle Normal -PassThru
$process.Id | Set-Content -LiteralPath (Join-Path $testingLogDirectory 'editor.pid')
Write-Output ('Opened Unity phone testing Editor PID ' + $process.Id)
