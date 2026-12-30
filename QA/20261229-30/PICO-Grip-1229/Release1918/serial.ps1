param([Parameter(Mandatory=$true)][ValidateSet('pairs10Open5','bandOpen5','Candidate5')][string]$Run)
$ErrorActionPreference='Stop'
$folder=Split-Path $PSScriptRoot
$project=(Resolve-Path (Join-Path (Split-Path $folder) 'A-Sim-1229')).Path
$sha='314a5228f5d49800c4d45804742926dae41627b5'
$preceding=@{pairs10Open5='release10Open5';bandOpen5='pairs10Open5';Candidate5='bandOpen5'}[$Run]
$lock=[IO.File]::Open((Join-Path $folder 'A-Sim-1229.serial'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
try{
  $prior=Join-Path $folder $preceding
  $last=Get-Content "$prior/exit.txt"
  if (!(Test-Path "$prior/after.txt") -or (Get-Content "$prior/base.txt") -ne $sha){throw 'No previous completion record'}
  if($preceding -eq 'bandOpen5'){
    [xml]$xml=Get-Content -Raw -Encoding utf8 "$prior/tests.xml"
    $fail=@($xml.SelectNodes('//test-case[@result="Failed"]')|ForEach-Object {$_.name}|Sort-Object)
    if ($last -ne '2' -or $xml.'test-run'.total -ne '4' -or ($fail -join ',') -ne 'BandControl,BandShort'){throw 'Review changed short-window controls'}
  }elseif($last -ne '0'){throw 'Previous test failed'}
  for($i=0;$i -lt 2;$i++){
    if((git -C $project rev-parse HEAD) -ne $sha -or (git -C $project branch --show-current) -ne 'qa/neuralife-a-isolated-1229'){throw 'Wrong source revision'}
    $unity=@(Get-CimInstance Win32_Process -Filter "name='Unity.exe'")
    $same=@($unity | Where-Object { !$_.CommandLine -or $_.CommandLine -match 'A-Sim-1229' })
    $busy=Test-Path "$project/Temp/UnityLockfile"
    $row="$(Get-Date -Format o) requested=$Run prior=$preceding exit=$last unity=$($unity.Count) matching=$($same.Count) lock=$busy"
    Write-Output $row
    Add-Content "$PSScriptRoot/serial.log" $row -Encoding UTF8
    if ($same.Count -ne 0 -or $busy){throw 'Editor busy or project ownership uncertain'}
    if (!$i){Start-Sleep -Seconds 3}
  }
  if($Run -eq 'Candidate5'){
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$folder/Pack/build.ps1" -Run Candidate5 -ExpectedSHA $sha -Version 1.0.5 -Code 6
  }else{
    $select=if($Run -eq 'bandOpen5'){'PicoGripJourneyTests.BandControl;PicoGripJourneyTests.BandShort;PicoGripJourneyTests.BandMedium;PicoGripJourneyTests.BandLong'}else{'PicoGripJourneyTests.Check'}
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$folder/check.ps1" $Run PlayMode $select
  }
  $code=$LASTEXITCODE
  Add-Content "$PSScriptRoot/serial.log" "$(Get-Date -Format o) completed=$Run exit=$code" -Encoding UTF8
}finally{$lock.Dispose()}
exit $code
