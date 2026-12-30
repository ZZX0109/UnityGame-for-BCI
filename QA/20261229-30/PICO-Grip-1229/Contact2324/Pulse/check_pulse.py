from pathlib import Path
import math,csv,json,sys
p=Path(__file__).resolve().parents[2]
b=p/sys.argv[1]
def read(f):return list(map(json.loads,f.read_text(encoding='utf-8-sig').splitlines()))
def table(f):return list(csv.DictReader((b/f).open(encoding='utf-8-sig')))
pairs=[]
for pair in table('roll-pairs.csv'):
 case=pair['case']; n=pair['n'];tag=case+'-'+n
 out=dict(case=case,n=n)
 assert pair['identicalUntilImpulse']==pair['releaseAligned']=='True'
 for arm in 'AB':
  r=b/'daily/ProbeP8Pulse'/('Reference'if arm=='A'else '')/'PicoGrip'/tag
  traj=read(r/'trace.ndjson')
  start=next(x['frame']for x in traj if x['released'])
  t=traj[-1]
  assert all(x['rollingSteps']==0 and x['gateTime']==0 for x in traj[:start-1])
  got=t['gateTime']>0
  assert got or case not in ('RollOpen','ReverseOpen','TiltedRelease')
  assert t['rollingSteps']==int(arm=='B' and got)
  gate=next((x for x in traj if x['gateTime']>0),None)
  first=next(x for x in traj if x['released'] and x['bodyPenetrationMm']>0) if any(x['bodyPenetrationMm']>0 and x['released'] for x in traj)else None
  peak=max(traj[start-1:],key=lambda x:x['bodyPenetrationMm'])
  if got:
   assert t['rollArc']>t['rollOffset'] and abs(t['rollOffset']-.0016)<1e-6
   assert t['rollImpulse']>.085*9.81*t['fixedDelta'] and t['rollSpeed']<0 and t['rollReturning']>0
   assert any(z['basePoints'] and z['impulse']['y']>0 and z['fixedTime']==t['gateTime'] for z in read(r/'table.ndjson'))
   assert abs(gate['fixedTime']-t['gateTime']-t['fixedDelta'])<1e-6
  for k,x in dict(trigger=gate['frame']if got else None,pulse=t['rollingSteps'],priorY=t['rollSpeed'],angularArcMm=t['rollArc']*1000,
   impulse=t['rollImpulse'],release=start,first=first['frame']if first else None,peak=peak['frame'],peakMm=peak['bodyPenetrationMm'],
   endSpin=float(pair['spin'+arm]),endSpeed=float(pair['speed'+arm])).items():out[arm+k]=x
 out.update(firstDivergence=pair['firstDiff'],peakDelta=float(pair['delta']),sameTrigger=out['Atrigger']==out['Btrigger'])
 pairs.append(out)
print('pairs',len(pairs),'triggers',sum(bool(q['Atrigger'])for q in pairs),sum(q['Bpulse']for q in pairs),'unaligned',sum(not q['sameTrigger']for q in pairs))
for case in sorted({x['case']for x in pairs}):
 g=[x for x in pairs if x['case']==case]
 print(case,len(g),sum(q['Bpulse']for q in g),*[round(max(x[k]for x in g),6)for k in ('ApeakMm','BpeakMm','BendSpeed','BendSpin')],sum(x['peakDelta']>0 for x in g))
with (b/'pulse-check.csv').open('x',encoding='utf-8-sig',newline='')as f:
 w=csv.DictWriter(f,fieldnames=pairs[0]);w.writeheader();w.writerows(pairs)