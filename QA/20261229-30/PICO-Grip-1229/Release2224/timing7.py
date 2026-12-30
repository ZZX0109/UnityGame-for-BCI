from pathlib import Path
import json,sys,csv,math,statistics as st
p=Path(__file__).resolve().parent.parent
b=p/'r7Ten'
def read(f):return [json.loads(x) for x in f.read_text(encoding='utf-8-sig').splitlines()]
def save(file,rows):
 with (b/file).open('x',encoding='utf-8-sig',newline='') as f:
  w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
def rotation(x):
 q=x['rotation']
 return 2*(q['x']*q['y']-q['w']*q['z'])
def height(x):return 1000*(x['position']['y']-x['tableTopY'])
def edge(x):
 q=x['rotation']
 return height(x)-44.5*math.hypot(rotation(x),2*(q['y']*q['z']+q['x']*q['w']))
def key(x):return round(x['fixedTime'],6)
details=[];summary=[]
for row in csv.DictReader((b/'impacts.csv').open(encoding='utf-8-sig')):
 if row['case']not in ('ReverseOpen','RollOpen','TiltedRelease'):continue
 tag={k:row[k] for k in ('group','case','n','arm')}
 path=b/'daily'/row['group']/('Reference' if row['arm']=='A' else '')/'PicoGrip'/(row['case']+'-'+row['n'])
 ticks=read(path/'trace.ndjson')
 contact=read(path/'table.ndjson')
 event={}
 for c in contact:
  if not c['basePoints'] or not c['impulse']['y']:continue
  event.setdefault(key(c),[]).append(c)
 frames=[x for i,x in enumerate(ticks)if i+1>=int(row['release']) and (not i or ticks[i-1]['physicsStep']!=x['physicsStep'])]
 assert len({key(x)for x in frames})==len(frames)
 start=next(i for i,x in enumerate(frames)if key(x)in event)
 overlap=next(i for i,x in enumerate(frames)if x['bodyPenetrationMm']>0)
 peak=max(range(len(frames)),key=lambda i:frames[i]['bodyPenetrationMm'])
 assert frames[start]['frame']==int(row['firstImpulse']) and frames[peak]['physicsStep']==ticks[int(row['peakAt'])-1]['physicsStep']
 assert start>0 and overlap<=peak
 if start>=overlap:print('FAILED: no positive pre-contact interval',tag, start,overlap)
 def step(index):return frames[index]['physicsStep']
 def dt(from_,to):return step(to)-step(from_)
 def point(i):return event[key(frames[i])][0]
 entry=point(start)
 flips=sum(rotation(frames[i])*rotation(frames[i-1])<0 for i in range(start,peak+1))
 summary.append(dict(**tag,originalPrecontactGate=start<overlap,releaseStep=ticks[int(row['release'])-1]['physicsStep'],firstStep=step(start),touchStep=step(overlap),peakStep=step(peak),
  elapsed=step(start)-ticks[int(row['release'])-1]['physicsStep'],toTouch=dt(start,overlap),toPeak=dt(start,peak),flips=flips,entryNs=entry['impulse']['y'],minimumSeparation=entry['separationMm'],
  error=abs(entry['separationMm']-edge(frames[start-1])),edgeAfterImpulse=edge(frames[start]),bottomMin=min(height(x)for x in frames),centerAtPeak=height(frames[peak]),
  peak=frames[peak]['baseDepthMm'],peakResidual=abs(edge(frames[peak])+frames[peak]['baseDepthMm'])))
 for i,x in enumerate(frames):
  c=event.get(key(x),[])
  details.append(dict(**tag,sample=x['frame'],step=step(i),fromImpact=dt(start,i),center=height(x),edge=edge(x),baseDepth=x['baseDepthMm'],tilt=x['cupTiltDeg'],axisX=rotation(x),
   angularZ=x['spin']['z'],speedY=x['velocity']['y'],collisionCount=len(c),impulseY=sum(a['impulse']['y']for a in c),
   firstPointFromCenterMm=1000*(c[0]['point']['x']-x['position']['x'])if c else None,separation=c[0]['separationMm']if c else None))
assert len(summary)==60
for k in ('elapsed','toTouch','toPeak','flips','entryNs','minimumSeparation','error','edgeAfterImpulse','bottomMin','centerAtPeak','peak','peakResidual'):
 v=[x[k] for x in summary];print(k,min(v),max(v),'positive',sum(a>0 for a in v))
for x in details:
 if x['case']=='ReverseOpen'and x['n']=='9'and x['arm']=='B'and 8<=x['fromImpact']<=9:print(x)
save('impact-by-step.csv',details);save('timing.csv',summary)