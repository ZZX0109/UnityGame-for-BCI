from pathlib import Path
from subprocess import check_output
ev=Path(__file__).resolve().parent
opt=ev.parent/'Opt'
def git(tree,*args):return check_output(['git',*args],cwd=ev.parent/tree)
assert git('Opt','branch','--show-current').strip()==b'optimization/hands-unified-1228'
assert not (opt/'Temp/UnityLockfile').exists()
bpaths=git('Dual','diff','--name-only','2bba391b','5ea0b30e','--','Tools/DualTrack').decode().splitlines()+git('Dual','diff','--name-only','790bd024','5ea0b30e','--','Assets/VirtualHand/Experiments/R6').decode().splitlines()
candidate={}
for p in bpaths:
 assert p.startswith(('Tools/DualTrack/','Assets/VirtualHand/Experiments/R6/')) and '..' not in p
 base='2bba391b' if p.startswith('Tools/') else '790bd024'
 if (opt/p).exists():assert (opt/p).read_bytes().replace(b'\r\n',b'\n')==git('Dual','show',base+':'+p),p
 data=git('Dual','show','5ea0b30e:'+p)
 if p.endswith('BPractice.cs'):
  data=data.replace(b'GUILayout.BeginHorizontal();',b'using(new GUILayout.HorizontalScope()){').replace(b'GUILayout.EndHorizontal();',b'}')
  data=data.replace(b'GUILayout.BeginVertical(GUI.skin.box,GUILayout.Width(381));',b'using(new GUILayout.VerticalScope(GUI.skin.box,GUILayout.Width(381))){').replace(b'GUILayout.EndVertical();',b'}')
 candidate[p]=data
cpaths=[]
for file in ('Runtime/WheelchairIndoor.cs','Runtime/E50Profile.cs','Runtime/E50Selection.cs','Resources/E50Surface.shader'):
 p='Assets/Neuralife/Wheelchair/'+file
 cpaths.append(p)
 data=git('E50','show','21314bbd:'+p)
 old=(opt/p).read_bytes().replace(b'\r\n',b'\n')
 if p.endswith('E50Selection.cs'):
  assert b'ChooseNextDesktop' in old and b'if(!External)summary.last_cup=Cup.Status;' in data
  data=old.replace(b'                summary.last_cup=Cup.Status;',b'                if(!External)summary.last_cup=Cup.Status;')
 elif p.endswith('WheelchairIndoor.cs'):
  assert b'IStationTask' in data or b'StationStep' in data
  assert data.replace(b'\r\n',b'\n')==(ev.parent/'E50'/p).read_bytes().replace(b'\r\n',b'\n')
  assert all(l in data.splitlines() for l in old.splitlines())
  assert b'!rider.Female' in data
 else:assert old==git('E50','show','c4428610:'+p)
 candidate[p]=data
assert not git('Opt','status','--porcelain','--',*candidate)
for p,data in candidate.items():(opt/p).write_bytes(data)
for k,paths in [('J',bpaths),('K',cpaths)]:
 (ev/('paths'+k+'.txt')).write_text('\n'.join(paths)+'\n')
print(len(candidate),'reviewed files')
