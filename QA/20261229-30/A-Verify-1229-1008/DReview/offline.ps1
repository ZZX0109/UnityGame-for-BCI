$ErrorActionPreference='Stop'
$dir=Join-Path $PSScriptRoot 'offline'
New-Item -ItemType Directory -Path $dir | Out-Null
Set-Location $dir
$env:TEMP=$dir
$env:TMP=$dir
$env:DOTNET_CLI_HOME=$dir
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$src=Join-Path $PSScriptRoot 'candidate/Tools/GooseCove/tests/check-desktop.ps1'
$check=Get-Content $src -Raw
$check=$check.Replace('$PSScriptRoot', '$base').Replace('$root\Assets\VirtualHand\Scripts\Runtime\Interaction', '$opt\Assets\VirtualHand\Scripts\Runtime\Interaction')
$base=Split-Path $src
$opt=(Resolve-Path "$PSScriptRoot\..\..\Opt").Path
$assay=[scriptblock]::Create($check)
& $assay -Part all -TraceDir "$dir\trace" | Out-File -LiteralPath "$dir\offline.log" -Encoding utf8
Get-Content "$dir\offline.log" | Select-Object -First 3 -Last 3
