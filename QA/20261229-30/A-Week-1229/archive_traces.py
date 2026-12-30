"""Archive isolated, tracked test outputs before returning the branch to its frozen inputs."""
from pathlib import Path
import re,sys,csv,hashlib,shutil,subprocess as sp
w=Path(__file__).resolve().parent
qa=w.parent/'A-Sim-1229'
batch=w/sys.argv[1]
def git(*args):return sp.check_output(['git','-C',qa,*args])
assert (batch/'exit.txt').exists() and (batch/'base.txt').read_text(encoding='utf-8-sig').strip()==git('rev-parse','HEAD').decode().strip()
assert not (qa/'Temp/UnityLockfile').exists() and git('branch','--show-current').strip()==b'qa/neuralife-a-isolated-1229'
assert not [x for x in (batch/'status.txt').read_text(encoding='utf-8-sig').splitlines() if x and not x.startswith(('##','??'))]
assert not git('diff','--cached','--name-only')
paths=git('diff','--name-only','HEAD').decode().splitlines()
allowed=['Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspTrace.ndjson','Assets/VirtualHand/Experiments/ContactGrasp/PalmAcceptedRuntimeObservations.ndjson','Assets/XR/Settings/OpenXR Editor Settings.asset','Assets/XR/Settings/OpenXR Package Settings.asset','ProjectSettings/ProjectSettings.asset']
for name in paths:
 assert name in allowed or re.fullmatch(r'evidence/(CODEX-H12-005/r24-[\w.-]+\.(png|json)|R19/traces/[\w.-]+\.ndjson)',name),name
 p=qa/name
 assert p.is_file() and (batch/'status.txt').stat().st_mtime-2<=p.stat().st_mtime<=(batch/'exit.txt').stat().st_mtime+2,name
assert paths
dest=batch/'generated'
dest.mkdir()
patch=dest/'outputs.patch'
d=git('diff','--binary','HEAD')
patch.write_bytes(d)
rows=[]
for name in paths:
 p=qa/name;saved=dest/name
 saved.parent.mkdir(exist_ok=True,parents=True)
 shutil.copy2(p,saved)
 assert saved.read_bytes()==p.read_bytes()
 rows.append([name,hashlib.sha256(saved.read_bytes()).hexdigest(),git('rev-parse','HEAD:'+name).decode().strip()])
with (batch/'generated-hashes.csv').open('x',encoding='utf-8-sig',newline='') as f:
 writer=csv.writer(f);writer.writerow(['路径','测试输出SHA256','提交中blob']);writer.writerows(rows)
assert git('diff','--binary','HEAD')==d and not (qa/'Temp/UnityLockfile').exists()
git('apply','--reverse','--whitespace=nowarn','--check',str(patch))
git('apply','--reverse','--whitespace=nowarn',str(patch))
print(len(rows),git('status','-sb','-uno').decode())
