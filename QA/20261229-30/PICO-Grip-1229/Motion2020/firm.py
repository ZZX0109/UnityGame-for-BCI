"""Compare matched ADL practice trials. Never merge device and simulated inputs."""
from pathlib import Path
import json,csv,sys,hashlib,statistics,math,xml.etree.ElementTree as ET,re
root=Path(__file__).resolve().parent.parent
batch=root/sys.argv[1]
runs=int(sys.argv[2])
report=ET.parse(batch/'tests.xml').getroot()
print(batch.name,'NUnit',report.get('passed'),report.get('failed'))
directory=batch/'daily'/('ProbeCadence' if '--phase' in sys.argv else 'ProbeFirm')
sha=(batch/'base.txt').read_text(encoding='utf-8-sig').strip()
assert not (batch/'tracked.patch').read_bytes()
def read(f):return [json.loads(x) for x in f.read_text(encoding='utf-8-sig').splitlines()]
def digest(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def angle(a,b):
 return math.degrees(2*math.acos(min(1,abs(sum(a[k]*b[k] for k in 'xyzw'))/math.sqrt(sum(v*v for v in a.values())*sum(v*v for v in b.values())))))
def stats(s,p):return sorted(s)[math.ceil(len(s)*p)-1]
def write(filename,data):
 with (out/filename).open('x',encoding='utf-8-sig',newline='') as f:
  w=csv.DictWriter(f,fieldnames=data[0]);w.writeheader();w.writerows(data)
data=[];groups=[];snap=[]
for path in sorted((directory/'PicoGrip').glob('*/result.txt')):
 new=path.parent
 old=directory/'Reference/PicoGrip'/new.name
 case,idx=new.name.split('-')
 order='AB' if (old/'result.txt').stat().st_mtime_ns<path.stat().st_mtime_ns else 'BA'
 assert order==('AB' if int(idx)%2 else 'BA')
 source=digest(new/'synthetic-pair.jsonl')
 assert source==digest(old/'synthetic-pair.jsonl')
 candidates=[root/s/'daily/PicoGrip'/(case+'-1')/'synthetic-pair.jsonl' for s in ('visualOpen5','motion3Repeat','bandOpen5')]
 history=next(x for x in candidates if x.exists())
 assert source==digest(history),case
 for arm,folder in (('A',old),('B',new)):
  verdict=(folder/'result.txt').read_text()
  opened=int(re.search(' open=([0-9]+)',verdict)[1])
  t=read(folder/'trace.ndjson')
  e=read(folder/'executor.ndjson')
  k=14000 if arm=='B' and case!='Band0' else 1200
  assert all(r['protection'] and not r['originalOpening'] and r['linearSpring']==k and abs(r['fixedDelta']-.02)<1e-6 for r in t)
  assert all(r['source']=='UNITY_SIMULATION' for r in e)
  assert not any(x['success'] for x in t)
  for item in ((1,2) if case=='BottleReturn' else (1,)):
   bound,gen,shown,coord,rel=('bound','generation','bodyPenetrationMm','position','released') if item==1 else ('other','secondGeneration','secondDepthMm','secondPosition','secondReleased')
   first=next(i for i,x in enumerate(t) if x[bound])
   lost=next(i for i in range(first+1,len(t)) if not t[i][bound])
   early=lost<opened
   normal=t[lost][rel] and any(r['object_id']==item and r['terminal']=='Released' and r['accepted'] for r in e)
   history=[r for r in e if r['object_id']==item and r['event_type']=='physics_step']
   assert history and all(abs(r['linear_spring_n_per_m']-k)<.01 and abs(r['max_slip_m']-.08)<1e-6 and abs(r['physics_step_dt_s']-.02)<1e-6 for r in history)
   a=t[first]
   ht=t[first:min(lost,opened)]
   assert ht and all(x[gen]==a[gen] for x in ht)
   # Only the left hand has sampled gaps and scoring revisions in the fixture.
   # Missing right-side measurements stay blank, never borrow the cup's values.
   minGap=min([x['thumbMm'] for x in ht if 90<=x['frame']<=92],default=None) if item==1 else None
   rotKey='rotation' if item==1 else 'secondRotation'
   driveKey='drive' if item==1 else 'secondDrive'
   peak=max(t,key=lambda r:r[shown])
   lift=max((x[coord]['y']-a[coord]['y'])*1000 for x in ht)
   shift=max((a[coord]['x']-x[coord]['x'])*1000 for x in ht)
   rot=max(angle(x[rotKey],a[rotKey]) for x in ht)
   rows=[r for r in ht if r['frame']>50]
   q=[r for r in history if 148<=r['source_revision']<=154]
   sag=1000*(q[-1]['desired_position_m']['y']-q[-1]['actual_position_m']['y']) if q else None
   static=[r for r in history if case=='Stationary' and 154<=r['source_revision']<=opened]
   jitter=max([abs(r['actual_position_m']['y']-static[0]['actual_position_m']['y'])*1000 for r in static],default=None)
   peer=any(x['secondGeneration']!=a['secondGeneration'] or not x['other'] for x in t[65:opened] if a['other'] and item==1)
   result=dict(sha=sha,case=case,n=int(idx),order=order,arm=arm,item=item,source=source,check=verdict.split('result=')[-1].strip(),
    binding=a['frame'],endSample=lost+1,early=early,peerLost=peer,normal=normal,reacquired=any(r[bound] for r in t[lost:]),
    lag=(lost-opened)*1000/72 if normal else None,thumbMm=minGap,terminal=next((r['terminal'] for r in e if r['object_id']==item and r['terminal']!='None'),None),
    K=k,sag=sag,staticJitter=jitter,lift=lift,shift=shift,rot=rot,returnAngle=angle(ht[-1][rotKey],a[rotKey]),
    maxDepth=peak[shown],peakFrame=peak['frame'],releasedDepth=max(r[shown] for r in t[lost:]),
    forceLimitN=max(r['applied_force_limit_n'] for r in history),peakError=max(r['position_error_m'] for r in history)*1000,
    maxAngleError=max(r['angular_error_deg'] for r in history),gc50=statistics.median(x['editorFrameBytes'] for x in rows),
    sample95=stats([x['sampleUs'] for x in rows],.95),physicsSteps=len(history),score=any(x['success'] for x in t))
   data.append(result)
   center=90 if case in ('Band0','Band30','Band50','Band65','Little','Whole','Thumb','Wrist','Focus','Impact','Spike','Sustained','ModerateImpact') else (226 if case=='Rotate' else opened+1)
   for i,r in enumerate(t,1):
    if abs(i-center)>36:continue
    snap.append(dict(case=case,n=int(idx),arm=arm,item=item,sample=i,ms=(i-center)*1000/72,stamp=r['frame'],step=r['physicsStep'],
     bound=r[bound],generation=r[gen],mask=r['mask'] if item==1 else None,drive=r[driveKey],penetration=r[shown],baseY=r[coord]['y'],goalY=r['goal' if item==1 else 'secondGoal']['y'],released=r[rel],scoredRevision=r['scoredRevision'] if item==1 else None))
for case,item in sorted({(r['case'],r['item'])for r in data}):
 line={'case':case,'item':item}
 for arm in 'AB':
  g=[x for x in data if x['arm']==arm and x['case']==case and x['item']==item]
  assert sorted(x['n'] for x in g)==list(range(1,runs+1))
  for k in ('early','peerLost','normal','reacquired','score'):
   line[arm+k]=sum(x[k] for x in g)
  line[arm+'success']=sum(x['check']=='ok' for x in g)
  for k in ('lift','shift','rot','sag','staticJitter','maxDepth','releasedDepth','lag','peakError','maxAngleError','forceLimitN','gc50','sample95'):
   numbers=[x[k]for x in g if x[k] is not None]
   for name,op in (('min',min),('max',max),('median',statistics.median)):
    line[arm+name+k]=round(op(numbers),6) if numbers else None
  line[arm+'100mm']=sum(x['lift']>=100 for x in g)
  line[arm+'45deg']=sum(x['rot']>=45 and x['returnAngle']<=5 for x in g)
  line[arm+'200mm']=sum(x['shift']>=200 for x in g)
 print(case,item,*[str(line['A'+k])+'->'+str(line['B'+k])for k in ['success','early','maxmaxDepth','maxpeakError']])
 groups.append(line)
out=batch/'verified'
out.mkdir()
write('firm.csv',data)
write('profile-summary.csv',groups)
write('first-samples.csv',snap)
