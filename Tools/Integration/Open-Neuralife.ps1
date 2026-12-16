[CmdletBinding()]
param(
    [string]$Module,
    [string]$Scene,
    [switch]$Editor,
    [switch]$Smoke,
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
if ($manifest.scope -eq 'candidate') {
    foreach ($item in $items) {
        $folder = Split-Path -Parent (Join-Path $PSScriptRoot $item.exe)
        $base = [IO.Path]::GetFileNameWithoutExtension($item.exe)
        foreach ($part in @("$base.exe","UnityPlayer.dll",($base + "_Data/globalgamemanagers"))) {
            if (!(Test-Path -LiteralPath (Join-Path $folder $part))) {
                $item.status = "不可用，缺少 $part"
                break
            }
        }
    }
}
if (!$Module -and $manifest.scope -eq 'candidate') {
    Write-Host 'NEURALIFE   |   演示工作台' -ForegroundColor Cyan
    $groups = @($items | Group-Object product)
    for ($i=0; $i -lt $groups.Count; ++$i) {
        Write-Host ("[{0}] {1}   {2}" -f ($i+1), $groups[$i].Name, ($groups[$i].Group.status -join ' / '))
    }
    $number = [int](Read-Host '输入产品编号')
    if ($number -lt 1 -or $number -gt $groups.Count) {throw '产品编号无效'}
    $items = @($groups[$number-1].Group)
    $interactive = $true
    if ($items.Count -eq 1) { $Module = $items[0].id }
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
if ($manifest.scope -eq 'candidate' -and $entry.status -like '不可用*') {throw $entry.status}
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
    if ($manifest.scope -eq 'candidate') {
        $asset = $entry.scenePaths.$sceneName
        if (!$asset) { throw '此选项只在独立程序中提供。' }
        $project = Resolve-NeuralifePath (Join-Path (Join-Path $HOME '.codex/worktrees') $entry.project)
    } else { $project = Resolve-NeuralifePath $entry.project }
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
    if ($entry.id -eq 'tracking' -and $sceneName -in @('Cup','Training')) {
        $arguments += @(('-nl'+$sceneName),'-nlScene','BareHandContactCheck')
    } elseif ($entry.id -eq 'wheelchair' -and $sceneName -eq 'WheelchairReplay') {
        $trial=Resolve-NeuralifePath (Join-Path $working 'Trial')
        foreach ($part in @('session.json','timeline.csv','drive.csv','events.csv','table.ndjson')) {
            $null=Resolve-NeuralifePath (Join-Path $trial $part)
        }
        $arguments += @('--wheelchair-replay',('"'+$trial+'"'))
    } elseif ($entry.playerSelector) { $arguments += @('-nlScene',$sceneName) }
}
if ($Smoke) {
    if ($Editor -or $entry.id -ne 'desktop') { throw '自动退出检查仅用于桌面虚拟手独立程序。' }
    $log=Join-Path $PSScriptRoot ("Evidence/desktop/" + $sceneName + ".launch.log")
    $arguments+=@('-nlSmoke','-logFile',('"'+$log+'"'))
}
if ($DryRun) {
    Write-Output ("OK {0} {1} {2} {3}" -f $Module,$sceneName,$program,($arguments -join " "))
    return
}
if ($Smoke) {
    $test=Start-Process -FilePath $program -WorkingDirectory $working -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (!$test.WaitForExit(60000)) { throw '启动检查超时，请核对进程和日志。' }
    if ($test.ExitCode -ne 0) { throw "启动失败 $log" }
    return
}
Start-Process -FilePath $program -WorkingDirectory $working -ArgumentList $arguments -WindowStyle Normal
