param([Parameter(Mandatory=$true)][string]$Tag,[string]$Platform='EditMode',[string]$Assembly='Neuralife.VirtualHand.Tests;Neuralife.EyeTracking.EditTests',[string]$Filter='', [string]$Project=(Resolve-Path "$PSScriptRoot/..").Path,[string]$Editor='D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe',[string]$Method='', [string]$Target='')
$ErrorActionPreference='Stop'
$dir=Join-Path $Project 'evidence/HOI/tests'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$stem=Join-Path $dir $Tag
if((Test-Path "$stem.log") -or (Test-Path "$stem.xml")){throw 'Please choose an unused run tag'}
$opts=@('-batchmode','-force-d3d11','-projectPath',('"' + $Project + '"'),'-logFile',('"' + $stem + '.log"'))
if($Target){$opts+=@('-buildTarget',$Target)}
if($Method){$opts+=@('-quit','-executeMethod',$Method)}else{
$opts+=@('-runTests','-testPlatform',$Platform,'-assemblyNames',('"' + $Assembly + '"'),'-testResults',('"' + $stem + '.xml"'))
if($Filter){$opts+=@('-testFilter',('"' + $Filter + '"'))}}
if($Target -eq 'Android'){
    $localTemp=Join-Path $Project 'Library/HOI-android-tmp'
    New-Item -ItemType Directory -Force -Path $localTemp | Out-Null
    $env:TMP=$localTemp
    $env:TEMP=$localTemp
}
$hash=git -C $Project rev-parse HEAD
$begin=[datetime]::UtcNow
$p=Start-Process -FilePath $Editor -ArgumentList $opts -WindowStyle Hidden -PassThru -WorkingDirectory $Project
$hungAfterXml=$false
while(-not $p.WaitForExit(10000)){
    if((Test-Path "$stem.xml") -and ((Get-Date)-(Get-Item "$stem.log").LastWriteTime).TotalSeconds -gt 45 -and ((Get-Content "$stem.log" -Tail 12) -match "LicenseClient-Ait channel disconnected successfully")){
        [xml]$completed=Get-Content "$stem.xml" -Raw
        if ($completed.'test-run'.result){
            $hungAfterXml=$true
            $p.Kill()
            $p.WaitForExit()
        }
    }
}
for($retry=0;$retry -lt 10;$retry++){
    try {$logHash=(Get-FileHash "$stem.log" -ErrorAction Stop).Hash; break}
    catch {Start-Sleep -Milliseconds 500}
}
$r=[ordered]@{tag=$Tag;shutdownTimeout=$hungAfterXml;platform=$Platform;assembly=$Assembly;filter=$Filter;method=$Method;target=$Target;head=$hash;started=$begin.ToString("o");exitCode=$p.ExitCode;logSha256=$logHash}
if(Test-Path "$stem.xml"){
[xml]$doc=Get-Content -Raw -Encoding UTF8 "$stem.xml"
$t=$doc.'test-run'
foreach($field in 'total','passed','failed','skipped','inconclusive','result'){$r[$field]=$t.GetAttribute($field)}
$r['exceptions']=@($doc.SelectNodes("//test-case[@result!='Passed']")|ForEach-Object { $_.fullname+' '+$_.result+' '+$_.SelectSingleNode('failure/message|reason/message').InnerText })
}
$r|ConvertTo-Json -Depth 4|Set-Content "$stem.json" -Encoding UTF8
[pscustomobject]$r | Select-Object -Property * -ExcludeProperty exceptions | ConvertTo-Json -Compress
if(!$Method -and (!$t -or [int]$t.total -eq 0 -or [int]$t.failed -gt 0)){exit 2}
exit $p.ExitCode
