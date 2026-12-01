# K13 compile check: fresh-worktree import + script compilation, then quit.
param(
    [string]$Tag = "compile"
)
$ErrorActionPreference = "Stop"
$Project = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$Unity   = "D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe"
$LogDir  = Join-Path $Project "K13\logs"
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$Log = Join-Path $LogDir "compile-$Tag.log"

$arguments = @(
    "-batchmode",
    "-force-d3d11",
    "-projectPath", "`"$Project`"",
    "-quit",
    "-logFile", "`"$Log`""
)
Write-Host "[CompileCheck] Project: $Project"
Write-Host "[CompileCheck] Log: $Log"
$started = Get-Date
$process = Start-Process -FilePath $Unity -ArgumentList ($arguments -join " ") -WorkingDirectory $Project -PassThru -Wait
$exitCode = $process.ExitCode
$finished = Get-Date
$manifest = [ordered]@{
    check = "K13-COMPILE"
    exitCode = $exitCode
    log = $Log
    startedLocal  = $started.ToString("yyyy-MM-ddTHH:mm:ssK")
    finishedLocal = $finished.ToString("yyyy-MM-ddTHH:mm:ssK")
}
$manifest | ConvertTo-Json | Set-Content -Path (Join-Path $LogDir "compile-$Tag.run.json") -Encoding UTF8
Write-Host "[CompileCheck] ExitCode=$exitCode"
exit $exitCode
