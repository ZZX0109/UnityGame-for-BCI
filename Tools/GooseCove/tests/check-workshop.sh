#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../../.."
sdk="${DOTNET_ROOT:?Point DOTNET_ROOT to a .NET 8 SDK installation}"
work=$(mktemp -d)
trap 'rm -f "$work"/{checks.dll,checks.runtimeconfig.json,FingerContactStateMachine.cs,FingerContactEvent.cs,BimanualGraspCoordinator.cs}; rmdir "$work"' EXIT
compiler=("$sdk"/sdk/8.*/Roslyn/bincore/csc.dll)
packs=("$sdk"/packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0)
refs=()
for assembly in "${packs[0]}"/*.dll; do refs+=("-r:$assembly"); done
for src in FingerContactStateMachine.cs FingerContactEvent.cs Grasp/BimanualGraspCoordinator.cs; do
    path="Assets/VirtualHand/Scripts/Runtime/Interaction/$src"
    if [[ -f "$path" ]]; then cp "$path" "$work/"; else git show "HEAD:$path" > "$work/${src##*/}"; fi
done
echo '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' > "$work/checks.runtimeconfig.json"
"$sdk/dotnet" "${compiler[0]}" -nologo -nostdlib -t:exe -out:"$work/checks.dll" "${refs[@]}" \
    "$work"/*.cs Assets/GooseCove/Runtime/Workshop{Core,Tools,Demo}.cs Tools/GooseCove/tests/{WorkshopChecks,InterlockStudy}.cs
"$sdk/dotnet" "$work/checks.dll" "$@"
