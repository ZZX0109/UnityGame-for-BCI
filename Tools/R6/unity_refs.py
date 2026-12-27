"""Compile R6 runtime and native transfer tests with supplied binary references only.
This checks C# type resolution, not Unity import, PlayMode, physics or a player build.
"""

import hashlib, sys, tempfile, subprocess
from pathlib import Path
from xml.sax.saxutils import quoteattr, escape
from trial import ROOT, revision, dump


def run(lib, nunit, report):
    lib, nunit, report = [Path(v).resolve() for v in (lib, nunit, report)]
    refs = sorted(lib.glob("UnityEngine*.dll")) + [nunit]
    if not {
        "UnityEngine.CoreModule.dll",
        "UnityEngine.PhysicsModule.dll",
        "nunit.framework.dll",
    } <= {p.name for p in refs}:
        raise ValueError("supply UnityEngine.Modules directory and nunit.framework.dll")
    if report.is_relative_to(ROOT):
        raise ValueError("external output only")
    assets = ROOT / "Assets/VirtualHand"
    runtime = assets / "Scripts/Runtime"
    r6 = assets / "Experiments/R6"
    src = sorted(
        [
            *(assets / "Experiments/R5Rehab12/Core").glob("*.cs"),
            *(ROOT / "Packages/com.neuralife.upper-limb-core/Runtime").glob("*.cs"),
            *(k for k in r6.glob("*/*.cs") if k.parent.name != "Editor"),
            *(runtime / "Tracking").glob("*.cs"),
            runtime / "Time/HandStreamClock.cs",
            runtime / "Input/IHandPoseProvider.cs",
            r6 / "Tests/PlayMode/NativeTransferTests.cs",
        ]
    )
    report.mkdir(exist_ok=False)
    with tempfile.TemporaryDirectory() as d:
        f = Path(d) / "R6.csproj"
        f.write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>netstandard2.1</TargetFramework><LangVersion>9</LangVersion><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup>'
            + "".join("<Compile Include=" + quoteattr(str(k)) + " />" for k in src)
            + "".join(
                "<Reference Include="
                + quoteattr(k.stem)
                + "><HintPath>"
                + escape(str(k))
                + "</HintPath></Reference>"
                for k in refs
            )
            + "</ItemGroup></Project>"
        )
        result = subprocess.run(
            ["dotnet", "build", str(f), "-p:UseSharedCompilation=false", "-v:q"],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
        )
        (report / "build.log").write_text(result.stdout)
        print(result.stdout)
        dump(
            report / "manifest.json",
            dict(
                sha=revision(),
                cmd=sys.argv,
                exit_code=result.returncode,
                target="netstandard2.1",
                unity_executed=False,
                inputs={
                    str(k.relative_to(ROOT)): hashlib.sha256(k.read_bytes()).hexdigest()
                    for k in src
                },
                refs={k.name: hashlib.sha256(k.read_bytes()).hexdigest() for k in refs},
            ),
        )
        result.check_returncode()


if __name__ == "__main__":
    run(*sys.argv[1:])
