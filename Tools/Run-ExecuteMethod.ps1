# R20: run a Unity editor static method in batchmode (scene builder / compile check).
param(
    [Parameter(Mandatory = $true)][string]$Method,
    [string]$Tag = "execute"
)
$ErrorActionPreference = "Stop"
$Project = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$Unity   = "D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe"
$OutDir  = Join-Path $Project "evidence\R20\test-results"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$Log = Join-Path $OutDir "$Tag.log"
$arguments = @(
    "-batchmode", "-force-d3d11",
    "-projectPath", "`"$Project`"",
    "-executeMethod", $Method,
    "-quit",
    "-logFile", "`"$Log`""
)
Write-Host "[R20] execute $Method log=$Log"
$process = Start-Process -FilePath $Unity -ArgumentList ($arguments -join " ") -WorkingDirectory $Project -PassThru -Wait
Write-Host "[R20] ExitCode=$($process.ExitCode)"
exit $process.ExitCode
