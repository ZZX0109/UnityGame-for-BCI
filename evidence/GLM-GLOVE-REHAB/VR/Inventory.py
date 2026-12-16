"""Create the scoped integration inventory from local Git objects."""
import collections, hashlib, pathlib, re, subprocess, csv
from pathlib import Path
here=Path(__file__).resolve().parent
root=here.parents[2]
tracking='4e9323c3ce9b544d81a53979e4207c893db97974'
glove='384b38d3d4e77b96d93b7b0b5fb7d4c98cdd05fa'
def run(*args):
    return subprocess.check_output(['git',*args],cwd=root).decode('utf-8',errors='replace')
def tree(commit):
    return {row.split('\t',1)[1]:row.split('\t')[0].split()[-1]
            for row in run('ls-tree','-r',commit,'--','Assets','Packages','ProjectSettings').splitlines()}
a,b=tree(tracking),tree(glove)
local=collections.defaultdict(list)
for f in (root/'Assets').rglob('*.meta'):
    k=re.search(r'^guid: ([0-9a-f]{32})',f.read_text('utf-8-sig',errors='ignore'),re.M)
    if k: local[k[1]].append(f.relative_to(root).as_posix()[:-5])
audit=[]
for guid,paths in sorted(local.items()):
    for path in paths:
        f=root/path
        if f.is_dir():continue
        strategy=None
        if '/RehabGloveVR/' in path:strategy='vr'
        elif '/RehabGlove/' in path:
            strategy='reader only' if '/EegDecisionReader.cs' in path else 'glove' if path in b else 'adapter'
        elif path in a and path in b and a[path]!=b[path]:strategy='retain host; branch content differs'
        elif path.endswith(('.shader','.ttf','.asmdef','.prefab','.mat','ElenaSkinContactSampler.cs','BareHandFreedomLabBuilder.cs','GloveVrAccess.cs')):strategy='host / bridge'
        if not strategy: continue
        key=path.replace('RehabGlove/EegDecisionReader.cs','PhysicalGrasp/EEG/EegDecisionReader.cs')
        audit.append([path,strategy,guid,a.get(path,''),b.get(key,''),hashlib.sha256(f.read_bytes()).hexdigest(),len(paths)])
with (here/'inventory.csv').open('w',encoding='utf-8-sig',newline='') as out:
    w=csv.writer(out,lineterminator='\n')
    w.writerow(['file','selection','guid','tracking_blob','glove_blob','local_sha256','guid_count'])
    w.writerows(audit)
dups={g:p for g,p in local.items() if len(p)>1}
print('GUIDs',len(local),'inspected assets',len(audit),'duplicates',dups)
if dups:raise SystemExit(1)
