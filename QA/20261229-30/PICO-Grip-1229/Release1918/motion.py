from check_landing import *
from collections import Counter
batch=root/sys.argv[1]
def yaw(q):return 2*math.degrees(math.atan2(q['y'],q['w']))
def angle(x,y):
 dot=sum(x[k]*y[k] for k in 'xyzw')/math.sqrt(sum(a*a for a in x.values())*sum(a*a for a in y.values()))
 return 2*math.degrees(math.acos(min(1,abs(dot))))
rows=[]
for case in ('Lift','ImmediateLift','Rotate'):
 for path in sorted((batch/'daily/PicoGrip').glob(case+'-*')):
  original=root/'pairs10/daily/PicoGrip'/path.name
  assert digest(original/'synthetic-pair.jsonl')==digest(path/'synthetic-pair.jsonl')
  t=read(path/'trace.ndjson')
  assert all(x['protection'] and not x['originalOpening'] for x in t)
  first=next(r for r in t if r['bound'])
  limit=119 if case=='ImmediateLift' else 154
  events=[r for r in read(path/'executor.ndjson') if r['object_id']==1]
  assert not any(x['event_type']=='physical_drop' for x in events)
  target=[x for x in events if x['event_type']=='physics_step' and x['source_revision']<=limit][-1]
  peak=max(1000*(x['position']['y']-first['position']['y']) for x in t if x['bound'] and x['frame']<=limit)
  r=dict(trial=path.name,sha=digest(path/'synthetic-pair.jsonl'),lastFullRevision=target['source_revision'],
    peakMm=peak,full100=peak>=100,finalLagMm=1000*(target['desired_position_m']['y']-target['actual_position_m']['y']),
    finalLiftMm=1000*(target['actual_position_m']['y']-first['position']['y']),theoreticalSagMm=1000*.085*9.81/1200,
    queued226='',replacedBy227='',physics226='',desiredPeakYaw='',peakDeg='',returnDeg='',full45='')
  if case=='Rotate':
   phys=[x for x in events if x['event_type']=='physics_step']
   q=any(x['event_type']=='relative_target_queued' and x['source_revision']==226 for x in events)
   replaced=any(x['event_type']=='relative_target_expired' and x['source_revision']==227 for x in events)
   consumed=any(x['source_revision']==226 for x in phys)
   assert q and consumed!=replaced
   peak=max(angle(x['rotation'],first['rotation']) for x in t if x['bound'] and x['frame']<=318)
   returned=angle(t[317]['rotation'],first['rotation'])
   r.update(queued226=q,replacedBy227=replaced,physics226=consumed,desiredPeakYaw=max(yaw(x['desired_rotation_xyzw']) for x in phys),
        peakDeg=peak,returnDeg=returned,full45=peak>=45 and returned<=5)
  rows.append(r)
 part=[r for r in rows if r['trial'].startswith(case+'-')]
 print(case,len(part),sum(r['full100'] for r in part),*[f"{f(r['finalLagMm'] for r in part):.6f}" for f in (min,max)])
 if case=='Rotate':
  print(Counter((r['physics226'],r['full45']) for r in part))
output(batch,'motion.csv',rows)
