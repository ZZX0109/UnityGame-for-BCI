#requires -Version 7.4
param([string]$IndexPath, [string]$OutFile)
$ErrorActionPreference = 'Stop'
$runtime = Join-Path $PSScriptRoot '../../Assets/GooseCove/Breakfast/Runtime'
if (-not ('GooseCove.Breakfast.CupShadow' -as [type])) {
    Add-Type -Path @("$runtime/BreakfastDock.cs", "$runtime/BreakfastOrder.cs",
        "$runtime/BreakfastFacts.cs", "$PSScriptRoot/hand_shadow.cs")
}
if ($MyInvocation.InvocationName -eq '.') { return }
if (-not $IndexPath) { throw 'Provide one single-cup NDJSON input with -IndexPath.' }
$file = Get-Item -LiteralPath $IndexPath
$report = [GooseCove.Breakfast.CupShadow]::Evaluate([IO.File]::ReadLines($file.FullName), $false)
if ($OutFile) {
    # Refuse to overwrite either a source index or a prior result.
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)
    if (-not $path.EndsWith('.shadow.jsonl')) { throw 'Output must end in .shadow.jsonl' }
    $stream = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try { $stream.Write([Text.Encoding]::UTF8.GetBytes($report + "`n")) }
    finally { $stream.Dispose() }
}
$report
