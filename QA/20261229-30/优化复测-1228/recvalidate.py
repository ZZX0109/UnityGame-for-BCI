from pathlib import Path
import json,sys,csv,collections,hashlib
w=csv.writer(sys.stdout,lineterminator='\n')
w.writerow('run case frames steps skin velocities schema badRows'.split())
for run in sys.argv[1:]:
 for p in sorted(Path(run+'-pinch').glob('exchange-*/events.ndjson')):
  seen=set();hist={};schema=set();skin=velocity=bad=frames=steps=0
  targets=None
  for line in p.open(encoding='utf-8-sig'):
   r=json.loads(line); k=r.get('kind')
   if k not in ('input','skin','render'):continue
   schema.add((k,tuple(r)))
   if k=='render':frames+=1;continue
   if k=='input':
    if targets is not None and len(seen)!=10*len(targets):bad+=1
    targets=r['targets'];step=r['step'];seen.clear();steps+=1;continue
   skin+=1;key=r['id'],r['hand'],r['digit']
   if r['step']!=step or key in seen or r['id'] not in targets or r['basis']!='deformed_mesh':bad+=1
   seen.add(key)
   ok=r['held'] and r['valid'] and r['mask']&(1<<r['digit']) and -.00200001<=r['gap']<=.00400001
   last=hist.get(key)
   vel=bool(ok and last and all(r[j]==last[j] for j in ('generation','vertex','epoch')) and last['revision']<r['revision'] and last['step']+1==step and 0<r['stamp']-last['stamp']<.1)
   if vel!=r['velocityValid'] or (not vel and r['tangentMps']!=0) or (not r['held'] and r['generation']!=0):bad+=1
   hist[key]=r if ok else None
   velocity+=vel
  if targets is None or len(seen)!=10*len(targets):bad+=1
  w.writerow([run,p.parent.name,frames,steps,skin,velocity,hashlib.sha256(str(sorted(schema)).encode()).hexdigest()[:12],bad])

