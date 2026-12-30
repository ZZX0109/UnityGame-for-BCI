param(
    [Parameter(Mandatory=$true)]
    [ValidateSet("editSecondary","box14a","box14b","box15","sides12","adlFinal4","sliceRest","cutConfirm","tallPair","station4")]
    [string]$Source
)
$ErrorActionPreference='Stop'
$sample=Join-Path $PSScriptRoot $Source
$old=Get-Content -LiteralPath (Join-Path $sample 'args.txt')
$modeAt=[array]::IndexOf($old,'-testPlatform')
$filterAt=[array]::IndexOf($old,'-testFilter')
if($modeAt -lt 0 -or $filterAt -lt 0){throw 'No targeted native filter in this batch'}
$mode=$old[$modeAt+1]
$names=$old[$filterAt+1].Trim('"')
if($mode -notin @('EditMode','PlayMode') -or $names -notmatch '^[a-zA-Z0-9_.;]+$'){throw 'Invalid native filter'}
$next=$Source+'-'+[guid]::NewGuid().ToString('N')
$dest=Join-Path $PSScriptRoot $next
Write-Output $dest
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'verify.ps1') $next $mode $names
$native=$LASTEXITCODE
if(!(Test-Path -LiteralPath (Join-Path $dest 'tests.xml'))){throw 'XML missing'}
python -B -X utf8 (Join-Path $PSScriptRoot 'Compare/native.py') $next
if($LASTEXITCODE){throw 'Console inspection failed'}
python -B -X utf8 (Join-Path $PSScriptRoot 'Compare/compare.py') $sample $dest $next
if($LASTEXITCODE){throw 'Case comparison failed'}
[xml]$before=Get-Content -Raw -Encoding UTF8 (Join-Path $sample 'tests.xml')
[xml]$after=Get-Content -Raw -Encoding UTF8 (Join-Path $dest 'tests.xml')
$runNames=@($after.SelectNodes('//test-case')|ForEach-Object {$_.fullname})
$oldNames=@($before.SelectNodes('//test-case')|ForEach-Object {$_.fullname})
if($oldNames.Count -ne $runNames.Count -or (Compare-Object $oldNames $runNames)){throw 'Different selected fixtures'}
if($Source -in @('box14a','box14b','box15','sides12')){
    $audit=Join-Path (Split-Path $PSScriptRoot) 'Opt/Tools/Integration/verify_exchange.py'
    python -B -X utf8 $audit (Join-Path $dest 'pinch') | Set-Content -Encoding UTF8 (Join-Path $dest 'index-audit.json')
    if($LASTEXITCODE){throw 'Ownership or contact verification failed'}
}
if($Source -eq 'adlFinal4'){
    python -B -X utf8 (Join-Path $PSScriptRoot 'Compare/adl_steps.py') $next
    if($LASTEXITCODE){throw 'No step evidence'}
}
exit $native
