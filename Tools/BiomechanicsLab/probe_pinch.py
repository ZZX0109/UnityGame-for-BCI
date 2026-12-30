"""Verify the production C# drive reader with .NET 8, without loading Unity."""
import csv
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

from pinch_drive import SHA256, COUNT, decode, drive_bytes


def main():
    source = Path(__file__).resolve()
    drive = drive_bytes()
    with tempfile.TemporaryDirectory() as tmp:
        folder = Path(tmp)
        (folder / "Pinch.csproj").write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
            '<TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>'
            '<NuGetAudit>false</NuGetAudit></PropertyGroup></Project>', encoding="utf-8")
        shutil.copy(source.parents[2] / "Assets/Editor/NeuralifePinchValidation.cs", folder)
        shutil.copy(source.with_name("PinchProbe.cs"), folder)
        (folder / "drive.csv").write_bytes(drive)
        subprocess.run(["dotnet", "run", "--project", "Pinch.csproj"], cwd=folder,
                       check=True, timeout=90, stdout=subprocess.PIPE)
        with (folder / "roundtrip.csv").open(encoding="utf-8-sig") as f:
            actual = tuple(tuple(float(v) for v in row) for row in csv.reader(f))
    if actual != decode(drive):
        raise ValueError("C# SI conversion differs from Python")
    print(json.dumps(dict(drive_sha256=SHA256, matched_frames=COUNT, unity_executed=False)))


if __name__ == "__main__":
    main()
