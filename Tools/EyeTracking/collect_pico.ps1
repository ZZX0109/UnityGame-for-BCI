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
function Test-EyeLabRecordClosed([string]$Path) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    $header = Get-Content -LiteralPath $Path -Encoding UTF8 -TotalCount 1
    $tail = Get-Content -LiteralPath $Path -Encoding UTF8 -Tail 1
    if (!$header -or !$tail) { return $false }
    # The sentinel must land in the expected column even when the end row has trailing empty fields.
    $row = ConvertFrom-Csv -InputObject @("$header,_eof", "$tail,ok")
    return $row.event -ceq 'end' -and $row._eof -ceq 'ok'
}

$directory = New-Item -ItemType Directory -Path $Output -Force
$file = Join-Path $directory.FullName $FileName
if (!(Test-EyeLabRecordClosed $file)) {
    $temp = "$file.$([guid]::NewGuid().ToString('N')).part"
    try {
        & $Adb pull "$folder/$FileName" $temp
        if ($LASTEXITCODE -ne 0) { throw 'Unable to copy selected trial.' }
        if (!(Test-EyeLabRecordClosed $temp)) {
            throw 'Incomplete session. Finish and save the trial, then retry with the same -Output.'
        }
        if (!(Test-Path -LiteralPath $file)) {
            [IO.File]::Move($temp, $file)
        } elseif (!(Test-EyeLabRecordClosed $file)) {
            [IO.File]::Replace($temp, $file, [NullString]::Value)
        }
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}
& python -I (Join-Path $PSScriptRoot 'analyze_gaze.py') $file
if ($LASTEXITCODE -ne 0) { throw 'Analysis failed. Check Python and the CSV format.' }
