#!/usr/bin/env bash
# No restore or external dependencies. Linux/macOS, .NET 8 SDK as DOTNET_ROOT.
set -euo pipefail
cd "$(dirname "$0")/../../.."
sdk="${DOTNET_ROOT:?Point DOTNET_ROOT to a .NET 8 SDK installation}"
work=$(mktemp -d)
trap 'rm -f "$work/checks.dll" "$work/checks.runtimeconfig.json"; rmdir "$work"' EXIT
compiler=("$sdk"/sdk/8.*/Roslyn/bincore/csc.dll)
packs=("$sdk"/packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0)
refs=()
for assembly in "${packs[0]}"/*.dll; do refs+=("-r:$assembly"); done
echo '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' > "$work/checks.runtimeconfig.json"
"$sdk/dotnet" "${compiler[0]}" -nologo -nostdlib -t:exe -out:"$work/checks.dll" "${refs[@]}" \
    Assets/GooseCove/Runtime/Goose{Round,Session,Course,FrameClock}.cs Tools/GooseCove/tests/Checks.cs
"$sdk/dotnet" "$work/checks.dll" Tools/GooseCove/tests/vectors.tsv
