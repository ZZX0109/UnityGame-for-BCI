"""Compile the exact gate, clock, and bundled SDK outside Unity using .NET 8."""
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
RUNTIME = ROOT / 'Assets/VirtualHand/Experiments/InspireG2/Runtime'


def write_clocks(folder):
    sys.path.insert(0,str(ROOT))
    from Tools.BCIMotorLab.clock_fixtures import fragmented_tail, limit_model, limit_stream, terminal_cases
    from Tools.BCIMotorLab.protocol import encode
    folder.mkdir()
    for hz in (250,512):
        model = limit_model(hz)
        for mode in ("flat","invalid","short","nan","range","power","masked"):
            rows = fragmented_tail(hz,model,12 if hz==250 else 32,mode,"cross")
            path = folder/f"tail-{hz}-{mode}.jsonl"
            path.write_text("".join(encode(row)+"\n" for row in rows),encoding="utf-8")
        rows = limit_stream(hz,model,"flat")
        assert rows[-1]["reason"]=="flat_channel"
        path = folder/f"deadline-{hz}.jsonl"
        path.write_text("".join(encode(row)+"\n" for row in rows),encoding="utf-8")
    for reason,n,rows in terminal_cases():
        path = folder/f"{reason}-{n}.jsonl"
        path.write_text("".join(encode(row)+"\n" for row in rows), encoding="utf-8")


def main():
    with tempfile.TemporaryDirectory() as tmp:
        d = Path(tmp)
        with tarfile.open(ROOT/'Packages/com.neuralife.sdk-1.0.0.tgz') as sdk:
            for member in sdk:
                if member.name.startswith('package/Runtime/') and member.name.endswith('.cs'):
                    (d/Path(member.name).name).write_bytes(sdk.extractfile(member).read())
        for f in ('MotorProtocol.cs', 'MotorSession.cs', 'SdkHistory.cs', 'MotorReport.cs'):
            shutil.copy(RUNTIME/f, d)
        shutil.copy(HERE/'LogicTests.cs', d)
        (d/'Check.csproj').write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>
<LangVersion>9.0</LangVersion><NoWarn>0649</NoWarn><UseSharedCompilation>false</UseSharedCompilation>
</PropertyGroup></Project>""")
        path = d/'synthetic.motor.jsonl'
        subprocess.run([sys.executable, '-m', 'Tools.BCIMotorLab', 'synthetic', str(path),
                        '--scope', '--seconds', '12'], cwd=ROOT, check=True)
        write_clocks(d/'clocks')
        subprocess.run(['dotnet', 'run', '--project', str(d), '--', str(path)], cwd=d, check=True)


if __name__ == '__main__':
    main()
