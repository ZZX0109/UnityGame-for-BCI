[CmdletBinding()]
param(
    [string]$Module,
    [string]$Scene,
    [switch]$Editor,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'versions.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$items = @($manifest.modules)
function Resolve-NeuralifePath([string]$Location) {
    if ([string]::IsNullOrWhiteSpace($Location)) { throw '没有可用的启动文件，请查看 START_HERE.md 中的限制。' }
    if (![IO.Path]::IsPathRooted($Location)) { $Location = Join-Path $PSScriptRoot $Location }
    if (!(Test-Path -LiteralPath $Location)) { throw "找不到 $Location" }
    return (Get-Item -LiteralPath $Location).FullName
}
if (!$Module) {
    Write-Host 'Neuralife 本地版本' -ForegroundColor Cyan
    for ($i=0; $i -lt $items.Count; ++$i) {
        Write-Host ("[{0}] {1}   {2}" -f ($i+1),$items[$i].name,$items[$i].status)
    }
    $number = [int](Read-Host '输入模块编号')
    if ($number -lt 1 -or $number -gt $items.Count) { throw '模块编号无效' }
    $Module = $items[$number-1].id
    $interactive = $true
}
$entry = $items | Where-Object { $_.id -eq $Module }
if (!$entry) { throw ('可选模块为 ' + ($items.id -join ', ')) }
Write-Host $entry.how
Write-Host $entry.tests
Write-Host $entry.limits -ForegroundColor Yellow
$options = @($entry.scenes)
if (!$Scene -and $interactive -and $options.Count -gt 1) {
    for ($i=0; $i -lt $options.Count; ++$i) {
        Write-Host ("[{0}] {1}" -f ($i+1),[IO.Path]::GetFileNameWithoutExtension($options[$i]))
    }
    $number = Read-Host '选择场景编号，回车使用默认场景'
    if ($number) {
        if ([int]$number -lt 1 -or [int]$number -gt $options.Count) { throw '场景编号无效' }
        $Scene = [IO.Path]::GetFileNameWithoutExtension($options[[int]$number-1])
    }
}
$asset = $entry.scene
if ($Scene) {
    $asset = $options | Where-Object { [IO.Path]::GetFileNameWithoutExtension($_) -eq $Scene }
    if (!$asset) { throw ('本模块可选场景为 ' + ($options -join ', ')) }
}
$sceneName = [IO.Path]::GetFileNameWithoutExtension($asset)
if (!$entry.exe -or $entry.exe -notlike '*.exe' -or ($asset -ne $entry.scene -and !$entry.playerSelector)) { $Editor = $true }
if ($Editor) {
    $project = Resolve-NeuralifePath $entry.project
    $file = Resolve-NeuralifePath (Join-Path $project $asset)
    $program = Resolve-NeuralifePath $entry.editor
    $working = $project
    $arguments = @('-buildTarget','Win64','-projectPath',('"' + $project + '"'),'-openfile',('"' + $file + '"'))
    if (!$DryRun -and (Test-Path -LiteralPath (Join-Path $project 'Temp/UnityLockfile'))) {
        throw '该工程已有 Unity 锁。请在已打开的编辑器中打开 ' + $file
    }
} else {
    $program = Resolve-NeuralifePath $entry.exe
    $working = Split-Path -Parent $program
    $null = Resolve-NeuralifePath (Join-Path $working ([IO.Path]::GetFileNameWithoutExtension($program) + '_Data'))
    $null = Resolve-NeuralifePath (Join-Path $working 'UnityPlayer.dll')
    $arguments = @('-screen-fullscreen','0','-screen-width','1440','-screen-height','900')
    if ($entry.playerSelector) { $arguments += @('-nlScene',$sceneName) }
}
if ($DryRun) {
    Write-Output ("OK {0} {1} {2}" -f $Module,$sceneName,$program)
    return
}
Start-Process -FilePath $program -WorkingDirectory $working -ArgumentList $arguments -WindowStyle Normal
