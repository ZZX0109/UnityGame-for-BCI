"""Rebuild the exact R4 file gate in a temporary directory. Does not import R4 into Unity."""
from pathlib import Path
import argparse, io, json, subprocess, tarfile, tempfile
HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
REV='c0df6f24f4b0a9e9574c9973389dc5d15b23fec6'
CORE=ROOT/'Assets/VirtualHand/Experiments/R5Rehab12/Core'

def fixture(origin):
    step=125 if origin=='recorded' else 100
    warm={'synthetic':1000,'recorded':2000,'external':0}[origin]
    cmd='REST'
    for i in range((warm+1000)//step+2):
        ms=i*step
        decision=i%2==0 and ms>=warm
        if decision:
            cmd='CLOSE' if 300<=ms-warm<600 else 'OPEN' if ms-warm>=600 else 'REST'
        if ms>warm+1000: cmd='STOP'
        p=dict(v='neuralife.motor/1',origin=origin,session='offline',model='external-test',side='right',
               seq=i,tMs=ms,quality='ok',command=cmd,decision=decision)
        if origin!='external':
            syn=origin=='synthetic'
            p.update(hz=250 if syn else 512,channels=32 if syn else 61,unit='uV',model='sim32' if syn else 'M1')
            if decision: p.update(score=.9,prediction=cmd)
        yield p

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('r4_git',type=Path,help='local Git repository containing the pinned R4 commit')
    ap.add_argument('--origin',choices=['synthetic','recorded','external'])
    ap.add_argument('--input',type=Path)
    a=ap.parse_args()
    if bool(a.input)!=bool(a.origin): ap.error('provide both --input and --origin')
    def blob(name):
        return subprocess.check_output(['git','-C',a.r4_git,'show',REV+':'+name])
    with tempfile.TemporaryDirectory() as td:
        d=Path(td)
        (d/'MotorProtocol.cs').write_bytes(blob('Assets/VirtualHand/Experiments/InspireG2/Runtime/MotorProtocol.cs'))
        with tarfile.open(fileobj=io.BytesIO(blob('Packages/com.neuralife.sdk-1.0.0.tgz'))) as sdk:
            (d/'Protocol.cs').write_bytes(sdk.extractfile('package/Runtime/Protocol.cs').read())
        for src in [CORE/'Lab.cs',CORE/'Imagery.cs',HERE/'Motor/Read.cs']:
            (d/src.name).write_bytes(src.read_bytes())
        (d/'Read.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><LangVersion>9</LangVersion><UseSharedCompilation>false</UseSharedCompilation></PropertyGroup></Project>')
        subprocess.run(['dotnet','build','-v:q'],cwd=d,check=True,stdout=__import__('sys').stderr)
        exe=['dotnet',d/'bin/Debug/net8.0/Read.dll']
        if a.input:
            subprocess.run([*exe,a.origin,a.input],check=True)
            return
        path=d/'generated.jsonl'
        for origin in ['synthetic','recorded','external']:
            rows=list(fixture(origin))
            def run():
                path.write_text(''.join(json.dumps(p)+'\n' for p in rows))
                return subprocess.run([*exe,origin,path],capture_output=True,text=True)
            r=run()
            assert r.returncode==0, r.stderr
            assert json.loads(r.stdout.splitlines()[-1])['event']=='placed',r.stdout
            rows[2]['seq']=1
            bad=run()
            assert bad.returncode and not bad.stdout and 'sequence_or_clock' in bad.stderr,bad
            print('R4 original gate / generated',origin,'valid placement + duplicate blocked before output')
        rows=list(fixture('external'))[:5]
        rows.append(dict(rows[-1],seq=5,tMs=401,command='STOP'))
        rows[-2]['tMs']=399
        rows[-1]['tMs']=400
        r=run()
        assert r.returncode==0 and json.loads(r.stdout.splitlines()[-1])['metrics']['acceptedActions']==0,r
        print('R4 same-tick STOP supersedes CLOSE')
if __name__=='__main__': main()
