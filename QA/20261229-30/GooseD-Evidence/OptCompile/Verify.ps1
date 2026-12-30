# PowerShell 7. Reuse Opt's reference metadata without opening Opt, running its code or changing its assets.
$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$opt = Join-Path $workspace 'Opt'
$src = Join-Path $workspace 'GooseD\Assets\GooseCove\Breakfast'
$unity = 'D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Data'
$dotnet = Join-Path $unity 'NetCoreRuntime\dotnet.exe'
$csc = Join-Path $unity 'DotNetSdkRoslyn\csc.dll'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$out = (New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot $stamp)).FullName
$dag = Get-ChildItem (Join-Path $opt 'Library\Bee\artifacts\*.dag\Neuralife.EyeTracking.PlayTests.rsp') |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty DirectoryName
if (!$dag) { throw 'Missing compiler metadata in Opt' }
$version = (Get-Content (Join-Path $opt 'ProjectSettings\ProjectVersion.txt') -First 1).Split(' ')[-1]
if ($version -ne '2022.3.62f3c1') { throw 'Unexpected Unity version' }
$initial = git -C $opt rev-parse HEAD
$report = [ordered]@{
    scope = 'C# reference compatibility only. No scene import, code execution, tests, linking or runtime integration.'
    optBranch = git -C $opt branch --show-current
    optHead = $initial
    optHasLocalChanges = [bool](git -C $opt status --porcelain -uno)
    optUnityVersion = $version
    gooseHead = git -C (Join-Path $workspace 'GooseD') rev-parse HEAD
    gooseBreakfastSources = @()
    builds = @()
}
foreach ($file in Get-ChildItem -LiteralPath $src -File -Recurse | Where-Object Extension -in '.cs','.asmdef') {
    $report.gooseBreakfastSources += [ordered]@{
        file = [IO.Path]::GetRelativePath($src,$file.FullName)
        sha256 = (Get-FileHash -LiteralPath $file.FullName).Hash
    }
}

function Test-BreakfastReferences([string]$folder,[string]$suffix,[bool]$windows = $false) {
    $sourceDir = Join-Path $src $folder
    $asmdef = Get-Content "$sourceDir\*.asmdef" -Raw | ConvertFrom-Json
    $name = $asmdef.name
    $template = Join-Path $dag "Neuralife.EyeTracking$suffix.rsp"
    $dll = if ($windows) { "$name.WinSymbols.dll" } else { "$name.dll" }
    $response = @('-target:library','-nologo','-nostdlib','-deterministic','-langversion:9.0',("-out:" + $dll))
    foreach ($line in Get-Content -LiteralPath $template) {
        # Do not execute Opt's compiler commands, source generators, scripts or analyzers.
        if ($line -match '^-define:[A-Z0-9_]+$') {
            if (!$windows -or $line -notlike '-define:UNITY_EDITOR*') { $response += $line }
        } elseif ($line -match '^-r:"(.+\.dll)"$') {
            $file = $Matches[1]
            if ($file -match '/Editor/Data/(NetStandard|UnityReferenceAssemblies|Managed)/') {
                if ($folder -eq 'Runtime' -and $file -match '/UnityEditor') { continue }
                $response += $line
            } elseif ($file -like 'Library/Bee/artifacts/*/UnityEngine.UI.ref.dll' -and 'UnityEngine.UI' -in $asmdef.references) {
                $response += '-r:"../../../Opt/' + $file + '"'
            } elseif ($folder -eq 'Tests' -and $file -match '/(nunit\.framework|Unity(Editor|Engine)\.TestRunner\.ref)\.dll$') {
                $response += '-r:"../../..' + '/Opt/' + $file + '"'
            }
        }
    }
    if ($folder -ne 'Runtime') { $response += '-r:Neuralife.GooseCove.Breakfast.dll' }
    $hasUI = [bool]($response -like '*UnityEngine.UI.ref.dll*')
    if ('UnityEngine.UI' -in $asmdef.references -and !$hasUI) { throw "Missing Opt UI reference in $template" }
    foreach ($file in Get-ChildItem "$sourceDir\*.cs" -File) {
        $response += '"' + [IO.Path]::GetRelativePath($out,$file.FullName) + '"'
    }
    $response | Set-Content -LiteralPath "$dll.rsp" -Encoding utf8NoBOM
    $messages = & $dotnet exec $csc /noconfig "@$dll.rsp" 2>&1
    $status = $LASTEXITCODE
    $report.builds += [ordered]@{
        file=$dll
        referenceTemplate=(Split-Path $template -Leaf)
        explicitUnityEngineUI=$hasUI
        referenceCount=@($response | Where-Object { $_ -like '-r:*' }).Count
        exitCode=$status
        diagnostics=@($messages).Count
    }
    if ($messages) { $messages | Write-Output }
    if ($status -ne 0 -or !(Test-Path -LiteralPath $dll)) { throw "Compilation failed for $dll" }
    Write-Output "PASS $dll"
}

Push-Location -LiteralPath $out
try {
    Test-BreakfastReferences 'Runtime' ''
    Test-BreakfastReferences 'Runtime' '' $true
    Test-BreakfastReferences 'Editor' '.Editor'
    Test-BreakfastReferences 'Tests' '.PlayTests'
    if ($initial -ne (git -C $opt rev-parse HEAD)) { throw 'Opt HEAD changed during compilation. Rerun.' }
    foreach ($file in $report.gooseBreakfastSources) {
        if ($file.sha256 -ne (Get-FileHash -LiteralPath (Join-Path $src $file.file)).Hash) {
            throw 'Breakfast sources changed during compilation. Rerun.'
        }
    }
    $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath 'report.json' -Encoding utf8NoBOM
    Write-Output "Evidence: $stamp/report.json"
} finally { Pop-Location }
