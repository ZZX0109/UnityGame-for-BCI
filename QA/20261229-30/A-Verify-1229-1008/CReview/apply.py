"""Preflight only by default. Integration owner can opt in with --apply after Opt exits."""
from pathlib import Path
import csv,io,re,sys,subprocess,hashlib
if not __debug__: raise RuntimeError('No -O')
here=Path(__file__).resolve().parent
opt=(here.parents[1]/'Opt').resolve()
manifestHash='e58871a46e5749a6cb3220dc583320560d6875d732bf1d468437e5f4a4afe04d'
a='0f63dcec6f70bf917a9d6eb11ba9e016f670cb73'
def digest(data):return hashlib.sha256(data).hexdigest()
def git(*args):
 return subprocess.check_output(['git','--no-optional-locks','-C',str(opt),*args])
def guid(raw):
 m=re.search(rb'(?m)^guid: ([a-fA-F0-9]{32})\s*$',raw)
 return m[1].lower() if m else None
def checkIdle():
 assert not (opt/'Temp/UnityLockfile').exists(),'Opt has a Unity lock'
def check(dest,before):
 assert dest.resolve().is_relative_to(opt)
 if before:
  assert dest.is_file() and digest(dest.read_bytes())==before,('Unexpected Opt edits',dest)
 else:
  assert not dest.exists() and not dest.is_symlink(),('Target already exists',dest)
do=sys.argv[1:]==['--apply']
assert do or not sys.argv[1:],'Use no arguments or --apply'
assert git('branch','--show-current').strip()==b'optimization/hands-unified-1228'
git('merge-base','--is-ancestor',a,'HEAD')
if do:checkIdle()
raw=(here/'manifest.csv').read_bytes()
assert digest(raw)==manifestHash,'Modified manifest'
rows=list(csv.DictReader(io.StringIO(raw.decode('utf8'))))
paths=[r['path']for r in rows]
assert len(paths)==len(set(paths))==48
assert (here/'paths.txt').read_text(encoding='utf8').splitlines()==paths
assert not git('status','--porcelain','--untracked-files=all','--',*paths),'Edited or staged Opt destinations'
ids={}
for meta in (opt/'Assets').rglob('*.meta'):
 if meta.is_file():
  k=guid(meta.read_bytes())
  if k:ids[k]=meta
targets=[]
for item in rows:
 p=item['path']
 assert p.startswith(('Assets/Neuralife/Wheelchair/','Design/Wheelchair/E50/'))
 assert not any(x in p for x in ('..',':','\\','Game0','DifferentialDrive','E50Selection'))
 dest=opt/p
 before=item['optBefore']
 check(dest,before)
 if before:assert digest((here/'before'/p).read_bytes())==before,p
 assert digest((here/'source'/p).read_bytes())==item['source'],p
 data=(here/'candidate'/p).read_bytes()
 assert digest(data)==item['candidate'],p
 if p.endswith('.meta'):
  k=guid(data)
  assert k and k not in ids,(p,ids.get(k))
  assert p[:-5] in paths,p
  ids[k]=p
 elif p.startswith('Assets/') and not before:assert p+'.meta' in paths,p
 targets.append((dest,before,data))
if do:
 checkIdle()
 for dest,before,data in targets:
  check(dest,before)
  if before:
   # Never replace a newer or unexpected edit, including files unrelated to this patch.
   with dest.open('r+b') as f:
    assert digest(f.read())==before,dest
    f.seek(0);f.write(data);f.truncate()
  else:
   dest.parent.mkdir(parents=True,exist_ok=True)
   with dest.open('xb') as f:f.write(data)
  assert dest.read_bytes()==data
print('Applied' if do else 'Dry run verified',len(targets),'files,',sum(bool(t[1]) for t in targets),'existing,',sum(not bool(t[1]) for t in targets),'new, GUIDs OK')

