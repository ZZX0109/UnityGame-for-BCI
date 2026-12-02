[CmdletBinding()]
param(
    [string]$RepositoryRoot,
    [string]$RegistryPath = "evidence/R18/IntegrationRegistry.json"
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) {
    $RepositoryRoot = (& git rev-parse --show-toplevel 2>$null)
}

if ([string]::IsNullOrWhiteSpace($RepositoryRoot) -or
    -not (Test-Path -LiteralPath (Join-Path $RepositoryRoot ".git"))) {
    throw "RepositoryRoot must identify a Git worktree."
}

$registryFile = Join-Path $RepositoryRoot $RegistryPath
if (-not (Test-Path -LiteralPath $registryFile)) {
    throw "Integration registry not found: $registryFile"
}

$registry = Get-Content -LiteralPath $registryFile -Raw | ConvertFrom-Json
$head = (& git -C $RepositoryRoot rev-parse HEAD).Trim()
$branch = (& git -C $RepositoryRoot rev-parse --abbrev-ref HEAD).Trim()
$failures = [System.Collections.Generic.List[string]]::new()
$warnings = [System.Collections.Generic.List[string]]::new()

function Test-CommitExists {
    param([Parameter(Mandatory)][string]$Commit)
    & git -C $RepositoryRoot cat-file -e "$Commit^{commit}" 2>$null
    return $LASTEXITCODE -eq 0
}

function Test-Ancestor {
    param(
        [Parameter(Mandatory)][string]$Commit,
        [Parameter(Mandatory)][string]$Descendant
    )
    & git -C $RepositoryRoot merge-base --is-ancestor $Commit $Descendant 2>$null
    return $LASTEXITCODE -eq 0
}

if ($branch -ne $registry.integration.branch) {
    $failures.Add("expected branch $($registry.integration.branch), found $branch")
}

if (-not (Test-CommitExists $registry.integration.audited_source_head) -or
    -not (Test-Ancestor $registry.integration.audited_source_head $head)) {
    $failures.Add("audited source head is not present in current history: $($registry.integration.audited_source_head)")
}

foreach ($required in $registry.required_ancestors) {
    if (-not (Test-CommitExists $required.commit)) {
        $failures.Add("missing required commit $($required.commit) for $($required.task)")
        continue
    }
    if (-not (Test-Ancestor $required.commit $head)) {
        $failures.Add("required commit is not an ancestor: $($required.task) @ $($required.commit)")
    }
}

foreach ($source in $registry.equivalent_patch_sources) {
    & git -C $RepositoryRoot show-ref --verify --quiet "refs/remotes/$($source.branch -replace '^origin/', 'origin/')"
    if ($LASTEXITCODE -ne 0) {
        $warnings.Add("source ref unavailable, fetch before equivalence check: $($source.branch)")
        continue
    }
    $unique = @(& git -C $RepositoryRoot cherry $head $source.branch | Where-Object { $_ -like "+ *" })
    if ($unique.Count -ne [int]$source.expected_unique_patch_count) {
        $failures.Add("$($source.task) has $($unique.Count) unique patches, expected $($source.expected_unique_patch_count)")
    }
}

foreach ($excluded in $registry.excluded_sources) {
    if ((Test-CommitExists $excluded.head) -and (Test-Ancestor $excluded.head $head)) {
        $failures.Add("excluded task entered integration history: $($excluded.task) @ $($excluded.head)")
    }
}

$result = [ordered]@{
    schema_version = $registry.schema_version
    repository = $registry.repository
    branch = $branch
    head = $head
    required_ancestors = $registry.required_ancestors.Count
    equivalent_sources = $registry.equivalent_patch_sources.Count
    excluded_sources = $registry.excluded_sources.Count
    warnings = $warnings
    failures = $failures
    ok = $failures.Count -eq 0
}

$result | ConvertTo-Json -Depth 6
if ($failures.Count -ne 0) {
    exit 1
}
exit 0
