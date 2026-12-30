param(
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9-]{2,40}$')][string]$Run,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-f0-9]{40}$')][string]$ExpectedSHA,
    [string]$Version='',
    [int]$Code=0,
    [switch]$CheckOnly
)
$ErrorActionPreference='Stop'
$pack=$PSScriptRoot
$root=Split-Path (Split-Path $pack)
$project=(Resolve-Path -LiteralPath (Join-Path $root 'A-Sim-1229')).Path
$editor='D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe'
if(!(Test-Path -LiteralPath $editor)){throw 'Missing Unity editor'}
if(!$Version){if($Run -like 'Baseline*'){$Version='1.0.3'}else{$Version='1.0.4'}}
if(!$Code){if($Run -like 'Baseline*'){$Code=4}else{$Code=5}}
if($Code -lt 1 -or $Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$'){throw 'Invalid APK version'}
if (!$CheckOnly) {
    if ((Test-Path -LiteralPath "$project/Temp/UnityLockfile") -or (Get-CimInstance Win32_Process -Filter "name='Unity.exe'"|Where-Object {$_.CommandLine -and $_.CommandLine.Replace('/','\').Contains($project)})){throw 'A-Sim is busy'}
}
$out=Join-Path $pack $Run
if(Test-Path -LiteralPath $out){throw 'Run name already exists. Keep earlier evidence.'}
New-Item -ItemType Directory -Path $out -ErrorAction Stop|Out-Null
$apk=Join-Path $out 'Neuralife-ADL5.apk'
$log=Join-Path $out 'unity.log'
$py=Join-Path $pack 'snapshot.py'
python -B -X utf8 $py snapshot $out --sha $ExpectedSHA
if($LASTEXITCODE){throw 'Preflight failed'}
$buildArgs=@('-batchmode','-projectPath',('"'+$project+'"'),'-buildTarget','Android','-executeMethod','Neuralife.VirtualHand.Editor.DailyTaskBuilder.Build','-quit','-logFile',('"'+$log+'"'))
$buildArgs|Set-Content -LiteralPath "$out/args.txt" -Encoding utf8
[PSCustomObject]@{Revision=$ExpectedSHA;Editor=$editor;BuildTarget='Android';Output=$apk;ExpectedVersion=$Version;ExpectedCode=$Code;CheckOnly=[bool]$CheckOnly;Created=(Get-Date -Format o)}|ConvertTo-Json|Set-Content -LiteralPath "$out/request.json" -Encoding utf8
if($CheckOnly){Write-Output 'Preflight only. Unity not launched.';exit 0}
# A private temp namespace for this build's Burst response files.
$env:TEMP=(New-Item -ItemType Directory -Path (Join-Path $out "temp") -ErrorAction Stop).FullName
$env:TMP=$env:TEMP
$env:TMPDIR=$env:TEMP
[IO.Path]::GetTempFileName() | Set-Content "$out/temp-check.txt"
$env:NEURALIFE_BARE_HAND_APK_PATH=$apk
$env:NEURALIFE_BUILD_SHA=$ExpectedSHA
$env:NEURALIFE_SOURCE_REVISION=$ExpectedSHA
$env:G2_SHA=$ExpectedSHA
if ((Test-Path -LiteralPath "$project/Temp/UnityLockfile") -or (git -C $project rev-parse HEAD) -ne $ExpectedSHA){throw 'Revision or lock changed'}
$p=Start-Process -FilePath $editor -WorkingDirectory $project -ArgumentList $buildArgs -WindowStyle Hidden -PassThru
$p.Id | Set-Content -LiteralPath "$out/editor.pid" -Encoding ascii
$p.WaitForExit()
$p.ExitCode|Set-Content -LiteralPath "$out/exit.txt" -Encoding ascii
python -B -X utf8 $py archive $out
$archiveCode=$LASTEXITCODE
if($p.ExitCode -ne 0 -or !(Test-Path -LiteralPath $apk)){throw "Build failed. See $log"}
if($archiveCode){throw 'Review after.json and unity-output before accepting package'}
python -B -X utf8 $py finalize $out --version $Version --code $Code
if($LASTEXITCODE){throw 'Package could not be verified'}
Write-Output "APK verified without installation. Manifest: $out/manifest.json"
exit 0
