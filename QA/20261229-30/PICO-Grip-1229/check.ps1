param([string]$id,[string]$mode='PlayMode',[string]$filter='')
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path (Split-Path $PSScriptRoot) A-Sim-1229)).Path
if($id -notmatch '^[a-zA-Z0-9-]+$' -or (git -C $root branch --show-current) -ne 'qa/neuralife-a-isolated-1229'){throw 'Check id/branch'}
if ((Test-Path "$root/Temp/UnityLockfile") -or (Get-CimInstance Win32_Process -Filter "name='Unity.exe'"|Where-Object {$_.CommandLine.Replace('/','\').Contains($root)})){throw 'isolated editor busy'}
# Each project has its own Library. Never open a second editor for this tree.
Get-CimInstance Win32_Process -Filter "name='Unity.exe'" | Select-Object ProcessId,CreationDate | Out-String | Write-Verbose
$out=Join-Path $PSScriptRoot $id
New-Item -ItemType Directory -Path $out -ErrorAction Stop|Out-Null
Set-Location $root
$env:NEURALIFE_BUILD_SHA=git rev-parse HEAD
$env:G2_SHA=$env:NEURALIFE_BUILD_SHA
$env:NEURALIFE_SOURCE_REVISION=$env:NEURALIFE_BUILD_SHA
$env:NEURALIFE_BUILD_SHA|Set-Content "$out/base.txt" -Encoding utf8
git status --short --branch|Set-Content "$out/status.txt" -Encoding utf8
git diff HEAD --output="$out/tracked.patch" -- Assets/VirtualHand Assets/GooseCove Assets/Neuralife Packages Tools
git diff HEAD --output="$out/generated.patch" -- Assets/XR/Settings ProjectSettings
git diff --name-only HEAD -- Assets/VirtualHand Assets/GooseCove Assets/Neuralife Packages Tools | Set-Content "$out/products.txt" -Encoding utf8
$env:NL_ARM_EVIDENCE="$out/arm"
$env:NL_ARM_TRIALS="$out/armTrials"
$env:NEURALIFE_RAIL_DIR="$out/rail"
$env:NL_R3_SURVEY="$out/survey"
$env:NL_R3_TRACE="$out/trace"
$env:NL_HAND_OUTPUT="$out/hands"
$env:NEURALIFE_CHAIR_REPORT="$out/chair"
$env:NL_RUN="$out/sync"
$env:NEURALIFE_DAILY_OUTPUT="$out/daily"
$env:NEURALIFE_PICO_GRIP_TRACE="$out/windows"
if ($id -like 'pairs10*') {
 $env:NEURALIFE_GRIP_PAIRED='1'
 $env:NEURALIFE_GRIP_TRIALS='10'
}
if ($id -like 'release10*' -or $id -like 'openAB*') {$env:NEURALIFE_GRIP_COMPARE_OPEN='1'}
if ($id -like 'release10*') {$env:NEURALIFE_GRIP_TRIALS='10'}
if ($id -like 'visual*') {$env:NEURALIFE_GRIP_IMAGES='1'}
$env:NEURALIFE_FINE_PINCH_EVIDENCE_DIR="$out/pinch"
$env:NEURALIFE_CONTACT_REPLAY='D:/NeuralifeQA/UnifiedEvidence-1228/synthetic-pinch.jsonl'
$env:NEURALIFE_LONG_CONTACT_REPLAY='D:/NeuralifeQA/UnifiedEvidence-1228/edit9-contact.csv.jsonl'
$env:NEURALIFE_CONTACT_ASSERT_CLEAR='1'
$env:NEURALIFE_CONTACT_REPORT="$out/contact.csv"
if ($filter -match 'ExchangeReplayChecks'){
 $env:NEURALIFE_EXCHANGE_REPLAY=(Resolve-Path "$PSScriptRoot/Synthetic").Path
}
if ($mode -eq 'PlayMode' -and !$filter -or $filter -like '*MatchedVirtualBench*' -or $filter -like '*R2ClipInterop*'){
 $env:NEURALIFE_R2_INPUTS=(Resolve-Path (Join-Path (Split-Path $PSScriptRoot) 'R2-evidence/EEG/R2Inputs')).Path
 $env:NEURALIFE_R2_SCREEN="$out/bench"
 New-Item -ItemType Directory -Path $env:NEURALIFE_R2_SCREEN|Out-Null
 $env:NL_REQUIRE_EEG='1'
 Get-ChildItem $env:NEURALIFE_R2_INPUTS -Filter '*.csv' -Recurse | ForEach-Object {
  $hash=[System.Security.Cryptography.SHA256]::Create()
  $stream=[System.IO.File]::OpenRead($_.FullName)
  try { [PSCustomObject]@{Algorithm='SHA256';Hash=[BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','');Path=$_.FullName} }
  finally { $stream.Dispose(); $hash.Dispose() }
 } |Export-Csv "$out/inputs.csv" -NoTypeInformation
}
Get-ChildItem Env: |Where-Object {$_.Name -match '^(NL_|NEURALIFE_|G2_SHA)' -and $_.Name -notmatch 'TOKEN|KEY|SECRET|PASS'}|Sort-Object Name|Select-Object Name,Value|Export-Csv "$out/environment.csv" -NoTypeInformation -Encoding UTF8
New-Item -ItemType Directory -Path $env:NEURALIFE_DAILY_OUTPUT|Out-Null
New-Item -ItemType Directory -Path $env:NL_R3_TRACE|Out-Null
$editor='D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe'
$arg=@('-batchmode','-projectPath',('"'+$root+'"'),'-buildTarget','Win64','-logFile',('"'+$out+'/unity.log"'))
if($mode -in 'CheckScenes','Windows'){
 $arg+=@('-executeMethod',('UnifiedBuild.'+$mode),'-quit')
 if($mode -eq 'Windows'){
  $env:NEURALIFE_UNIFIED_EXE="$out/Windows/Neuralife.exe"
  New-Item -ItemType Directory "$out/Windows"|Out-Null
 }
}elseif($mode -in 'EditMode','PlayMode'){
 $arg+=@('-runTests','-testPlatform',$mode,'-testResults',('"'+$out+'/tests.xml"'))
 if($filter){$arg+=@('-testFilter',('"'+$filter+'"'))}
}else{throw 'mode'}
$arg|Set-Content "$out/args.txt"
$p=Start-Process -FilePath $editor -ArgumentList $arg -WindowStyle Hidden -PassThru
$p.WaitForExit()
$p.ExitCode|Set-Content "$out/exit.txt"
if($mode -in 'EditMode','PlayMode'){
 if(!(Test-Path "$out/tests.xml")){ Get-Content "$out/unity.log" -Tail 10;throw 'No XML' }
 [xml]$x=Get-Content -Encoding utf8 "$out/tests.xml" -Raw
 $x.'test-run'|Select-Object total,passed,failed,skipped,duration|Format-List
 $x.SelectNodes('//test-case[@result="Failed"]') |Select-Object -First 12|ForEach-Object { $_.name; $_.failure.message.InnerText|Select-Object -First 1}
 if([int]$x.'test-run'.total -lt 1){ throw 'No test ran'}
}
git status --short --branch|Set-Content "$out/after.txt" -Encoding utf8
exit $p.ExitCode
