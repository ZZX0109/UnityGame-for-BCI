# R12-KIMI-ELENA-AUDIT - targeted EditMode run against the real Elena rigs.
# Re-runnable command preserved for the audit trail. No production assets are modified.
# Usage: powershell -NoProfile -File cycle01-kimi/tools/Run-ControlAudit.ps1 [-Tag <suffix>]
# (This host provides Windows PowerShell 5.1 as powershell.exe; pwsh is not on PATH.)
param(
    [string]$Tag = "r12"
)

$ErrorActionPreference = "Stop"
$Project = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$Unity   = "D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe"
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
    "-testFilter", "ControlChannelIndependenceTests",
    "-testResults", "`"$Xml`"",
    "-logFile", "`"$Log`""
)

Write-Host "[Run-ControlAudit] Unity: $Unity"
Write-Host "[Run-ControlAudit] Project: $Project"
Write-Host "[Run-ControlAudit] Results: $Xml"
Write-Host "[Run-ControlAudit] Log: $Log"
$started = Get-Date
$process = Start-Process -FilePath $Unity -ArgumentList ($arguments -join " ") -WorkingDirectory $Project -PassThru -Wait
$exitCode = $process.ExitCode
$finished = Get-Date

$manifest = [ordered]@{
    audit        = "R12-KIMI-ELENA-AUDIT"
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
Write-Host "[Run-ControlAudit] ExitCode=$exitCode manifest=$manifestPath"
exit $exitCode
