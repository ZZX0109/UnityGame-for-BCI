param([Parameter(Mandatory=$true)][string]$Build)
$ErrorActionPreference='Stop'
if($Build -notmatch '^[a-zA-Z0-9-]+$'){throw "bad build"}
$out=Join-Path $PSScriptRoot $Build
$target=(Resolve-Path "$out/Windows/Neuralife.exe").Path
$sha=(Get-Content -Encoding utf8 "$out/base.txt" -Raw).Trim()
if((Get-Content "$out/exit.txt") -ne '0' -or $sha.Length -ne 40){throw 'build incomplete'}
$checks=Get-Content -Raw -Encoding utf8 "$out/entry.json"|ConvertFrom-Json
if($checks.errors -ne 0 -or $checks.build -ne $sha -or $checks.scenes -ne 34){throw 'wrong smoke revision or incomplete'}
$desktop=(New-Object -ComObject WScript.Shell)
$path=Join-Path $PSScriptRoot '启动 Neuralife.lnk'
if(Test-Path $path){
 $previous=$desktop.CreateShortcut($path)
 if(!$previous.TargetPath.StartsWith($PSScriptRoot+'\')){throw 'Not our shortcut'}
 $rollback=Join-Path $out 'previous-launcher.lnk'
 if(!(Test-Path $rollback)){Copy-Item -LiteralPath $path -Destination $rollback}
}
$link=$desktop.CreateShortcut($path)
$link.TargetPath=$target
$link.WorkingDirectory=Split-Path $target
$link.Arguments='-screen-fullscreen 0 -screen-width 1440 -screen-height 900'
$link.Description="Neuralife $($sha.Substring(0,8)) | Windows 模拟 | E50 B/K/L | F1"
$link.IconLocation="$target,0"
$link.WindowStyle=1
$link.Save()
$read=$desktop.CreateShortcut($path)
if($read.TargetPath -ne $target -or $read.WorkingDirectory -ne (Split-Path $target) -or $read.Arguments -ne $link.Arguments){throw 'bad shortcut'}
[PSCustomObject]@{Build=$Build;SHA=$sha;Shortcut=$path;Target=$read.TargetPath;Folder=$read.WorkingDirectory;Arguments=$read.Arguments;Manifest=(Get-FileHash -Algorithm SHA256 "$out/Windows文件.csv").Hash}|ConvertTo-Json|Set-Content -Encoding utf8 "$out/shortcut.json"
Get-Content -Encoding utf8 "$out/shortcut.json"
