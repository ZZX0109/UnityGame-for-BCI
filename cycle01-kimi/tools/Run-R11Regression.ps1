# R12-KIMI-ELENA-AUDIT - full EditMode regression (includes the R11 suites) on the
# same worktree, proving the audit did not disturb pre-existing behaviour.
# Usage: powershell -NoProfile -File cycle01-kimi/tools/Run-R11Regression.ps1 -UnityPath <Unity.exe> [-Tag <suffix>]
param(
    [string]$Tag = "r11-full",
    [string]$UnityPath = $env:UNITY_EDITOR_PATH
)

$ErrorActionPreference = "Stop"
$Project = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
if ([string]::IsNullOrWhiteSpace($UnityPath)) {
    throw "Set -UnityPath or UNITY_EDITOR_PATH to a Unity 2022.3.62f3c1 editor executable."
}
$Unity = (Resolve-Path -LiteralPath $UnityPath -ErrorAction Stop).Path
$OutDir  = Join-Path $Project "cycle01-kimi\TestResults"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$Xml = Join-Path $OutDir "ControlAudit-$Tag.xml"
$Log = Join-Path $OutDir "ControlAudit-$Tag.log"

$arguments = @(
    "-batchmode",
    "-force-d3d11",
    "-projectPath", "`"$Project`"",
    "-runTests",
    "-testPlatform", "EditMode",
    "-assemblyNames", "Neuralife.VirtualHand.Tests",
    "-testResults", "`"$Xml`"",
    "-logFile", "`"$Log`""
)

Write-Host "[Run-R11Regression] Unity: $Unity"
Write-Host "[Run-R11Regression] Project: $Project"
Write-Host "[Run-R11Regression] Results: $Xml"
$started = Get-Date
$process = Start-Process -FilePath $Unity -ArgumentList ($arguments -join " ") -WorkingDirectory $Project -PassThru -Wait
$exitCode = $process.ExitCode
$finished = Get-Date

$manifest = [ordered]@{
    audit        = "R12-KIMI-ELENA-AUDIT-R11-REGRESSION"
    unity        = $Unity
    projectPath  = $Project
    arguments    = $arguments
    xml          = $Xml
    log          = $Log
    exitCode     = $exitCode
    startedLocal  = $started.ToString("yyyy-MM-ddTHH:mm:ssK")
    finishedLocal = $finished.ToString("yyyy-MM-ddTHH:mm:ssK")
}
$manifestPath = Join-Path $OutDir "ControlAudit-$Tag.run.json"
$manifest | ConvertTo-Json | Set-Content -Path $manifestPath -Encoding UTF8
Write-Host "[Run-R11Regression] ExitCode=$exitCode manifest=$manifestPath"
exit $exitCode
