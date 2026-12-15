# Offline exercise of the real collector + analyzer. No ADB executable or headset is used.
$ErrorActionPreference = 'Stop'
$trial = 'EyeLab_20261215_010101_123_abcdef.csv'
$root = Join-Path ([IO.Path]::GetTempPath()) ('EyeLab-test-' + [guid]::NewGuid().ToString('N'))
$local = Join-Path $root $trial
$begin = @(
    'time_s,task,event,source,hand,hand_source,target_id,object_id,expected_id,result,transition'
    '0,"NinePoints","begin","SimulatedMouse",,,,,,,'
) -join "`n"
$end = '1,"NinePoints","end","SimulatedMouse",,,,,,"stopped;duration_s=1",'
$full = $begin + "`n" + $end + "`n"
$device = @{ data=$full; pulls=0; exitCode=0 }

function Invoke-TestEyeAdb {
    $global:LASTEXITCODE = 0
    switch ($args[0]) {
        'get-state' { 'device' }
        'shell' {
            if ($args[1] -eq 'dumpsys') { 'permission.EYE_TRACKING: granted=true' }
            elseif ($args[1] -eq 'ls') { $trial }
            else { throw 'Unexpected shell action' }
        }
        'pull' {
            $device.pulls++
            [IO.File]::WriteAllText($args[2], $device.data)
            $global:LASTEXITCODE = $device.exitCode
        }
        default { throw 'Unexpected adb action' }
    }
}

function Invoke-TestCollection {
    & "$PSScriptRoot/collect_pico.ps1" -Adb Invoke-TestEyeAdb -Output $root -FileName $trial
}

$dir = New-Item -ItemType Directory -Path $root
try {
    # A failed transfer and two malformed final rows must never become the named CSV.
    foreach ($fragment in @($begin, '1,"NinePoints","end","SimulatedMouse",', '1,"NinePoints","sample","SimulatedMouse",,,,,,"end",')) {
        $device.data = $begin + "`n" + $fragment + "`n"
        $device.exitCode = [int]($fragment -eq $begin)
        $failure = $null
        try { Invoke-TestCollection } catch { $failure = $_.Exception.Message }
        $expected = if ($device.exitCode) { 'Unable to copy*' } else { 'Incomplete session*' }
        if ($failure -notlike $expected -or (Get-ChildItem -LiteralPath $root -Force)) { throw "Unexpected partial pull: $failure" }
    }
    # Simulate a partial file left by a previous version. Retry into that same folder.
    [IO.File]::WriteAllText($local, $begin)
    $device.data = $full
    Invoke-TestCollection
    if ([IO.File]::ReadAllText($local) -cne $full -or $device.pulls -ne 4) { throw 'Retry did not repair the CSV.' }
    $summary = Join-Path ([IO.Path]::ChangeExtension($local, $null)) 'summary.json'
    if (!(Get-Content -LiteralPath $summary -Raw -Encoding UTF8 | ConvertFrom-Json).complete_record) { throw 'Missing end record.' }

    $device.data = $full.Replace('stopped','complete')
    Invoke-TestCollection
    if ($device.pulls -ne 4 -or [IO.File]::ReadAllText($local) -cne $full) { throw 'Completed original was overwritten.' }
    # A different, naturally completed trial takes the first-download path.
    $trial = $trial.Replace('abcdef','123abc')
    Invoke-TestCollection
    if ([IO.File]::ReadAllText((Join-Path $root $trial)) -cne $device.data) { throw 'First download failed.' }
    'PASS: failed transfer, truncated end, misplaced end, same-folder retry, complete original preserved, first download'
}
finally {
    if ($dir.FullName -eq $root) { Remove-Item -LiteralPath $dir.FullName -Recurse -Force }
}
