#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
sdk="${DOTNET_ROOT:?Set DOTNET_ROOT to the .NET 8 SDK installation}"
compiler=("$sdk"/sdk/8.*/Roslyn/bincore/csc.dll)
packs=("$sdk"/packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0)
refs=()
for assembly in "${packs[0]}"/*.dll; do refs+=("-r:$assembly"); done
work=$(mktemp -d)
trap 'python3 -B -c "import shutil,sys;shutil.rmtree(sys.argv[1])" "$work"' EXIT
python3 -B -c 'from pathlib import Path; import sys; from test_station import fixture; from station import write_profile; write_profile(Path(sys.argv[1]),fixture()[2])' "$work/profile.json"
echo '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' > "$work/check.runtimeconfig.json"
"$sdk/dotnet" "${compiler[0]}" -nologo -nostdlib -langversion:9 -t:exe -out:"$work/check.dll" "${refs[@]}" \
    ../../Assets/VirtualHand/Experiments/BareHandFreedom/TrainingRun.cs TrainingChecks.cs
"$sdk/dotnet" "$work/check.dll" "$work/profile.json" "$work/log"
