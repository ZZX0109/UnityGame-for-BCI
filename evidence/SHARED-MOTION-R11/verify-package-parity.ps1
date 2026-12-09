[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Game03ProjectPath,
    [Parameter(Mandatory = $true)][string]$Game04ProjectPath,
    [string]$ExpectedVersion = '0.5.0'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PackageName = 'com.neuralife.upper-limb-core'
$Utf8 = [System.Text.UTF8Encoding]::new($false)

function Get-PackageState {
    param([Parameter(Mandatory = $true)][string]$ProjectPath)

    $resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
    $packageRoot = Join-Path $resolvedProject ('Packages\' + $PackageName)
    $packageFile = Join-Path $packageRoot 'package.json'
    $projectManifestPath = Join-Path $resolvedProject 'Packages\manifest.json'
    $lockPath = Join-Path $resolvedProject 'Packages\packages-lock.json'

    foreach ($required in @($packageFile, $projectManifestPath, $lockPath)) {
        if (!(Test-Path -LiteralPath $required)) {
            throw "Required package-management file is missing: $required"
        }
    }

    $package = Get-Content -LiteralPath $packageFile -Raw | ConvertFrom-Json
    $manifest = Get-Content -LiteralPath $projectManifestPath -Raw | ConvertFrom-Json
    $lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json

    if ($package.name -ne $PackageName) {
        throw "Unexpected package name in $packageFile"
    }
    if ($package.version -ne $ExpectedVersion) {
        throw "Expected version $ExpectedVersion in $packageFile; found $($package.version)"
    }
    $dependencyProperties = @($package.dependencies.PSObject.Properties)
    if ($dependencyProperties.Count -ne 0) {
        throw "Shared package has unexpected external runtime dependencies in $packageFile"
    }

    $manifestProperty = $manifest.dependencies.PSObject.Properties[$PackageName]
    $manifestSpec = 'not-listed'
    if ($null -ne $manifestProperty) {
        $manifestSpec = [string]$manifestProperty.Value
        if ($manifestSpec -ne ('file:' + $PackageName)) {
            throw "Unexpected manifest dependency specification: $manifestSpec"
        }
    }

    $locked = $lock.dependencies.PSObject.Properties[$PackageName]
    if ($null -eq $locked) {
        throw "Shared package is absent from $lockPath"
    }
    $lockEntry = $locked.Value
    if ($lockEntry.version -ne ('file:' + $PackageName) -or
        $lockEntry.source -ne 'embedded' -or
        $lockEntry.depth -ne 0) {
        throw "Shared package is not locked as the expected embedded package in $lockPath"
    }

    $files = @(Get-ChildItem -LiteralPath $packageRoot -Recurse -File | ForEach-Object {
        $base = $packageRoot.TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
        $relative = $_.FullName.Substring($base.Length + 1).Replace([char]92, [char]47)
        [pscustomobject]@{
            RelativePath = $relative
            Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    } | Sort-Object RelativePath)

    if ($files.Count -eq 0) {
        throw "Shared package contains no files: $packageRoot"
    }

    [pscustomobject]@{
        ProjectPath = $resolvedProject
        PackageVersion = [string]$package.version
        ManifestSpec = $manifestSpec
        LockVersion = [string]$lockEntry.version
        LockSource = [string]$lockEntry.source
        LockDepth = [int]$lockEntry.depth
        FileCount = $files.Count
        Files = $files
    }
}

$left = Get-PackageState -ProjectPath $Game03ProjectPath
$right = Get-PackageState -ProjectPath $Game04ProjectPath
if ($left.PackageVersion -ne $right.PackageVersion) {
    throw "Package versions differ: Game03=$($left.PackageVersion), Game04=$($right.PackageVersion)"
}
if ($left.FileCount -ne $right.FileCount) {
    throw "Package file counts differ: Game03=$($left.FileCount), Game04=$($right.FileCount)"
}

$leftByPath = @{}
foreach ($file in $left.Files) {
    $leftByPath[$file.RelativePath] = $file.Sha256
}
foreach ($file in $right.Files) {
    if (!$leftByPath.ContainsKey($file.RelativePath)) {
        throw "Game04 package has an extra or mismatched file: $($file.RelativePath)"
    }
    if ($leftByPath[$file.RelativePath] -ne $file.Sha256) {
        throw "Package SHA-256 differs for $($file.RelativePath)"
    }
}
foreach ($file in $left.Files) {
    if (!($right.Files.RelativePath -contains $file.RelativePath)) {
        throw "Game03 package file is missing from Game04: $($file.RelativePath)"
    }
}

$hashLines = @($left.Files | ForEach-Object { "$($_.Sha256)  $($_.RelativePath)" })
$material = [string]::Join([string][char]10, [string[]]$hashLines) + [string][char]10
$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $aggregate = (($sha.ComputeHash($Utf8.GetBytes($material)) | ForEach-Object { $_.ToString('x2') }) -join '')
}
finally {
    $sha.Dispose()
}

Write-Output "PASS: $PackageName $ExpectedVersion"
Write-Output "Game03: files=$($left.FileCount), lock=$($left.LockVersion), source=$($left.LockSource), depth=$($left.LockDepth), manifest=$($left.ManifestSpec)"
Write-Output "Game04: files=$($right.FileCount), lock=$($right.LockVersion), source=$($right.LockSource), depth=$($right.LockDepth), manifest=$($right.ManifestSpec)"
Write-Output "Per-file SHA-256: all files match"
Write-Output "Aggregate SHA-256: $aggregate"