from pathlib import Path
import json,csv,math,sys,statistics
base=Path(__file__).resolve().parent.parent
b=base/sys.argv[1]
out=[]
def angle(a,b):return math.degrees(2*math.acos(min(1,abs(sum(a[k]*b[k]for k in 'xyzw'))/math.sqrt(sum(v*v for v in a.values())*sum(v*v for v in b.values())))))
def lines(f):return [json.loads(x) for x in f.read_text(encoding='utf-8-sig').splitlines()]
def q95(values):return sorted(values)[math.ceil(.95*len(values))-1]
def save(name,data):
 with (b/name).open('x',encoding='utf-8-sig',newline='')as stream:
  writer=csv.DictWriter(stream,fieldnames=data[0]);writer.writeheader();writer.writerows(data)
for f in (b/'daily'/('ProbeSamePalm' if '--same' in sys.argv else 'ProbePalm51')).rglob('trace.ndjson'):
 case,n=f.parent.name.split('-')
 t=lines(f)
 start=next(x for x in t if x['bound'])
 stop=next(x for x in t if x['frame']>start['frame'] and not x['bound'])
 signal=318 if case=='Rotate' else 154
 g=t[start['frame']-1:signal]
 after=t[stop['frame']-1:]
 loaded=[x for x in g if x['frame']>=50]
 assert all(x['generation']==start['generation'] and x['bound'] for x in g)
 dist=max((x['position']['y']-start['position']['y'])*1000 for x in g)
 rotate=max(angle(x['rotation'],start['rotation'])for x in g)
 returned=angle(g[-1]['rotation'],start['rotation'])
 out.append(dict(case=case,n=int(n),arm='A' if 'Reference'in f.parts else 'B',binding=start['frame'],release=stop['frame'],normal=stop['released'],
   lag=(stop['frame']-signal)*1000/72,firstMotionMs=(stop['frame']-signal-1)*1000/72,early=stop['frame']<signal,score=any(x['success'] for x in t),rebound=any(x['bound']for x in after),
   maxTableOverlap=max(x['bodyPenetrationMm']for x in after),peakAt=max(after,key=lambda x:x['bodyPenetrationMm'])['frame'],
   rise=dist,turn=rotate,returned=returned,pass100mm=(dist>=100)if case=='Lift'else None,pass45deg=(rotate>=45 and returned<=5)if case=='Rotate'else None,
   sample95=q95([x['sampleUs']for x in loaded]),executor95=q95([x['executorUs']for x in loaded]),frameBytes=statistics.median(x['editorFrameBytes']for x in loaded)))
save('strict-motion.csv',out)
for arm in 'AB':
 g=[x for x in out if x['arm']==arm]
 print(arm,len(g),'normal/early/rebound/score/lift/turn',*[sum(bool(x[k])for x in g)for k in ('normal','early','rebound','score','pass100mm','pass45deg')])
 print('lag max',max(x['lag']for x in g),'p95 and gc med',*[round(statistics.median(x[k]for x in g),3)for k in ('sample95','executor95','frameBytes')])
 for case in sorted({x['case']for x in g}):
  a=[x for x in g if x['case']==case]
  print(case, 'max after',round(max(x['maxTableOverlap'] for x in a),6),'med',round(statistics.median(x['maxTableOverlap']for x in a),6))
