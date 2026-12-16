"""Refresh only the configured repair worktrees. Never builds or changes a checkout."""
from pathlib import Path
import argparse,hashlib,json,subprocess,xml.etree.ElementTree as ET,zipfile,os
from audit import audit
def sha(path):
    with path.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()
def write(path,data):
    tmp=path.with_suffix(".partial")
    tmp.write_text(json.dumps(data,indent=2,ensure_ascii=False)+"\n",encoding="utf8")
    tmp.replace(path)
def verify(folder):
    manifest=json.loads((folder/'versions.json').read_text(encoding='utf8'))
    failed=[]
    for m in manifest["modules"]:
        for name,expected in m["files"].items():
            p=folder/name
            if not p.is_file() or sha(p)!=expected:failed.append(name)
    if failed:raise SystemExit("Missing or changed: "+str(failed))
    print('Checked',sum(len(m['files']) for m in manifest['modules']),'files')
def refresh(args):
    folder=args.root
    cfg=json.loads((Path(__file__).parent/'candidate.json').read_text(encoding='utf8'))
    for m in cfg['modules']:
        k=m['id']
        project=args.trees/m['project']
        ev=folder/'Evidence'/k
        def read(name):return (ev/name).read_text(encoding='utf-8-sig').strip()
        def git(*params):return subprocess.check_output(['git','-C',str(project),*params],encoding='utf8').strip()
        base=read('base.txt')
        win='reviewWin' if (ev/'reviewWin.sha').exists() else 'win'
        exe=folder/m['exe']
        ok=exe.is_file() and (ev/(win+'.exit')).is_file() and read(win+'.exit')=='0'
        m.update(scene=m['scenes'][0],playerSelector=len(m['scenes'])>1,status='Windows 可启动' if ok else '不可用，尚未构建',
                 base=base,head=git('rev-parse','HEAD'),branch=git('branch','--show-current'),buildSHA=read(win+'.sha') if ok else None,
                 inputs=[dict(branch=m['remote'],selected=base,origin=base,local=base)],editor=str(args.editor))
        if args.audit:
            result=audit(project,args.editor)
            result.pop('project',None)
            write(ev/'audit.json',result)
        m['files']={p.relative_to(folder).as_posix():sha(p) for p in sorted(exe.parent.rglob('*')) if p.is_file()}
        m['android']=[]
        for apk in sorted(exe.parent.glob('*.apk')):
            with zipfile.ZipFile(apk) as z:
                arm=all('lib/arm64-v8a/'+item in z.namelist() for item in ('libunity.so','libil2cpp.so'))
            m['android'].append(dict(path=apk.relative_to(folder).as_posix(),arm64=arm,source=read(apk.stem+'.apk.sha') if (ev/(apk.stem+'.apk.sha')).exists() else read('win.sha')))
        runs={}
        for f in sorted(ev.glob('*.xml')):
            x=ET.parse(f).getroot()
            name=f.stem
            src=ev/(name+'.sha')
            if name.startswith('repair'):src=ev/'repair.sha'
            if name=='adlEdit':src=ev/'lidBefore.sha'
            runs[name]=dict(source=(read(src.name) if src.exists() else base if name in ('edit','play','baselineEdit','baselinePlay') else None),
                            **{i:int(x.get(i,'0')) for i in ('passed','failed','skipped')})
        m['evidence']=runs
        m['artifacts']={p.relative_to(folder).as_posix():dict(sha256=sha(p),source=v['source'])
                        for name,v in runs.items() for p in [ev/(name+'.xml')]}
        for group,source in [('camera',m['buildSHA']),('before',runs.get('lidBefore',{}).get('source')),
                             ('after',runs.get('lidAfter',{}).get('source')),('contact',base),
                             ('adaptive.json',None),('negative.log',base),('python.log',base)]:
            path=ev/group
            if path.exists():
                m['artifacts'][path.relative_to(folder).as_posix()]=dict(source=source)
        if k=='rh5':
            m['archivedAnalysis']=dict(analysisAt=base,recordingRevision=json.loads(read('adaptive.json'))['trials']['cylinder']['code'] if (ev/'adaptive.json').exists() else None,freshDeviceRun=False)
        for path in ev.glob('*.sha'):
            group=path.stem
            for item in [ev/group,ev/(group+'.log')]:
                if item.exists():
                    m['artifacts'][item.relative_to(folder).as_posix()]=dict(source=read(path.name))
        if (ev/'sources.json').exists():
            for group,source in json.loads(read('sources.json')).items():
                item=ev/group
                if item.exists():
                    m['artifacts'][item.relative_to(folder).as_posix()]=dict(source=source)
        for item in ev.glob('*.launch.log'):
            m['artifacts'][item.relative_to(folder).as_posix()]=dict(source=m['buildSHA'],sha256=sha(item))
        m['scenePaths']={}
        if (ev/'audit.json').exists():
            paths=json.loads(read('audit.json'))['scenes']
            for scene in m['scenes']:
                matches=[p for p in paths if Path(p).stem==scene]
                if len(matches)==1:m['scenePaths'][scene]=matches[0]
        m['tests']='验证详情见 DEMO_MATRIX.md 和 Evidence/'+k
        print(k,m['head'][:10],m['status'],len(m['files']),len(m['android']))
    cfg['scope']='candidate'
    write(folder/'versions.json',cfg)
if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('--root',type=Path,default=Path(__file__).resolve().parents[1])
    p.add_argument('--trees',type=Path,default=Path.home()/'.codex/worktrees')
    p.add_argument('--editor',type=Path,default=Path(os.getenv('UNITY_EDITOR','D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe')))
    p.add_argument('--audit',action='store_true')
    p.add_argument('--verify',action='store_true')
    args=p.parse_args()
    if args.verify:verify(args.root)
    else:refresh(args)
