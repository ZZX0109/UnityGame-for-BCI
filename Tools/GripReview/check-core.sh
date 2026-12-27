#!/usr/bin/env bash
# Compile the production predicates directly. No Unity, NuGet, XR or data files.
set -euo pipefail
cd "$(dirname "$0")/../.."
sdk="${DOTNET_ROOT:?Set DOTNET_ROOT to a .NET 8 SDK installation}"
work=$(mktemp -d)
trap 'rm -f "$work/guard.dll" "$work/guard.runtimeconfig.json"; rmdir "$work"' EXIT
compiler=("$sdk"/sdk/8.*/Roslyn/bincore/csc.dll)
packs=("$sdk"/packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0)
refs=()
for assembly in "${packs[0]}"/*.dll; do refs+=("-r:$assembly"); done
echo '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' > "$work/guard.runtimeconfig.json"
"$sdk/dotnet" "${compiler[0]}" -nologo -nostdlib -langversion:9 -t:exe -out:"$work/guard.dll" "${refs[@]}" \
    Assets/VirtualHand/Experiments/BareHandFreedom/CrossPalmArc.cs Tools/GripReview/CrossPalmChecks.cs \
    Assets/VirtualHand/Experiments/BareHandFreedom/CupGuard.cs Tools/GripReview/GuardChecks.cs
"$sdk/dotnet" "$work/guard.dll"
