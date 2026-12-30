$ErrorActionPreference='Stop'
$folder=Split-Path $PSScriptRoot
$project=(Resolve-Path (Join-Path (Split-Path $folder) 'A-Sim-1229')).Path
$sha='df67beeeb68dedf63f0adcae677686088d35defc'
$Run='Candidate8'
$preceding='band8Pair'
$lock=[IO.File]::Open((Join-Path $folder 'A-Sim-1229.serial'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
try{
  $prior=Join-Path $folder $preceding
  $last=Get-Content "$prior/exit.txt"
  if (!(Test-Path "$prior/after.txt") -or (Get-Content "$prior/base.txt") -ne $sha){throw 'No previous completion record'}
  if($preceding -eq 'band8Pair'){
    [xml]$xml=Get-Content -Raw -Encoding utf8 "$prior/tests.xml"
    $fail=@($xml.SelectNodes('//test-case[@result="Failed"]')|ForEach-Object {$_.name}|Sort-Object)
    if ((Get-Item "$prior/tracked.patch").Length -ne 0 -or $last -ne '2' -or $xml.'test-run'.total -ne '4' -or ($fail -join ',') -ne 'BandControl,BandShort'){throw 'Review changed short-window controls'}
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
  foreach($case in @("editV8Sync","edge8Prod3","edge8Prod10","guard8Prod3","guard8Prod10","visualV8","retire8Prod3")){
    $src=Join-Path $folder $case
    if((Get-Content "$src/base.txt") -ne $sha -or (Get-Content "$src/exit.txt") -ne '0' -or (Get-Item "$src/tracked.patch").Length -ne 0){throw "Review $case first"}
  }
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$folder/Pack/build.ps1" -Run Candidate8 -ExpectedSHA $sha -Version 1.0.8 -Code 9
  $code=$LASTEXITCODE
  Add-Content "$PSScriptRoot/serial.log" "$(Get-Date -Format o) completed=$Run exit=$code" -Encoding UTF8
}finally{$lock.Dispose()}
exit $code
