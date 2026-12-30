from pathlib import Path
import json,csv,hashlib
here=Path(__file__).resolve().parent
base=here.parent/'firm10V6'
with (base/'verified/firm.csv').open(encoding='utf-8-sig')as f:pairs=list(csv.DictReader(f))
def write(name,rows):
 with (here/name).open('x',encoding='utf-8-sig',newline='')as f:
  w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
shots=[]
out=[]
for row in pairs:
 if row['case'] not in ('ReverseOpen','RollOpen','TiltedRelease'):continue
 src=base/'daily/ProbeFirm'/('Reference' if row['arm']=='A' else '')/'PicoGrip'/(row['case']+'-'+row['n'])
 assert hashlib.sha256((src/'synthetic-pair.jsonl').read_bytes()).hexdigest()==row['source']
 t=[json.loads(x)for x in (src/'trace.ndjson').read_text(encoding='utf-8-sig').splitlines()]
 assert all(x['frame']==i+1 for i,x in enumerate(t))
 end=int(row['endSample'])-1
 assert t[end]['released'] and t[end-1]['bound'] and row['normal']=='True'
 first=next(i for i in range(end,len(t)) if t[i]['bodyPenetrationMm']>0)
 peak=max(range(end,len(t)),key=lambda i:t[i]['bodyPenetrationMm'])
 assert t[peak]['bodyPenetrationMm']==float(row['maxDepth'])
 key=dict(case=row['case'],n=row['n'],arm=row['arm'],source=row['source'])
 for i in range(first-36,first+37):
  cur=t[i]
  shots.append(dict(**key,stamp=cur['frame'],relativeMs=(i-first)*1000/72,physicsStep=cur['physicsStep'],held=cur['bound'],drive=cur['drive'],baseYmm=cur['position']['y']*1000,tiltDeg=cur['cupTiltDeg'],overlapMm=cur['bodyPenetrationMm'],score=cur['success']))
 phase=''.join(str(t[i]['physicsStep']-t[i-1]['physicsStep']) for i in range(end-35,end+1))
 assert len(phase)==36 and set(phase)<=set('01')
 out.append(dict(**key,release=end+1,releasePhase='p'+phase,tiltAtRelease=t[end]['cupTiltDeg'],yAtRelease=t[end]['position']['y']*1000,
 firstOverlap=first+1,firstDepth=t[first]['bodyPenetrationMm'],peakSample=peak+1,depth=t[peak]['bodyPenetrationMm'],fixedStepsToPeak=t[peak]['physicsStep']-t[end]['physicsStep']))
assert len(out)==60 and len(shots)==60*73
match=[]
for a in out:
 if a['arm']!='A':continue
 for b in out:
  if b['arm']!='B' or b['case']!=a['case'] or b['releasePhase']!=a['releasePhase']:continue
  assert a['source']==b['source']
  match.append(dict(case=a['case'],A=a['n'],B=b['n'],originalPair=a['n']==b['n'],phase=a['releasePhase'],aDepth=a['depth'],bDepth=b['depth']))
for k in ('ReverseOpen','RollOpen','TiltedRelease'):
 same=[x for x in match if x['case']==k]
 print(k,len(same),sum(x['originalPair'] for x in same))
 for r in out:
  if r['case']==k and (r['n']=='5' or r['depth']>.5):print(r['n'],r['arm'],r['firstOverlap'],r['firstDepth'],r['peakSample'],r['depth'])
write('landing6.csv',out)
write('landing6-first.csv',shots)
if match:write('matching-cadence6.csv',match)
