"""Audit paired ADL experiments. Record failures, never treat editor profiles as release results."""
from pathlib import Path
import csv,math,statistics,json,sys,hashlib,re,xml.etree.ElementTree as ET
folder=Path(__file__).resolve().parent
root=folder.parent
batch=root/sys.argv[1]
n=int(sys.argv[2])
xml=ET.parse(batch/'tests.xml').getroot()
print('NUnit',xml.get('passed'),xml.get('failed'))
assert (batch/'base.txt').read_text(encoding='utf-8-sig').strip()=='ff1d7f3e408654d5ca6f81f5f9a038d704d95238'
assert not (batch/'tracked.patch').read_bytes()
def read(f):return [json.loads(x) for x in f.read_text().splitlines()]
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def angle(a,b):
 return math.degrees(2*math.acos(min(1,abs(sum(a[k]*b[k] for k in 'xyzw'))/math.sqrt(sum(v*v for v in a.values())*sum(v*v for v in b.values())))))
def ztheta(q):
 return math.degrees(math.atan2(2*(q['x']*q['y']+q['z']*q['w']),q['w']**2+q['y']**2-q['x']**2-q['z']**2))
def pct(a,q=.95):return sorted(a)[math.ceil(q*len(a))-1]
def save(name,rows):
 with (batch/name).open('x',encoding='utf-8-sig',newline='') as f:
  w=csv.DictWriter(f,fieldnames=list(rows[0]));w.writeheader();w.writerows(rows)
data=[];windows=[]
def trial(path,arm,study,compare):
 case,idx=path.name.split('-')
 text=(path/'result.txt').read_text()
 opened=int(re.search(' open=([0-9]+)',text)[1])
 verdict=text.split('result=')[-1].strip()
 key=sha(path/'synthetic-pair.jsonl')
 if case in ('Lift','Rotate'):
  assert sha(root/'pairs10Open5/daily/PicoGrip'/path.name/'synthetic-pair.jsonl')==key
 elif case in ('BottleReturn','RollOpen','ReverseOpen'):
  assert sha(root/'motion3Screen/daily/PicoGrip'/(case+'-1')/'synthetic-pair.jsonl')==key
 t=read(path/'trace.ndjson')
 e=read(path/'executor.ndjson')
 hz=72 if arm=='B' and study=='ProbeClock' else 50
 k=14000 if arm=='B' and study=='ProbeCylinder' else 2400 if arm=='B' and study=='ProbeSpring' else 1200
 assert all(x['linearSpring']==k and abs(x['fixedDelta']-1/hz)<1e-7 and x['protection'] and x['originalOpening']==(arm=='A' and study=='Open') for x in t)
 assert all(v['frame']==i and v['revision']==i for i,v in enumerate(t,1))
 assert all(r['source']=='UNITY_SIMULATION' for r in e)
 for item in ((1,2) if case=='BottleReturn' else (1,)):
  flag,gen,pos,depth,release,drive=('bound','generation','position','bodyPenetrationMm','released','drive') if item==1 else ('other','secondGeneration','secondPosition','secondDepthMm','secondReleased','secondDrive')
  physics=[r for r in e if r['object_id']==item and r['event_type']=='physics_step']
  assert all(abs(r['physics_step_dt_s']-1/hz)<1e-7 and r['linear_spring_n_per_m']==k and abs(r['max_slip_m']-.08)<1e-6 for r in physics)
  P=[r for r in physics if 148<=r['source_revision']<=154]
  assert P
  last=P[-1]
  sag=(last['desired_position_m']['y']-last['actual_position_m']['y'])*1000
  first=next(r for r in t if r[flag])
  held=[r for r in t if first['frame']<=r['frame']<=opened]
  drop=next(r for r in t if not r[flag] and r['frame']>first['frame'])
  rebound=any(r[flag] and r['frame']>drop['frame'] for r in t)
  normal=drop[release] and any(r['terminal']=='Released' and r['object_id']==item and r['accepted'] for r in e)
  early=any(not r[flag] or r[gen]!=first[gen] for r in held)
  lift=max((r[pos]['y']-first[pos]['y'])*1000 for r in held if r['frame']<=154)
  peak=max(t,key=lambda y:y[depth])
  on=[r for r in t if opened<r['frame']<drop['frame'] and r[drive]=='opening']
  roll=case in ('RollOpen','ReverseOpen')
  sign=1 if case=='RollOpen' else -1
  def delta(field):
   return sign*(ztheta(t[opened+2][field])-ztheta(t[opened-1][field])) if roll and drop['frame']>opened+3 else None
  measured=max(angle(r['rotation'],first['rotation']) for r in held) if case=='Rotate' else None
  returned=angle(held[-1]['rotation'],first['rotation']) if case=='Rotate' else None
  steps=[r for r in physics if r['source_revision']<opened and r['source_revision']>=50]
  rows=[r for r in held if r['frame']>=50]
  data.append(dict(study=study,case=case,trial=int(idx),item=item,arm=arm,Hz=hz,K=k,source=key,check=verdict,acquired=first['frame'],
   early=early,normal=normal,reattached=rebound,incorrectScore=any(r['success'] for r in t),
   lagMs=(drop['frame']-opened-1)*1000/72,peakLift=lift,full100=lift>=100,steadyRevision=last['source_revision'],sag=sag,
   predicted=1000*9.81*last['mass_kg']/k,peakRot=measured,full45=measured>=45 and returned<=5 if measured!=None else None,
   consumed226=any(r['source_revision']==226 for r in steps) if measured!=None else None,returned=returned,
   peakDepth=peak[depth],depthFrame=peak['frame'],afterRelease=max(r[depth] for r in t if r['frame']>=drop['frame']),openingSamples=len(on),
   rollGoal=delta('desiredRotation'),rollActual=delta('rotation'),maxError=max(v['position_error_m']*1000 for v in steps),
   maxAngleError=max(v['angular_error_deg'] for v in steps),steps=len(steps),sample95=pct([r['sampleUs'] for r in rows]),
   gc50=statistics.median(r['editorFrameBytes'] for r in rows),maxForce=max(v['applied_force_limit_n'] for v in steps)))
  center=226 if measured!=None else opened+1 if roll or case=='BottleReturn' else 154
  for r in t:
   i=r['frame']
   if abs(i-center)>36:continue
   windows.append(dict(study=study,case=case,trial=int(idx),item=item,arm=arm,frame=i,revision=r['revision'],deltaMs=(i-center)*1000/72,
    step=r['physicsStep'],bound=r[flag],generation=r[gen],drive=r[drive],baseM=r[pos]['y'],penetrationMm=r[depth],
    rollDeg=ztheta(r['rotation'] if item==1 else r['secondRotation']),released=r[release]))
 return key
for path in sorted((batch/'daily').rglob('result.txt')):
 d=path.parent
 if d.parent.name!='PicoGrip' or 'Reference' in d.parts:continue
 base=d.parent.parent; ref=base/'Reference/PicoGrip'/d.name
 pair=ref.is_dir()
 study=base.name if base.name!='daily' else 'Open' if pair else 'Control'
 key=trial(d,'B',study,pair)
 if pair:
  assert trial(ref,'A',study,pair)==key
  assert ((ref/'result.txt').stat().st_mtime_ns<path.stat().st_mtime_ns)==(int(d.name.split('-')[1])%2==1)
groups=sorted({(r['study'],r['case'],r['item'],r['arm']) for r in data})
for study,case,item,arm in groups:
 g=[r for r in data if (r['study'],r['case'],r['item'],r['arm'])==(study,case,item,arm)]
 assert sorted(r['trial'] for r in g)==list(range(1,n+1))
 print(study,case,item,arm,'ok',sum(r['check']=='ok' for r in g),'maxDepth/lag/err',*[round(max(r[k] for r in g),6) for k in ['peakDepth','lagMs','maxError']],
  'medianSag',round(statistics.median(r['sag'] for r in g),6),'lift',sum(r['full100'] for r in g),round(min(r['peakLift'] for r in g),5),round(max(r['peakLift'] for r in g),5),
  'rotate',sum(r['full45']==True for r in g),sum(r['consumed226']==True for r in g))
assert len(windows)==len(data)*73
save('observations.csv',data)
save('windows.csv',windows)
