"""Build only pure C# simulation code against the original R5 core."""

import sys
import tempfile
import subprocess
from pathlib import Path
from xml.sax.saxutils import escape
from trial import ROOT

if __name__ == "__main__":
    root = ROOT / "Assets/VirtualHand/Experiments"
    if "--syntax" in sys.argv:
        with tempfile.TemporaryDirectory() as d:
            f = Path(d) / "Parse.csproj"
            f.write_text(
                '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup>'
                + '<Compile Include="'
                + escape(str(Path(__file__).with_name("ParseChecks.cs")))
                + '"/>'
                + "".join(
                    '<Reference Include="'
                    + key
                    + '"><HintPath>$(MSBuildSDKsPath)/../Roslyn/bincore/'
                    + key
                    + ".dll</HintPath></Reference>"
                    for key in [
                        "Microsoft.CodeAnalysis",
                        "Microsoft.CodeAnalysis.CSharp",
                    ]
                )
                + "</ItemGroup></Project>"
            )
            subprocess.run(
                [
                    "dotnet",
                    "run",
                    "--project",
                    str(f),
                    "-p:UseSharedCompilation=false",
                    "--",
                    str(root / "R6"),
                ],
                check=True,
            )
        sys.exit(0)
    files = [
        *sorted((root / "R5Rehab12/Core").glob("*.cs")),
        Path(__file__).with_name("CoreChecks.cs"),
    ]
    files.extend(
        next((root / "R6").rglob(name + ".cs"))
        for name in [
            "EmgWindow",
            "VirtualGrip",
            "Hinge",
            "Compression",
            "Sheet",
            "Roll",
            "LinksView",
            "LabClock",
            "Causal",
            "KeySequence",
            "Fixture",
            "Pinch3",
            "ContactBody",
            "FoldDynamics",
            "PagePair",
            "ButtonCloth",
            "KeyGauge",
            "ToolPilot",
            "FingerPilot",
            "TransferPilot",
            "RailTrial",
            "VirtualElbow",
            "CoupledReach",
        ]
    )
    with tempfile.TemporaryDirectory() as d:
        f = Path(d) / "R6.csproj"
        f.write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><LangVersion>9</LangVersion><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup><ItemGroup>'
            + "".join('<Compile Include="' + escape(str(p)) + '" />' for p in files)
            + "</ItemGroup></Project>"
        )
        subprocess.run(
            [
                "dotnet",
                "run",
                "--project",
                str(f),
                "-p:UseSharedCompilation=false",
                "--",
                *sys.argv[1:],
            ],
            check=True,
        )
