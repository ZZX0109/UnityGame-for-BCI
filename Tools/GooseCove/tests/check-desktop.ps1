param([ValidateSet('classic','workshop','breakfast','all')][string]$Part='all', [string]$TraceDir)
$ErrorActionPreference = "Stop"
$root = (Resolve-Path "$PSScriptRoot\..\..\..").Path
$sdk = (dotnet --version)
$dotnet = Split-Path (Get-Command dotnet).Source
$major = $sdk.Split('.')[0]
$compiler = "$dotnet\sdk\$sdk\Roslyn\bincore\csc.dll"
$pack = Get-ChildItem "$dotnet\packs\Microsoft.NETCore.App.Ref\$major.*\ref\net$major.0" -Directory | Sort-Object FullName | Select-Object -Last 1
if (!$pack) { throw "Missing .NET $major reference assemblies" }
$refs = Get-ChildItem "$($pack.FullName)\*.dll" | ForEach-Object { "-r:$($_.FullName)" }
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N')))
$exe = "$work\checks.dll"
@{runtimeOptions=@{tfm="net$major.0";framework=@{name='Microsoft.NETCore.App';version="$major.0.0"}}} | ConvertTo-Json -Depth 5 | Set-Content "$work\checks.runtimeconfig.json" -Encoding Ascii
function Invoke-GooseChecks([string[]]$files,[string[]]$parameters) {
    dotnet $compiler -nologo -nostdlib -t:exe "-out:$exe" $refs $files
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed" }
    dotnet $exe @parameters
    if ($LASTEXITCODE -ne 0) { throw "Checks failed" }
}
$game = "$root\Assets\GooseCove"
$i = "$root\Assets\VirtualHand\Scripts\Runtime\Interaction"
if ($Part -in 'classic','all') {
    $src = 'Round','Session','Course','FrameClock' | ForEach-Object { "$game\Runtime\Goose$_.cs" }
    Invoke-GooseChecks ($src + "$PSScriptRoot\Checks.cs") @("$PSScriptRoot\vectors.tsv")
}
if ($Part -in 'workshop','all') {
    $src = 'Core','Tools','Demo' | ForEach-Object { "$game\Runtime\Workshop$_.cs" }
    Invoke-GooseChecks ($src + @("$i\FingerContactStateMachine.cs","$i\FingerContactEvent.cs","$i\Grasp\BimanualGraspCoordinator.cs","$PSScriptRoot\WorkshopChecks.cs","$PSScriptRoot\InterlockStudy.cs")) @('--trace')
}
if ($Part -in 'breakfast','all') {
    $src = 'Order','Dock','Facts' | ForEach-Object { "$game\Breakfast\Runtime\Breakfast$_.cs" }
    Invoke-GooseChecks ($src + @("$PSScriptRoot\BreakfastChecks.cs","$PSScriptRoot\DockChecks.cs")) @($TraceDir)
}
