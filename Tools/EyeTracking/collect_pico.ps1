# Copy a completed Eye Lab trial into a local folder. No permission or device settings are changed.
[CmdletBinding()]
param(
    [string]$Adb = 'adb',
    [string]$Output = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'NeuralifeEyeLab'),
    [string]$FileName
)
$ErrorActionPreference = 'Stop'
$package = 'com.neuralife.eyetrackinglab'
$folder = "/sdcard/Android/data/$package/files/EyeLab"
if (-not (Get-Command $Adb -ErrorAction SilentlyContinue)) {
    $unityAdb='D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
    if (-not (Test-Path -LiteralPath $unityAdb)) {throw 'Supply the path to adb.exe via -Adb.'}
    $Adb=$unityAdb
}
if ((& $Adb get-state) -ne 'device') { throw 'Connect one authorized PICO via USB debugging.' }
$access=(& $Adb shell dumpsys package $package | Select-String 'permission.EYE_TRACKING: granted=true')
if (!$access) { Write-Warning 'Eye permission is currently not granted. Check source in the recorded trial.' }
$candidates=@((& $Adb shell ls -1 $folder 2>$null) | Where-Object {$_ -cmatch '^EyeLab_[0-9]{8}_[0-9]{6}_[0-9]{3}_[0-9a-f]{6}\.csv$'} | Sort-Object -Descending)
if (!$FileName) { $FileName=$candidates | Select-Object -First 1 }
if (!$FileName -or $FileName -cnotin $candidates) { throw 'No matching trial. Finish and save one in Eye Lab.' }
$null=New-Item -ItemType Directory -Path $Output -Force
$file=Join-Path $Output $FileName
if (!(Test-Path -LiteralPath $file)) {
    & $Adb pull "$folder/$FileName" $file
    if ($LASTEXITCODE -ne 0) { throw 'Unable to copy selected trial.' }
}
if ((Get-Content -LiteralPath $file -Tail 1) -notmatch ',"end",') {
    throw 'Incomplete session. Keep this copy for troubleshooting and use a new -Output after the trial ends.'
}
& python -I (Join-Path $PSScriptRoot 'analyze_gaze.py') $file
if ($LASTEXITCODE -ne 0) { throw 'Analysis failed. Check Python and the CSV format.' }
