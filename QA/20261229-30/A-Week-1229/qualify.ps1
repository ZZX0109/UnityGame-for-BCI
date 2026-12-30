param([Parameter(Mandatory=$true)][string]$Build)
$ErrorActionPreference="Stop"
if($Build -notmatch '^[a-zA-Z0-9-]+$'){throw 'bad build name'}
$out=Join-Path $PSScriptRoot $Build
if((Get-Content "$out/exit.txt") -ne '0'){throw 'build incomplete'}
$book=Join-Path $out 'recordings.csv'
if(Test-Path $book){throw 'preserve previous run'}
'take,route,start,end,code'|Set-Content $book -Encoding utf8
foreach ($s in @('Cut cut','L01 L','L02 L','L03 L','Restart retry','Single B','Box K')) {
 $take,$route=$s -split ' '
 $start=(Get-Date).ToString('s')
 powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot/film.ps1" $Build $take $route
 $code=$LASTEXITCODE
 $end=(Get-Date).ToString('s')
 "$take,$route,$start,$end,$code"|Add-Content $book -Encoding utf8
 if(Get-CimInstance Win32_Process -Filter "name='Neuralife.exe'" |Where-Object {$_.ExecutablePath -eq "$out\Windows\Neuralife.exe"}){throw 'player busy'}
}
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot/smoke.ps1" $Build
if($LASTEXITCODE){throw 'smoke failed'}
python -B -X utf8 "$PSScriptRoot/Entry/check_entry.py" $out --out "$out/entry.json"
if($LASTEXITCODE){throw 'entry failed'}
Get-Content $book
if(Import-Csv $book|Where-Object {$_.code -ne 0}){exit 2}
