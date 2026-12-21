param(
    [Parameter(Mandatory=$true)][string]$Project,
    [Parameter(Mandatory=$true)][ValidateSet('Create','Install','Test')][string]$Phase,
    [string]$Unity='D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe',
    [string]$Tag='run'
)
$ErrorActionPreference='Stop'
$Root=(Resolve-Path "$PSScriptRoot/..").Path
$Project=[IO.Path]::GetFullPath($Project)
$Receipt=Join-Path $Root 'Evidence'
$Log=Join-Path $Receipt "$Tag-$Phase.log"
if (Test-Path -LiteralPath $Log) { throw 'Use a new log tag' }
$Options=@('-batchmode','-nographics','-logFile',('"' + $Log + '"'))
if ($Phase -eq 'Create') {
    if (Test-Path -LiteralPath $Project) { throw 'Choose a new unused directory' }
    $Options+=@('-quit','-createProject',('"' + $Project + '"'))
} else {
    $Options+=@('-projectPath',('"' + $Project + '"'))
    $EditorDir=Join-Path $Project 'Assets/Editor'
    if ($Phase -eq 'Install') {
        $Assets=Join-Path $Project 'Assets'
        if (!(Test-Path $Assets) -or (Get-ChildItem -Force -LiteralPath $Assets)) { throw 'Expected an empty project' }
        $Manifest=Join-Path $Project 'Packages/manifest.json'
        $Tar=(Resolve-Path -LiteralPath "$Root/Dist/com.neuralife.sdk-1.0.0.tgz").Path
        $Data=Get-Content -Raw -LiteralPath $Manifest|ConvertFrom-Json
        $Data.dependencies | Add-Member -NotePropertyName 'com.neuralife.sdk' -NotePropertyValue ('file:'+$Tar.Replace('\','/'))
        [IO.File]::WriteAllText($Manifest,($Data|ConvertTo-Json -Depth 10))
        New-Item -ItemType Directory -Path $EditorDir|Out-Null
        Copy-Item -LiteralPath "$PSScriptRoot/InstallProbe.cs" -Destination $EditorDir
        $Options+=@('-executeMethod','InstallProbe.Run','-quit')
    } else {
        if (!(Test-Path -LiteralPath "$Project/installed.txt")) {throw 'Install the tarball first'}
        Copy-Item -LiteralPath "$PSScriptRoot/SceneProbe.cs","$Root/Tests/SdkChecks.cs" -Destination $EditorDir
        if (Test-Path -LiteralPath "$Project/exchange.txt") {throw 'Use a fresh project'}
        $Options+=@('-executeMethod','SceneProbe.Run')
    }
}
$Process=Start-Process -FilePath $Unity -ArgumentList $Options -WorkingDirectory $Root -WindowStyle Hidden -PassThru
if ($Phase -eq 'Test') {
    $deadline=[DateTime]::UtcNow.AddSeconds(240)
    while (!$Process.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath "$Project/exchange.txt") {
            $folder=[IO.File]::ReadAllText("$Project/exchange.txt")
            if ($folder) {
                $reply=python -X utf8 "$Root/Examples/replay.py" $folder
                if ($LASTEXITCODE -ne 0) {throw 'Python received no valid reply'}
                [IO.File]::WriteAllText("$Receipt/$Tag-python.json",($reply -join [Environment]::NewLine))
                break
            }
        }
        Start-Sleep -Milliseconds 100
    }
}
if (!$Process.WaitForExit(300000)) {throw "Unity timeout. Inspect $Log"}
if ($Process.ExitCode -ne 0) {
    Get-Content -LiteralPath $Log -Tail 12
    throw "Unity exit $($Process.ExitCode)"
}
if ($Phase -eq 'Install') {
    Get-Content "$Project/installed.txt"
    Copy-Item "$Project/installed.txt" -Destination "$Receipt/$Tag-install.txt"
    $Hash=(Get-FileHash -LiteralPath $Tar -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$Receipt/$Tag.sha256","$Hash  Dist/com.neuralife.sdk-1.0.0.tgz" + [Environment]::NewLine)
    $Hash
}
if ($Phase -eq 'Test') {
    Get-Content "$Project/scene.txt"
    Copy-Item "$Project/scene.txt" -Destination "$Receipt/$Tag-scene.txt"
}
"PASS $Phase"
