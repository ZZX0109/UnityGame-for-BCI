from pathlib import Path
import os,json,collections
n=Path(os.environ['TEMP'])
def items(d,t):
 p=next((n/d/'archived/evidence/HOI').glob('input-'+t+'-*/events.ndjson'))
 with p.open(encoding="utf-8-sig") as f:
  for line in f:
   yield json.loads(line)
from Tools.DualTrack.common import table
from Tools.DualTrack.ledger import suite
import csv,sys,hashlib
out=n/'ClockReview'
def summarize(batch,task):
 cases=suite(n/batch/'results.xml')
 case=next(c for c in cases if c.endswith('.'+{'Die':'ContinuousDieRoll','CarryTray':'CarryByTwoHandles','Pen':'ContinuousPenWalk'}[task]))
 rows=list(r for r in items(batch,task) if r.get('kind') in ('input','skin','training','task','capture_cost'))
 q={r['step']:r for r in rows if r['kind']=='input'}
 obs={r['step']:r for r in rows if r['kind'] in ('task','training')}
 sample={(r['step'],r['hand'],r['digit']):r for r in rows if r['kind']=='skin' and r['id'] in (610,11,12)}
 changes={s:[] for s in ('leftTarget','rightTarget','leftHandControls20','rightHandControls20')}
 basis=[]
 for step,raw in q.items():
  if step-1 in q:
   for s in changes:
    if raw['input'][s]!=q[step-1]['input'][s]:changes[s].append(step)
  a=sample[step,1,0];b=sample[step,1,1]; info=obs[step]
  def stamp(data):return hashlib.sha256(json.dumps(data,sort_keys=True,separators=(',',':')).encode()).hexdigest()
  basis.append(dict(step=step,render=raw['render'],command=stamp([raw['input'][s] for s in changes]),skin=stamp([a['finger'],a['surface'],a['normal']]),right_mask=a['mask'],left_mask=sample[step,0,0]['mask'],right_thumb_mm=a['gap']*1000,right_index_mm=b['gap']*1000,right_min_vertex_mm=a['minimumFullSkinM']*1000,angle=info.get('angle',''),requests=info.get('requests',''),state=info.get('status') or info.get('phase'),reason=info.get('refusal','')))
 table(out/(batch+'-'+task+'.csv'),basis)
 final=basis[-1]
 moment=lambda test:next((r['step'] for r in basis if test(r)),None)
 row=dict(batch=batch,task=task,result=cases[case][0],first=q[min(q)]['step'],last=final['step'],frames=final['render']-basis[0]['render']+1,first_right_pose=next(iter(changes['rightTarget']),None),first_right_controls=next(iter(changes['rightHandControls20']),None),capture=next((r['step'] for r in rows if r['kind']=='capture_cost'),None),loss=moment(lambda r:'失去支撑' in r['state']),blocked_after_roll=moment(lambda r:r['reason']=='blocked_by_skin_or_missing_snapshot' and r['angle']>40),reset_after_turn=next((r['step'] for p,r in zip(basis,basis[1:]) if p['angle']!='' and p['angle']>1 and r['angle']==0 and r['reason']),None),end=final['state'],angle=final['angle'],xml=hashlib.sha256((n/batch/'results.xml').read_bytes()).hexdigest())
 print(batch,task,row['result'],row['first_right_controls'],row['capture'],row['loss'],row['reset_after_turn'],row['end'],row['angle'])
 return row
seen=[]
for batch in ['BFullPlay','BPlay2']+sys.argv[1:]:
 for k in ('CarryTray','Die','Pen'):
  if not (n/batch/'results.xml').exists() or not list((n/batch/'archived/evidence/HOI').glob('input-'+k+'-*/events.ndjson')):continue
  seen.append(summarize(batch,k))
table(out/'timing.csv',seen)
