param([Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9-]+$')][string]$Run,
  [Parameter(Mandatory=$true)][ValidatePattern('^[0-9a-f]{40}$')][string]$sha,
  [Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9.;_]+$')][string]$filter,
  [ValidateSet("EditMode","PlayMode")][string]$mode="PlayMode",
  [ValidateSet("3","10")][string]$count="3",
  [switch]$opening,[switch]$images,[switch]$firm)
$ErrorActionPreference='Stop'
$folder=Split-Path $PSScriptRoot
$project=(Resolve-Path (Join-Path (Split-Path $folder) 'A-Sim-1229')).Path
$lock=[IO.File]::Open((Join-Path $folder 'A-Sim-1229.serial'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
try{
  for($i=0;$i -lt 2;$i++){
    if((git -C $project rev-parse HEAD) -ne $sha -or (git -C $project branch --show-current) -ne 'qa/neuralife-a-isolated-1229'){throw 'Wrong source revision'}
    $unity=@(Get-CimInstance Win32_Process -Filter "name='Unity.exe'")
    $same=@($unity | Where-Object { !$_.CommandLine -or $_.CommandLine -match 'A-Sim-1229' })
    $busy=Test-Path "$project/Temp/UnityLockfile"
    $row="$(Get-Date -Format o) requested=$Run sha=$sha unity=$($unity.Count) matching=$($same.Count) lock=$busy"
    Write-Output $row
    Add-Content "$PSScriptRoot/serial.log" $row -Encoding UTF8
    if ($same.Count -ne 0 -or $busy){throw 'Editor busy or project ownership uncertain'}
    if (!$i){Start-Sleep -Seconds 3}
  }
  if(Test-Path (Join-Path $folder $Run)){throw 'Never reuse a run'}
  if(git -C $project diff HEAD --name-only -- Assets/VirtualHand Packages){throw 'Uncommitted code'}
  if($env:NEURALIFE_GRIP_PAIRED -or $env:NEURALIFE_GRIP_COMPARE_OPEN -or $env:NEURALIFE_GRIP_COMPARE_FIRM -or ($firm -and $opening)){throw 'Unexpected test mode'}
  $env:NEURALIFE_GRIP_TRIALS=$count
  if($opening){$env:NEURALIFE_GRIP_COMPARE_OPEN='1'}
  if($firm){$env:NEURALIFE_GRIP_COMPARE_FIRM="1"}
  if($images){$env:NEURALIFE_GRIP_IMAGES='1'}
  if($Run -notmatch '^wrist21[a-zA-Z0-9-]+$' -or $filter -ne 'HoiDeskPlayTests.CupInputOnlyAdl;HoiDeskPlayTests.CupInputOnlyFree'){throw 'Run only the original cup trials'}
  $env:NEURALIFE_HOI_FINGER_TRACE='1'
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$folder/check.ps1" $Run $mode $filter
  $code=$LASTEXITCODE
  Add-Content "$PSScriptRoot/serial.log" "$(Get-Date -Format o) completed=$Run exit=$code" -Encoding UTF8
}finally{$lock.Dispose()}
exit $code
