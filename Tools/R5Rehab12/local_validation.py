"""Run only in a clean, disposable checkout with the licensed project Editor."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[2]
VERSION='2022.3.62f3c1'

def parse_results(path):
    root=ET.parse(path).getroot()
    tests=root.findall('.//test-case')
    if not tests:
        raise ValueError('empty Unity test run')
    counts={key:sum(test.get('result')==key for test in tests)
            for key in ('Passed','Failed','Skipped','Inconclusive')}
    return dict(counts,ok=counts['Passed']==len(tests) and root.get('result')=='Passed')

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('editor',type=Path)
    ap.add_argument('output',type=Path,help='new external directory for XML, logs and optional player')
    ap.add_argument('--module',choices=[f'M{i:02d}' for i in range(1,13)],default='M02')
    ap.add_argument('--build',choices=['Win64','Android'])
    ap.add_argument("--nographics",action="store_true",help="headless checks only, no graphics acceptance")
    ap.add_argument('--legacy',action='store_true',help='also run the two original VirtualHand assemblies')
    args=ap.parse_args()
    output=args.output.resolve()
    editor=args.editor.resolve()
    if not editor.is_file() or output.exists() or ROOT in output.parents:
        ap.error('require Editor executable and a fresh directory outside the project')
    git=lambda *a:subprocess.check_output(['git','-C',ROOT,*a],text=True).strip()
    if git('status','--porcelain'):
        ap.error('run from a clean disposable worktree')
    v=subprocess.run([editor,'-version','-batchmode','-nographics','-logFile','-'],
                     stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,check=True)
    if VERSION not in v.stdout:
        ap.error('expected '+VERSION)
    output.mkdir(parents=True)
    summary={'commit':git('rev-parse','HEAD'),'editor':VERSION,'runs':[],'device':'not_run'}
    def run(label,flags,xml=None):
        cmd=[editor,'-batchmode',*(['-nographics'] if args.nographics else []),'-projectPath',ROOT,'-logFile',output/(label+'.log'),*flags]
        env=dict(os.environ,R5_OUT=str(output/'Player'),R5_MODULE=args.module)
        rc=subprocess.run(cmd,env=env).returncode
        status={'run':label,'exit':rc,'ok':rc==0}
        if xml:
            if rc!=0 or not xml.exists():
                status.update(ok=False,reason='no_valid_run')
            else:
                status.update(parse_results(xml))
        summary['runs'].append(status)
        (output/'summary.json').write_text(json.dumps(summary,indent=2))
        print(status,flush=True)
        return status['ok']
    jobs=[('EditMode','Neuralife.Rehab.EditMode'),('PlayMode','Neuralife.Rehab.PlayMode')]
    if args.legacy:
        jobs.extend([('EditMode','Neuralife.VirtualHand.Tests'),('PlayMode','Neuralife.VirtualHand.PlayTests')])
    for mode,name in jobs:
        xml=output/(name+'.xml')
        if not run(name,['-runTests','-testPlatform',mode,'-assemblyNames',name,'-testResults',xml],xml):
            return 1
    if args.build:
        if not run(args.build,['-quit','-buildTarget',args.build,'-executeMethod','Neuralife.Rehab.Editor.Batch.Build']):
            return 1
    return 0

if __name__=='__main__':sys.exit(main())
