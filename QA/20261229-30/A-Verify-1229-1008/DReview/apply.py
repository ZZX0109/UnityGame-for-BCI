"""Dry run by default. Only the integration owner may run with --apply while Opt is idle."""
from prepare import *
import sys
if not __debug__:raise RuntimeError('Run with safety assertions enabled.')
apply=sys.argv[1:]==['--apply']
assert not sys.argv[1:] or apply
assert git(opt,'branch','--show-current').strip()==b'optimization/hands-unified-1228'
if apply: assert not (opt/'Temp/UnityLockfile').exists(),'Opt editor busy'
targets=[]
ids={}
for p in (opt/'Assets').rglob('*.meta'):
 if p.is_file():ids[guid(p.read_bytes())]=p
with (here/'manifest.csv').open(encoding='utf8',newline='') as fp:
 for item in csv.DictReader(fp):
  name=item['path']
  assert '\\' not in name and '..' not in name and ':' not in name
  assert name=='Assets/GooseCove.meta' or name.startswith(('Assets/GooseCove/','Tools/GooseCove/')) or name in {
      bare+'BareHandTrackingSource.cs',*(bare+p+s for p in ['TrackedDesk','W02SphereGrip','Tests/W02SphereGripTests'] for s in ['.cs','.cs.meta'])},name
  dest=opt/name
  assert dest.resolve().is_relative_to(opt)
  if item['optBefore']:
   assert name==bare+'BareHandTrackingSource.cs' and sha(dest.read_bytes())==item['optBefore'],name
   assert not git(opt,'status','--porcelain','--',name),name
  else:assert not dest.exists(),name
  data=(here/'candidate'/name).read_bytes()
  assert sha(data)==item['candidate'],name
  if name.endswith('.meta'):
   key=guid(data)
   assert key and key not in ids,(name,ids.get(key))
   ids[key]=dest
  if sha((d/name).read_bytes())!=item['gooseSource']:print('D has newer edit; snapshot pinned:',name)
  targets.append((dest,item,data))
assert len(targets)==len(set(p for p,_,_ in targets))
if apply:
 for dest,item,data in sorted(targets,key=lambda t:bool(t[1]['optBefore'])):
  if item['optBefore']:
   assert sha(dest.read_bytes())==item['optBefore']
   dest.write_bytes(data)
  else:
   dest.parent.mkdir(parents=True,exist_ok=True)
   with dest.open('xb') as f:f.write(data)
print('Applied pinned snapshots' if apply else 'DRY RUN. Validated files and GUIDs',len(targets))

