"""Live physical solver study. No recognition from test outcome alone."""
from pathlib import Path
import json,csv,sys,hashlib,statistics,math,xml.etree.ElementTree as ET,re
root=Path(__file__).resolve().parent.parent
batch=root/sys.argv[1]
runs=int(sys.argv[2])
def read(f):return [json.loads(x) for x in f.read_text(encoding='utf-8-sig').splitlines()]
def digest(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def angle(a,b):
 return math.degrees(2*math.acos(min(1,abs(sum(a[k]*b[k] for k in 'xyzw'))/math.sqrt(sum(v*v for v in a.values())*sum(v*v for v in b.values())))))
def stats(s,p):return sorted(s)[math.ceil(len(s)*p)-1]
def center(pose):
 x,y,z,w=[pose['rotation'][q]for q in 'xyzw']
 offset=[2*(x*y-w*z),1-2*(x*x+z*z),2*(z*y+w*x)]
 return tuple(1000*pose['position'][q]+94*a for q,a in zip('xyz',offset))
def half(a,frac,back=False):
 for i,(x,y)in enumerate(zip(a,a[1:])):
  if (x<frac<=y if not back else x>=frac>y):return 20*(i+(frac-x)/(y-x))
 raise ValueError('No crossing')
def save(file,rows):
 with (batch/file).open('x',encoding='utf-8-sig',newline='')as f:
  w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
meta=ET.parse(batch/'tests.xml').getroot()
print(batch.name,meta.get('passed'),meta.get('failed'))
sha=(batch/'base.txt').read_text(encoding='utf-8-sig').strip()
assert not (batch/'tracked.patch').read_bytes()
allrows=[];windows=[];sums=[]
for folder in sorted((batch/'daily').glob('Probe*')):
 for leaf in sorted((folder/'PicoGrip').glob('*/result.txt')):
  test=leaf.parent.name
  case,index=test.split('-')
  n=int(index); study=folder.name[5:]
  ref=folder/'Reference/PicoGrip'/test
  control=ref/'result.txt'
  order='AB'if control.stat().st_mtime_ns<leaf.stat().st_mtime_ns else 'BA'
  assert order==('AB' if n%2 else 'BA')
  inp=digest(ref/'synthetic-pair.jsonl')
  source=next(root/b/'daily/PicoGrip'/(case+'-1')/'synthetic-pair.jsonl' for b in ('visualOpen5','visualV6','motion3Repeat') if(root/b/'daily/PicoGrip'/(case+'-1')/'synthetic-pair.jsonl').is_file())
  assert digest(source)==inp
  actual={}
  for arm,f in [('A',ref),('B',leaf.parent)]:
   t=read(f/'trace.ndjson')
   phy=[x for x in read(f/'executor.ndjson') if x['object_id']==1 and x['event_type']=='physics_step']
   d=read(f/'drive.ndjson')
   assert len(d)==len(phy) and all(a['revision']==x['source_revision'] for a,x in zip(d,phy)),(test,len(d),len(phy))
   assert all(x['source']=='UNITY_SIMULATION' and abs(x['physics_step_dt_s']-.02)<1e-7 and abs(x['max_slip_m']-.08)<1e-6 and x['linear_spring_n_per_m']==1200 and x['applied_force_limit_n']==40 and x['applied_torque_limit_nm']==6 for x in phy)
   assert all(x['protection'] and x['frame']==i+1 and x['linearSpring']==1200 for i,x in enumerate(t))
   result=(f/'result.txt').read_text().strip()
   opening=int(re.search(' open=([0-9]+)',result)[1])
   assert (f/'cadence.txt').read_bytes()==(ref/'cadence.txt').read_bytes()
   assert digest(f/'synthetic-pair.jsonl')==inp
   assert (f/'cadence.txt').read_text()==''.join(str(round((y['fixedTime']-x['fixedTime'])/.02))for x,y in zip(t,t[1:]))
   assert all(not x['active'] for x in d if arm=='A' or x['revision']>=opening or x['revision']<144)
   if arm=='B':assert any(x['active']for x in d)
   if arm=='A': base=[x['revision'] for x in d]
   assert base==[x['revision'] for x in d],(test,'different revisions')
   first=next(i for i,x in enumerate(t) if x['bound'])
   lost=next(i for i in range(first+1,len(t))if not t[i]['bound'])
   held=t[first:min(lost,opening)]
   assert all(x['generation']==held[0]['generation'] for x in held)
   active=[x for x in d if 152<=x['revision']<opening]
   initial=next(x for x in reversed(active)if x['revision']<=154)
   tag=dict(study=study,case=case,n=n,arm=arm,order=order)
   statsrow=dict(**tag,sha=sha,input=inp,cadence=digest(f/'cadence.txt'),count=len(d),active=sum(x['active']for x in d),check=result.split('result=')[-1],
    acquired=first+1,drop=lost+1,normal=t[lost]['released'],early=lost<opening,rebound=any(x['bound']for x in t[lost:]),score=any(x['success'] for x in t),
    lagMs=(lost-opening)*1000/72 if t[lost]['released']else None,
    shift=max(1000*(held[0]['position']['x']-x['position']['x']) for x in held),rotation=max(angle(x['rotation'],held[0]['rotation'])for x in held),returned=angle(held[-1]['rotation'],held[0]['rotation']),
    depth=max(x['bodyPenetrationMm']for x in t[lost:]),sample95=stats([x['sampleUs']for x in t[50:]],.95),exec95=stats([x['executorUs']for x in t[50:]],.95),gc50=statistics.median(x['editorFrameBytes']for x in t[50:]))
   for label,a,b in (('raw','raw','actual'),('drive','drive','actual'),('bias','raw','drive')):
    statsrow[label+'Mm']=max(math.dist(center(x[a]),center(x[b])) for x in active)
    statsrow[label+'Deg']=max(angle(x[a]['rotation'],x[b]['rotation'])for x in active)
   turn=case=='Rotate'
   for field in ('raw','drive','actual'):
    c=center(initial[field])
    statsrow[field+'MaxXZ']=max(math.hypot(center(x[field])[0]-c[0],center(x[field])[2]-c[2])for x in active)
    statsrow[field+'MaxTurn']=max(angle(initial[field]['rotation'],x[field]['rotation'])for x in active)
    total=[angle(x[field]['rotation'],initial[field]['rotation']) if turn else c[0]-center(x[field])[0]for x in active]
    statsrow[field+'Out']=half(total,22.5 if turn else 100)
    statsrow[field+'Back']=half(total,22.5,True) if turn else None
   actual[arm]=statsrow
   statsrow['lagOut']=statsrow['actualOut']-statsrow['rawOut']
   statsrow['lagBack']=statsrow['actualBack']-statsrow['rawBack'] if turn else None
   statsrow['deltaOut']=statsrow['actualOut']-actual['A']['actualOut']
   statsrow['deltaBack']=statsrow['actualBack']-actual['A']['actualBack'] if turn else None
   statsrow['strict']=(statsrow['rotation']>=45 and statsrow['returned']<=5 if turn else statsrow['shift']>=200)
   allrows.append(statsrow)
   for anchor in ([226,lost+1] if turn else [lost+1]):
    for x in t:
     if abs(x['frame']-anchor)<=36:
      windows.append(dict(**tag,anchor=anchor,frame=x['frame'],ms=(x['frame']-anchor)*1000/72,bound=x['bound'],mask=x['mask'],step=x['physicsStep'],scored=x['scoredRevision'],slipMm=x['slipMm'],angle=x['angleError'],depth=x['bodyPenetrationMm']))
for study,case in sorted({(x['study'],x['case'])for x in allrows}):
 for arm in ('A','B'):
  g=[x for x in allrows if (x['study'],x['case'],x['arm'])==(study,case,arm)]
  assert sorted(x['n']for x in g)==list(range(1,runs+1))
  row=dict(study=study,case=case,arm=arm,runs=runs,phases=len({x['cadence']for x in g}))
  for key in ('normal','early','score','rebound','strict'):row[key]=sum(x[key]for x in g)
  for key in ('shift','rotation','returned','depth','lagMs','rawMm','rawDeg','driveMm','driveDeg','biasMm','biasDeg','rawMaxXZ','driveMaxXZ','actualMaxXZ','actualMaxTurn','lagOut','deltaOut','lagBack','deltaBack','sample95','exec95','gc50'):
   vals=[x[key]for x in g if x[key]is not None]
   for op,fn in [('min',min),('med',statistics.median),('max',max)]:row[key+op]=fn(vals)if vals else None
  sums.append(row)
  print(study,case,arm,row['strict'],*[round(row[k],5)for k in ('shiftmed','rotationmed','rawMmmed','rawDegmed','deltaOutmed','depthmax')])
save('live.csv',allrows);save('live-summary.csv',sums);save('live-windows.csv',windows)
