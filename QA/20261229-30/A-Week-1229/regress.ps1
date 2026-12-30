param([Parameter(Mandatory=$true)][string]$Build)
$ErrorActionPreference="Stop"
if($Build -notmatch '^Win(A[0-9]+)$'){throw 'unexpected build'}
$tag=$Matches[1]
$b=Join-Path $PSScriptRoot $Build
$tree=Join-Path (Split-Path $PSScriptRoot) 'A-Sim-1229'
$limit=(Get-Date).AddMinutes(20)
while(!(Test-Path "$b/entry.json") -and (Get-Date) -lt $limit){
 if((Test-Path "$b/smoke-exit.txt") -and (Get-Content "$b/smoke-exit.txt") -ne '0'){throw "smoke failed"}
 Start-Sleep -Seconds 5
}
if(!(Test-Path "$b/entry.json")){throw 'no smoke evidence'}
$entry=Get-Content "$b/entry.json" -Encoding UTF8 -Raw|ConvertFrom-Json
if($entry.build -ne (Get-Content "$b/base.txt") -or $entry.scenes -ne 34 -or $entry.errors -ne 0){throw 'wrong package'}
foreach($stage in @('EditMode','PlayMode')){
 $name=$stage.Substring(0,4).ToLowerInvariant()+$tag
 if((git -C $tree rev-parse HEAD) -ne $entry.build){throw 'revision changed'}
 if((git -C $tree diff --name-only HEAD -- Assets/VirtualHand Assets/GooseCove Assets/Neuralife Packages Tools)){throw 'source changed'}
 if(Get-CimInstance Win32_Process -Filter "name='Neuralife.exe'"|Where-Object {$_.ExecutablePath -eq "$b\Windows\Neuralife.exe"}){throw 'still recording'}
 powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot/verify-isolated.ps1" $name $stage
 $code=$LASTEXITCODE
 if(!(Test-Path "$PSScriptRoot/$name/tests.xml") -or $code -notin 0,2){throw "incomplete $stage"}
 python -B -X utf8 "$PSScriptRoot/Compare/native.py" $name
 if($LASTEXITCODE){throw 'invalid result'}
 python -B -X utf8 "$PSScriptRoot/report.py" $Build
 if($LASTEXITCODE){throw 'check failed'}
}
