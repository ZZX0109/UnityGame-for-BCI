"""Compare production A3 order classes to D's proposed classes. Never starts Unity.

Run with python -B -X utf8 run_order_probe.py. Exit 2 reflects failed guards,
including any known A3 negative cases. All outputs are confined to Drive.
"""
import csv
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile


HERE=Path(__file__).resolve().parent
DLL=HERE.parent/"WinA3/Windows/Neuralife_Data/Managed/Neuralife.GooseCove.Breakfast.dll"
D_SOURCE=HERE.parent.parent/"GooseLink/Assets/GooseCove/Breakfast/Runtime"
DOTNET=Path(os.environ["ProgramFiles"])/"dotnet"
CSC=DOTNET/"sdk/10.0.403/Roslyn/bincore/csc.dll"
REF=DOTNET/"packs/Microsoft.NETCore.App.Ref/10.0.14/ref/net10.0"


def command(args,cwd):
    env=dict(os.environ,DOTNET_CLI_HOME=str(cwd),DOTNET_CLI_TELEMETRY_OPTOUT="1",
             DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1",TEMP=str(cwd),TMP=str(cwd))
    return subprocess.run([DOTNET/"dotnet.exe",*args],cwd=cwd,env=env,encoding="utf-8",capture_output=True)


def build(tmp,target,classes,runner=HERE/"OrderProbe.cs",count=42):
    probe=tmp/(target+".dll")
    result=command([CSC,"-nologo","-target:exe","-out:"+str(probe),"-deterministic+",
                    *("-r:"+str(p) for p in sorted(REF.glob("*.dll"))),
                    runner,*classes],tmp)
    if result.returncode:raise RuntimeError(result.stdout+result.stderr)
    probe.with_suffix(".runtimeconfig.json").write_text(json.dumps({"runtimeOptions":{
        "tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.14"}}}),encoding="utf8")
    result=command([probe,target],tmp)
    if result.returncode not in (0,2):raise RuntimeError(result.stdout+result.stderr)
    rows=list(csv.DictReader(result.stdout.splitlines()))
    if len(rows)!=count:raise RuntimeError("incomplete run "+target)
    print(target,len(rows),"checks",[(r["scenario"],r["reason"]) for r in rows if r["check"]!="PASS"])
    return rows


def run():
    binary=DLL.read_bytes()
    if hashlib.sha256(binary).hexdigest()!="96673f5573b42ddb8088e6900daf209179b9c70168b2d8cd087b939663efdaf7":
        raise RuntimeError("unexpected A3 breakfast binary")
    names={"Order":"8fb3789a","Facts":"019d5fff","Dock":"efe0151a"}
    files=[]
    for name,blob in names.items():
        src=D_SOURCE/("Breakfast"+name+".cs")
        content=src.read_bytes().replace(b"\r\n",b"\n")
        if not hashlib.sha1(b"blob "+str(len(content)).encode()+b"\0"+content).hexdigest().startswith(blob):
            raise RuntimeError("D file differs from patch: "+src.name)
        files.append(src)
    with tempfile.TemporaryDirectory(prefix="order-classes-",dir=HERE) as tmp:
        tmp=Path(tmp)
        clone=tmp/DLL.name
        clone.write_bytes(binary)
        rows=build(tmp,"A3",["-r:"+str(clone)])+build(tmp,"D5fb7dae2",files)
    with (HERE/"order-probe.csv").open("w",encoding="utf-8-sig",newline="") as dst:
        w=csv.DictWriter(dst,fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)
    return 2 if any(r["check"]!="PASS" for r in rows) else 0


if __name__=="__main__":
    raise SystemExit(run())
