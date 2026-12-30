"""Keep every generated artifact outside the worktree. Only restore verified prior bytes for known Unity test outputs."""
import csv,hashlib,shutil,subprocess,sys
from pathlib import Path
ev=Path(__file__).resolve().parent
p=ev.parent/'Opt'
run=ev/sys.argv[1]
before=run/'status.txt';after=run/'after.txt'
assert not (p/'Temp/UnityLockfile').exists() and (run/'tests.xml').exists() and (run/'exit.txt').exists()
def git(*args):return subprocess.check_output(['git',*args],cwd=p)
assert git('rev-parse','HEAD').decode().strip()==(run/'base.txt').read_text(encoding='utf-8-sig').strip()
assert not git('diff','--name-only','--cached')
record={Path(x['Path']).relative_to(ev/'local-before-full').as_posix():x['Hash'].lower() for x in csv.DictReader((ev/'local-before-full.csv').open(encoding='utf-8-sig'))}
def digest(b):return hashlib.sha256(b).hexdigest()
prior=before.read_text(encoding='utf-8-sig')
post=after.read_text(encoding='utf-8-sig')
tasks=[]
for f in git('diff','--name-only','-z','HEAD').decode().split('\x00'):
 if not f:continue
 if f in record and f.startswith('evidence/R19-stage2/test-traces/'):
  original=(ev/'local-before-full'/f).read_bytes()
  assert f in prior and digest(original)==record[f]
  if run.name not in ('playFull','playFinal4','playFinal5'):
   assert (p/f).read_bytes()==original
   continue
 elif (f.startswith(('evidence/R19/traces/','evidence/CODEX-H12-005/r24-','Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspTrace.ndjson','Assets/VirtualHand/Experiments/ContactGrasp/PalmAcceptedRuntimeObservations.ndjson')) and f.endswith(('.ndjson','.png','.json'))):
  assert f not in record and f not in prior
  original=git('cat-file','blob','HEAD:'+f)
  assert (original or f.startswith('Assets/VirtualHand/Experiments/ContactGrasp/')) and not original.startswith(b'version https://git-lfs.')
 else:
  print('untouched',f)
  continue
 src=p/f;dst=run/'generated'/f
 if original==src.read_bytes():continue
 assert f in post and before.stat().st_mtime-1<=src.stat().st_mtime<=after.stat().st_mtime+1 and not dst.exists(),f
 dst.parent.mkdir(exist_ok=True,parents=True)
 shutil.copy2(src,dst)
 assert src.read_bytes()==dst.read_bytes()
 tasks.append((src,dst,original))
with (run/'generated-hashes.csv').open('x',encoding='utf-8-sig',newline='') as out:
 w=csv.writer(out);w.writerow(['file','test-sha256','original-sha256'])
 for src,dst,orig in tasks:
  assert src.read_bytes()==dst.read_bytes() and not (p/'Temp/UnityLockfile').exists()
  w.writerow([src.relative_to(p).as_posix(),digest(dst.read_bytes()),digest(orig)])
  src.write_bytes(orig)
  assert digest(src.read_bytes())==digest(orig)
print('archived',len(tasks))
