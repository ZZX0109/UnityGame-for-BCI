# R20 integration: re-runnable Unity test invocation.
param(
    [string]$Platform = "EditMode",
    [string]$Assembly = "Neuralife.VirtualHand.Tests",
    [string]$Filter = "",
    [string]$Tag = "run"
)
$ErrorActionPreference = "Stop"
$Project = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$Unity   = "D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe"
$OutDir  = Join-Path $Project "evidence\R20\test-results"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$Xml = Join-Path $OutDir "$Tag.xml"
$Log = Join-Path $OutDir "$Tag.log"
$arguments = @(
    "-batchmode", "-force-d3d11",
    "-projectPath", "`"$Project`"",
    "-runTests", "-testPlatform", $Platform,
    "-assemblyNames", $Assembly
)
if ($Filter -ne "") { $arguments += @("-testFilter", "`"$Filter`"") }
$arguments += @("-testResults", "`"$Xml`"", "-logFile", "`"$Log`"")
Write-Host "[R20] $Platform $Assembly filter=$Filter -> $Xml"
$started = Get-Date
$process = Start-Process -FilePath $Unity -ArgumentList ($arguments -join " ") -WorkingDirectory $Project -PassThru -Wait
$exitCode = $process.ExitCode
$manifest = [ordered]@{
    tag = $Tag; platform = $Platform; assembly = $Assembly; filter = $Filter
    xml = $Xml; log = $Log; exitCode = $exitCode
    startedLocal = $started.ToString("yyyy-MM-ddTHH:mm:ssK")
    finishedLocal = (Get-Date).ToString("yyyy-MM-ddTHH:mm:ssK")
}
$manifest | ConvertTo-Json | Set-Content -Path (Join-Path $OutDir "$Tag.run.json") -Encoding UTF8
Write-Host "[R20] ExitCode=$exitCode"
exit $exitCode
