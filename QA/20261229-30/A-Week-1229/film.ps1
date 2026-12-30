param([Parameter(Mandatory=$true)][string]$Build,[Parameter(Mandatory=$true)][string]$Take,[ValidateSet('B','K','L','retry','cut')][string]$Route='L')
$ErrorActionPreference='Stop'
if($Build -notmatch '^[a-zA-Z0-9-]+$' -or $Take -notmatch '^[a-zA-Z0-9-]+$'){throw "unsafe name"}
$dir=Join-Path $PSScriptRoot $Build
$exe=Join-Path $dir 'Windows/Neuralife.exe'
if(!(Test-Path $exe) -or (Get-Content "$dir/exit.txt") -ne '0'){throw 'not built'}
if(Get-CimInstance Win32_Process -Filter "name='Neuralife.exe'" |Where-Object {$_.ExecutablePath -eq $exe}){throw 'player busy'}
$root=Join-Path $dir $Take
New-Item -ItemType Directory -Path $root -ErrorAction Stop|Out-Null
$opts=@('-screen-fullscreen','0','-screen-width','1440','-screen-height','900','-logFile',('"'+$root+'/player.log"'))
if($Route -eq 'cut'){$opts+='--a-cut-demo'}else{$opts+=@('--e50','--e50-demo',$Route)}
$opts+=@('--a-record',('"'+$root+'/frames"'))
$opts|Set-Content "$root/args.txt" -Encoding utf8
$start=(Get-Date).ToString('s')
$proc=Start-Process -FilePath $exe -WorkingDirectory "$dir/Windows" -ArgumentList $opts -WindowStyle Hidden -PassThru
$proc.Id|Set-Content "$root/player.pid"
if(!$proc.WaitForExit(520000)){throw "capture timeout $($proc.Id)"}
$proc.ExitCode|Set-Content "$root/exit.txt"
$log=Get-Content "$root/player.log" -Encoding utf8
$log |Select-String '^\[A-Record\]|^\[E50Demo\]|Exception:|Error:'|ForEach-Object {$_.Line} | Select-Object -Last 10
if($proc.ExitCode -ne 0 -or !($log -match '^\[A-Record\] PASS')){throw 'capture not accepted'}
$ff='C:/Program Files/PsychoPy/share/ffpyplayer/ffmpeg/bin/ffmpeg.exe'
python -B -X utf8 "$PSScriptRoot/captions.py" $root $Route
if($LASTEXITCODE){throw 'missing timing'}
Set-Location -LiteralPath $root
& $ff -nostdin -hide_banner -loglevel error -n -framerate 50 -start_number 0 -i "$root/frames/%06d.jpg" -c:v libx264 -threads 6 -preset veryfast -crf 17 -vf 'scale=in_range=full:out_range=tv,ass=overlay.ass' -pix_fmt yuv420p -an -movflags +faststart "$root/$Take.mp4"
if($LASTEXITCODE){throw 'encode error'}
python -B -X utf8 "$PSScriptRoot/check_film.py" $Build $Take $Route
if($LASTEXITCODE){throw 'video validation failed'}
if($Route -ne 'cut'){
    $sha=(Get-Content "$dir/base.txt" -Raw).Trim()
    python -B -X utf8 "$PSScriptRoot/Drive/check_take.py" "$root/player.log" --expect-sha $sha --route $Route
    if($LASTEXITCODE){throw 'linked trial validation failed'}
}
exit 0
