# Local, virtual-only S02 PRED experiment. Use fresh output outside the project.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Data,
    [Parameter(Mandatory)][string]$Evidence,
    [Parameter(Mandatory)][string]$Python,
    [string]$Unity,
    [ValidateSet(9,10)][int]$Run = 9,
    [string]$Reference,
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path "$PSScriptRoot/../..").Path
$Data = (Resolve-Path -LiteralPath $Data).Path
$Python = (Resolve-Path -LiteralPath $Python).Path
$dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Evidence)
if ($dest.StartsWith($project + '\',[StringComparison]::OrdinalIgnoreCase) -or
    (Test-Path -LiteralPath $dest)) { throw "Supply a new evidence path outside Unity." }
if (!$Offline) { $Unity = (Resolve-Path -LiteralPath $Unity).Path }
if ($Reference) { $Reference = (Resolve-Path -LiteralPath $Reference).Path }
New-Item -ItemType Directory -Path $dest | Out-Null
function Invoke-SignalPython {
    & $Python -B @args
    if ($LASTEXITCODE -ne 0) { throw "Python failed with exit $LASTEXITCODE" }
}
Invoke-SignalPython "$PSScriptRoot/r2_ofner.py" $Data "$dest/experiment" --subject 2
Invoke-SignalPython "$PSScriptRoot/r2_intent.py" "$dest/experiment" "$dest/export" --subject 2 --run $Run --pred-only
Invoke-SignalPython "$PSScriptRoot/r2_stream.py" $Data "$dest/fast" --subject 2 --run $Run --chunk 157
$export = "$dest/export/provenance.json"
if ($Reference) {
    Invoke-SignalPython "$PSScriptRoot/r2_reconcile.py" "$dest/fast" $Reference "$dest/pc2.json" --export $export
}
if ($Offline) {
    Invoke-SignalPython "$PSScriptRoot/r2_stream.py" $Data "$dest/other" --subject 2 --run $Run --chunk 32
    Invoke-SignalPython "$PSScriptRoot/r2_reconcile.py" "$dest/other" "$dest/fast" "$dest/offline.json" --export $export
    return
}
$log = "$dest/unity.jsonl"
$options = '-batchmode -nographics -quit -projectPath "' + $project +
    '" -executeMethod Neuralife.VirtualHand.Editor.EegPredBatch.Run -eegPort 51205' +
    ' -eegCount 18 -eegTimeout 420 -eegOut "' + $log + '" -logFile "' + $dest + '/editor.log"'
$editor = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -ArgumentList $options
for ($i=0; $i -lt 600 -and !(Test-Path -LiteralPath "$log.ready"); $i++) {
    if ($editor.HasExited) { throw 'Unity startup failed. See editor.log.' }
    Start-Sleep -Seconds 1
}
if (!(Test-Path -LiteralPath "$log.ready")) { throw 'Receiver not ready.' }
Invoke-SignalPython "$PSScriptRoot/r2_stream.py" $Data "$dest/realtime" --subject 2 --run $Run --chunk 32 --realtime --port 51205
if (!$editor.WaitForExit(120000) -or $editor.ExitCode -ne 0) { throw 'Check editor.log and packet counts.' }
Invoke-SignalPython "$PSScriptRoot/r2_reconcile.py" "$dest/realtime" "$dest/fast" "$dest/reconcile.json" --unity $log --export $export
