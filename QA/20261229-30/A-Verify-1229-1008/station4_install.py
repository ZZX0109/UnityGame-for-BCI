"""Promote a reviewed, exact set of station changes on idle Opt. Fail if any input changed."""
import sys,subprocess,csv,hashlib,re,shutil
from pathlib import Path
ev=Path(__file__).resolve().parent
p=ev.parent/'Opt'
d=ev/'Pending'/'station4'
def git(*args):
 return subprocess.check_output(['git',*args],cwd=p).decode('utf8').strip()
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
assert git('branch','--show-current')=='optimization/hands-unified-1228'
assert not git('merge-base','--is-ancestor','ae8af963','HEAD')
files=list(csv.DictReader((d/'files.csv').open(encoding='utf-8-sig')))
assert len(files)==len({x['path']for x in files})==13
new='Assets/Neuralife/Wheelchair/Tests/Editor/BreakfastPermissionTests.cs'
guid=re.search('guid: (.*)',(d/(new+'.meta')).read_text())[1].strip()
assert len(guid)==32 and guid.isalnum()
assert subprocess.run(['git','grep','-l',guid,'HEAD','--','Assets/*.meta'],cwd=p).returncode==1
tasks=[]
for x in files:
 f=x['path'];a=p/f;b=d/f
 assert f.startswith(('Assets/GooseCove/Breakfast/','Assets/Neuralife/Wheelchair/Tests/','Assets/VirtualHand/Experiments/R6/')) and '..' not in f
 assert a.resolve().is_relative_to(p.resolve()) and b.resolve().is_relative_to(d.resolve())
 assert b.is_file() and sha(b)==x['afterSHA256'] and not git('status','--porcelain','--',f),f
 if x['action']=='edit':
  assert a.is_file() and sha(a)==x['beforeSHA256'], f
 else:assert not a.exists() and f in (new,new+'.meta')
 tasks.append((a,b))
if sys.argv[1]=='install':
 assert not (p/'Temp/UnityLockfile').exists()
 for a,b in tasks:
  shutil.copyfile(b,a)
  assert sha(a)==sha(b)
print(sys.argv[1],len(tasks),guid)
