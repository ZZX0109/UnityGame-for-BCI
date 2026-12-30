$ErrorActionPreference="Stop"
$workspace=Split-Path $PSScriptRoot
$original=$env:PYTHONPATH
Push-Location (Join-Path $workspace 'Opt')
try {
    # The pinned numerical stack takes precedence over the local EEG runtime modules.
    $env:PYTHONPATH="D:/NeuralifeQA/UnifiedEvidence-1228/pinned;D:/NeuralifeQA/UnifiedEvidence-1228/deps;$env:USERPROFILE/Desktop/Brain-computer Rehabilitation/Neuralife_ManualQA/V2/outputs/EEGStudio-20261224/Neuralife EEG Studio/Signal/modules;$env:PYTHONPATH"
    & 'D:/SoftwareManagement/dev/Python312/python.exe' -B -X utf8 -m unittest discover -s Tools/DualTrack -t . -v
    if($LASTEXITCODE -ne 0){throw "B unit test failed"}
} finally {
    Pop-Location
    $env:PYTHONPATH=$original
}
