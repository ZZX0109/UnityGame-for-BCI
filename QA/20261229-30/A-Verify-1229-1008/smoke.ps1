param([Parameter(Mandatory=$true)][string]$Build)
$ErrorActionPreference="Stop"
if($Build -notmatch '^[a-zA-Z0-9-]+$'){throw "bad build"}
$out=Join-Path $PSScriptRoot $Build
$player=Join-Path $out "Windows/Neuralife.exe"
$smoke=Join-Path $out "smoke"
if(!(Test-Path -LiteralPath $player) -or (Test-Path -LiteralPath $smoke) -or ((Get-Content "$out/exit.txt") -ne "0")){throw "missing or tested"}
if((Get-CimInstance Win32_Process -Filter "name='Neuralife.exe'"|Where-Object {$_.ExecutablePath -eq $player})){throw 'player in use'}
$p=Start-Process $player -WorkingDirectory "$out/Windows" -ArgumentList @('-screen-fullscreen','0','-screen-width','1440','-screen-height','900','-logFile',('"'+$out+'/smoke.log"'),'-neuralifeSmoke',('"'+$smoke+'"')) -WindowStyle Hidden -PassThru
$p.WaitForExit()
$p.ExitCode|Set-Content "$out/smoke-exit.txt"
Select-String -Path "$out/smoke.log" -Pattern '\[Unified\] (smoke|Windows|confirmed|reopened)|\[Dual\] checked|Exception:|Error:' |Select-Object -Last 27
if(!(Test-Path $smoke) -or !(Select-String -Path "$out/smoke.log" -Pattern '\[Unified\] smoke scenes=\d+ errors=0')){throw 'missing clean summary'}
exit $p.ExitCode
