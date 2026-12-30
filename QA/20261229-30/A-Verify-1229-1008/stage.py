"""Assemble a reviewed delta outside Unity during the long native run. Install only on unchanged, idle files."""
from pathlib import Path
from subprocess import check_output
import hashlib,sys,shutil,difflib
ev=Path(__file__).resolve().parent
p=ev.parent/'Opt'
def git(*args):return check_output(['git',*args],cwd=p).decode('utf-8').strip()
module=sys.argv[1]
assert module.isalnum()
stage=ev/'Pending'/module
assert git('branch','--show-current')=='optimization/hands-unified-1228'
head="9ab250a301fdb479af8dbe2d14fbcef601740790"
assert not git('merge-base','--is-ancestor',head,'HEAD')
if len(sys.argv)==2:
 for f in sys.stdin.read().splitlines():
  assert f.startswith('Assets/VirtualHand/') and '..' not in f
  path=stage/f
  assert not path.exists() and not git('status','--porcelain','--',f)
  path.parent.mkdir(parents=True,exist_ok=True)
  shutil.copyfile(p/f,path)
else:
 apply=sys.argv[2]=='install'
 if apply:
  assert not (p/'Temp/UnityLockfile').exists() and (ev/'playFull/exit.txt').exists()
 changes={}
 for src in stage.rglob('*.cs'):
  f=src.relative_to(stage).as_posix()
  assert f.startswith('Assets/VirtualHand/') or (module=='chair' and f=='Assets/Neuralife/Wheelchair/Tests/Play/E50BodyAuditTests.cs')
  if module=='chair':
   assert git('rev-parse','21314bbd:'+f)==git('hash-object',str(src))
  base={'cook':'c9bbc21e','cook2':'2baa4039','cook3':'ec357292','cook4':'6f942c10','keys4':'af11428f','keys3':'84597383','tall3':'84597383','kitchen2':'efbb8b74','tall2':'70d71db3','slip2':'2635966e','contact2':'2635966e','contact3':'f8f2e201','tall4':'2897eb9e','cook5':'2897eb9e','contact4':'2897eb9e','approach':'ee1eed3a','box5':'ee1eed3a','slice6':'ee1eed3a','cutguard':'ae8af963','cutguard2':'b3bd2025','slice7':'b3bd2025','auditRelease':'d8fed3fe','yaw1':'ed257134','cutPlane1':'ed257134','release15':'4f356aa2','sliceRest':'870cf3ec','opposing15':'51c2c825','formal4':'fc5b9d97','box14':'5b997783','tail12':'2e4247d0','compound12':'2e4247d0','grasp11':'95315c03','seat10':'b28eecd4','short9':'f69828b0','pinch8':'8ab7ba55','curl':'635a6476','supportPose':'2720ab7a','grip7':'2720ab7a','calib1':'e3d1ed4f','tilt':'841dcd27','cutPlane2':'60a127e8','contact5':'ed257134','contact6':'8f88bc10'}.get(module,head)
  assert not git('status','--porcelain','--',f) and not git('diff','--name-only',base,'HEAD','--',f)
  a,b=(p/f).read_text(encoding='utf8'),src.read_text(encoding='utf8')
  assert a!=b
  patch=''.join(difflib.unified_diff(a.splitlines(True),b.splitlines(True),'a/'+f,'b/'+f))
  print(f,patch.count('\n'))
  changes[f]=(src,patch)
 assert changes
 (stage/'review.patch').write_text(''.join(v[1] for v in changes.values()),encoding='utf8',newline='\n')
 if apply:
  for f,(src,_) in changes.items():shutil.copyfile(src,p/f)

