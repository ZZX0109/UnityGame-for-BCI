"""Run offline functional regressions against fixed traces, then check source integrity."""
from pathlib import Path
import argparse
import os
import csv
import json
import re
import subprocess
import sys
import tempfile
from local_validation import parse_results
import test_readers
import research_check
import summarize

T=Path(__file__).resolve().parent
ROOT=T.parents[1]
R=ROOT/'Assets/VirtualHand/Experiments/R5Rehab12'
D=ROOT/'Docs/R5Rehab12'
BASE="6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5"


def check(condition, reason):
    if not condition:
        raise RuntimeError(reason)


def metadata():
    guids={}
    for meta in (ROOT/'Assets').rglob('*.meta'):
        m=re.search(r'^guid: ([a-f0-9]{32})$',meta.read_text(errors='replace'),re.M)
        if m:
            guids.setdefault(m[1],[]).append(meta)
    for entry in [R,*R.rglob('*')]:
        if entry.suffix=='.meta':
            check(entry.with_suffix('').exists(),f'orphan {entry}')
            continue
        meta=Path(str(entry)+'.meta')
        check(meta.is_file(),f'missing {meta}')
        guid=re.search(r'^guid: ([a-f0-9]{32})$',meta.read_text(),re.M)
        check(guid and len(guids[guid[1]])==1,f'GUID {entry}')
    for file in [p for folder in (D,T,R) for p in folder.rglob('*') if p.is_file()]:
        if any(x in ('obj','bin','.venv','__pycache__') for x in file.relative_to(ROOT).parts):
            continue
        data=file.read_bytes()
        check(not data.startswith(b'version https://git-lfs.github.com/spec/v1'),str(file))
        check(not re.search(rb'-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|gh[pousr]_[A-Za-z0-9]{32,}',data),str(file))
    with (D/'STATUS.csv').open(encoding='utf-8-sig') as f:
        rows=list(csv.DictReader(f))
    check(len(rows)==96 and {r['任务ID'] for r in rows}=={f'M{m:02d}-{i:02d}' for m in range(1,13) for i in range(1,9)},'inventory')
    check(not any(r['类型'] in ('Unity','现场') and r['状态']=='通过' for r in rows),'unverified sign-off')
    print('R5 metadata, file and 96-row inventory checks OK',flush=True)


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--no-restore',action='store_true')
    ap.add_argument('--scope',action='store_true',help='also verify this dedicated branch against its R3 base')
    ap.add_argument('--report',type=Path,help='produce standalone HTML at a new path')
    a=ap.parse_args()
    def run(*cmd,stdout=None):
        subprocess.run(cmd,cwd=ROOT,check=True,stdout=stdout)
    if a.scope:
        for diff in (['--cached'],[],[BASE,'HEAD']):
            run('git','diff','--check',*diff)
        changed=subprocess.check_output(['git','diff','--name-only',BASE],cwd=ROOT,text=True)
        for name in changed.splitlines():
            check(name=='LOCAL_VALIDATION.md' or name==str(R.relative_to(ROOT))+'.meta' or
                  any(name.startswith(str(folder.relative_to(ROOT))+'/') for folder in (T,R,D)),name)
    metadata()
    research_check.artifacts(D,T)
    run(sys.executable,"-B",T/"IntentLab/verify.py",D/"IntentLab/summary.json")
    run(sys.executable,"-B",T/"IntentLab/test_report.py")
    # R5.2 checks consume the committed synthetic logs. No training, Unity or hardware needed.
    run(sys.executable,"-B",T/"IntentAudit/test_audit.py")
    for options in ([],["--transfer"],["--factors"],["--offsets"]):
        run(sys.executable,"-B",T/"IntentStudy/report.py",*options,stdout=subprocess.DEVNULL)
    run(sys.executable,"-B",T/"IntentStudy/neutral.py")
    run(sys.executable,"-B",T/"IntentStudy/confirm.py")
    run(sys.executable,"-B",T/"IntentGuard/test_guard.py")
    run(sys.executable,"-B",T/"IntentGuard/study.py",stdout=subprocess.DEVNULL)
    print("R5.2 synthetic decisions, counterfactuals and matched outcomes OK",flush=True)
    run('dotnet','build',T,'-p:UseSharedCompilation=false',*(['--no-restore'] if a.no_restore else []))
    exe=[os.environ.get('NEURALIFE_DOTNET8','dotnet'),T/'bin/Debug/net8.0/R5.dll']
    test_readers.main(exe)
    with tempfile.TemporaryDirectory() as folder:
        tmp=Path(folder)
        run(sys.executable,"-B",T/"IntentCompare/build.py","--output",tmp/"compare.html")
        research_check.run(exe,tmp/"research",D/"Research")
        run(*exe,'test','all',tmp)
        check(len(list(tmp.glob('M*.jsonl')))==12,'missing module')
        for source in tmp.glob('M*.jsonl'):
            check(source.read_text()==(T/'Expected'/source.name).read_text(),'trace changed '+source.name)
        for command,expected in [('paths',T/'Physics/paths-fixed.csv'),('pairs',D/'paired.csv')]:
            result=subprocess.check_output([*exe,command],cwd=ROOT,text=True)
            check(result==expected.read_text(),command+' mismatch')
        summarize.generate(tmp/"Evidence")
        for report in (tmp/"Evidence").iterdir():
            check(report.read_text()==(D/"Evidence"/report.name).read_text(),report.name+" mismatch")
        samples=tmp/'scenarios.json'
        with samples.open('wb') as out:
            run(*exe,'scenarios',stdout=out)
        for module in json.loads(samples.read_text(encoding='utf-8')):
            examples=module['examples']
            check(examples[0]['frames'][-1]['data']['complete'],module['id']+' normal')
            check(not examples[1]['frames'][-1]['data']['complete'],module['id']+' fault')
            for example in examples:
                for frame in example['frames']:
                    check(frame['data']['playback'] and frame['data']['processedMs'] is None,'clock labelling')
        if a.report:
            run(sys.executable,T/'replay.py',samples,a.report.resolve())
        print('12 golden traces, paired outcomes and rigid-body input match',flush=True)
        stub=tmp/'parser-fixture.xml'
        for name in ['Passed','Failed','Skipped','Inconclusive']:
            stub.write_text(f'<test-run result="Passed"><test-case result="{name}"/></test-run>')
            check(parse_results(stub)['ok']==(name=='Passed'),'parser '+name)
        stub.write_text('<test-run result="Passed"/>')
        try:
            parse_results(stub)
        except ValueError:
            pass
        else:
            raise ValueError('empty XML accepted')
        print('5 XML parser checks OK (no Unity execution)',flush=True)
    for root in ('Tools/Assessment06','Tools/EyeTracking','Tools'):
        run(sys.executable,'-B','-m','unittest','discover','-s',root)

if __name__=='__main__':main()
