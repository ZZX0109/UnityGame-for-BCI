"""Run the B offline experiments into a new local folder. No communication or build."""
import argparse
from pathlib import Path
import platform
import subprocess
import sys
import time
import traceback
from .common import ROOT, require, table, save


def run(args):
    out=args.out.resolve()
    require(not out.is_relative_to(ROOT) and not out.exists(),'fresh_external_folder')
    out.mkdir()
    def git(*parts):
        return subprocess.check_output(['git','-C',str(ROOT),*parts],text=True).strip()
    save(out/'revision.json',dict(sha=git('rev-parse','HEAD'),dirty=git('status','--porcelain'),
        python=platform.python_version(),os=platform.system(),machine=platform.machine(),
        source='precomputed '+args.run.name,units='m, rad, ms unless specified',experiment='B/1'))
    results=[]
    def step(name,*args,enabled=True):
        started=time.monotonic()
        status='missing_input'
        code=None
        if enabled:
            with (out/(name+'.log')).open('x',encoding='utf8') as log:
                try:
                    command=list(args) if args[0]=='pwsh' else [sys.executable,'-B',*args]
                    proc=subprocess.run(command,stdout=log,stderr=subprocess.STDOUT,cwd=ROOT,check=False)
                    code=proc.returncode
                    status='ran' if code==0 else 'failed'
                except OSError:
                    traceback.print_exc(file=log)
                    status='failed'
        results.append(dict(batch=name,status=status,exit=code,seconds=round(time.monotonic()-started,2)))
        print(name,status,code,flush=True)
        return status=='ran'
    def module(name,unit,*params,enabled=True):
        return step(name,'-m','Tools.DualTrack.'+unit,*params,enabled=enabled)
    source=args.run.resolve()
    module('B0','b_baseline',source,out/'B0')
    # The inline program is fixed. Paths are passed as data, never parsed as source.
    for name,func in [('B1','report'),('B1_experiment','paired_probe')]:
        step(name,'-c','from Tools.DualTrack import b_joint as m;from pathlib import Path;import sys;m.'+
             func+'(Path(sys.argv[1]))',out/name)
    module('B2b','b_fit',out/'B2b')
    for name,option in [('B2design',[]),('B2plate',['--plate']),('B2compact',['--compact'])]:
        module(name,'b_design',out/name,*option)
    module('B4b','b_assist',source,out/'B4b')
    module('B5b','b_coverage',args.recordings,out/'B5b',enabled=args.recordings is not None)
    module('B5input','b_intent',out/'B5input')
    module('B6','b_retarget',out/'B6')
    if args.arm:
        step('B6-arm','-c','from Tools.DualTrack.reach import check;from pathlib import Path;import sys;'
             'print(check(*map(Path,sys.argv[1:])))',args.arm,out/'B6-arm.csv')
    for name,option in [('B6plans',[]),('B6tracked',['--tracked'])]:
        module(name,'b_arm',args.arm,out/name,*option,enabled=args.arm is not None)
    module('B7events','b_events',out/'B7events')
    module('B7seat','b_seated',out/'B7seat')
    native=step('B7source','pwsh','-NoProfile','-NonInteractive','-File',Path(__file__).with_name('b_native.ps1'),
                '-Package',args.package,'-Evidence',out/'B7source',enabled=args.package is not None)
    solved=module('B7mj','b_solver',out/'B7source',source/'bounded/R.json',out/'B7mj',enabled=native)
    module('review','b_report',out,out/'B-review.html',enabled=solved)
    table(out/'batches.csv',results)
    return int(any(r['status']=='failed' for r in results))


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('run',type=Path,help='DualTrack --all results, frozen or new')
    p.add_argument('out',type=Path)
    p.add_argument('--recordings',type=Path,help='authorized GRABMyo cache only')
    p.add_argument('--arm',type=Path,help='one ArmSceneTests output directory')
    p.add_argument('--package',type=Path,help='trusted locally built Windows player')
    args=p.parse_args()
    for name in ('recordings','arm','package'):
        if getattr(args,name):setattr(args,name,getattr(args,name).resolve())
    raise SystemExit(run(args))
