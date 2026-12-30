"""Attribute the first observed difference, impulses and rolling feedback to the free body only."""
from pathlib import Path
import json,sys,csv,math,collections as co
p=Path(__file__).resolve().parent.parent
b=p/sys.argv[1]
def rows(f):return list(csv.DictReader((b/f).open(encoding='utf-8-sig')))
def load(f):return [json.loads(x) for x in f.read_text(encoding='utf-8-sig').splitlines()]
def save(name,r):
 with (b/name).open('x',encoding='utf-8-sig',newline='')as o:
  w=csv.DictWriter(o,fieldnames=r[0]);w.writeheader();w.writerows(r)
def pos(x):return [x[k]for k in 'xyz']
def axis(x):
 q=x['rotation']
 return 2*(q['x']*q['y']-q['w']*q['z'])
trials=[];frames=[];pairs=[]
for trial in rows('release-pairs.csv'):
 name=trial['case']+'-'+trial['n']
 root=b/'daily'/trial['study']
 group=[]
 for arm in 'AB':
  tag=dict(case=trial['case'],n=trial['n'],arm=arm)
  f=root/('Reference' if arm=='A'else '')/'PicoGrip'/name
  t=load(f/'trace.ndjson');table=load(f/'table.ndjson');manifold=load(f/'manifold.ndjson')
  byhit=co.defaultdict(list);events=co.defaultdict(list)
  for x in manifold:byhit[x['hit']].append(x)
  for j,x in enumerate(table):
   m=byhit[j]
   assert len(m)==x['count']and sum(y['disc']for y in m)==x['basePoints']
   assert abs(min(k['separationMm']for k in m)-x['separationMm'])<.00001
   if x['basePoints']and x['impulse']['y']>0:events[round(x['fixedTime'],6)].append((x,m))
  assert all(x['releaseOption'] and not x['palmOption']and abs(x['fixedDelta']-.02)<1e-6 and x['rollingRate']==(0 if arm=='A' else 6)for x in t)
  release=next(x for x in t if x['released'])['frame']
  assert not any(x['rollingSteps']for x in t[:release])
  got=next((x['frame']for x in t if x['rollingSteps']),None)
  anyStep=0;flips=0;prev=None;first=None;prevAxis=None;last=None
  for x in t[release-1:]:
   if prev==x['physicsStep']:continue
   assert prev is None or x['physicsStep']==prev+1
   prev=x['physicsStep'];at=x['fixedTime']
   hits=events[round(at,6)]
   current=axis(x)
   if hits and first is None:first=x['frame']
   if first is not None and prevAxis is not None and prevAxis*current<0:flips+=1
   prevAxis=current
   count=x['rollingSteps']-anyStep
   if count:
    assert count==1 and arm=='B' and not x['bound'] and not x['hasJoint']
    assert events[round(at-x['fixedDelta'],6)],(name,at,prev)
   anyStep=x['rollingSteps']
   points=[pt['point']['x']*1000-x['position']['x']*1000 for _,m in hits for pt in m if pt['disc']]
   last=dict(**tag,frame=x['frame'],step=prev,delta=x['frame']-release,rollStep=count,impulseY=sum(a['impulse']['y']for a,_ in hits),
    contactXMin=min(points,default=None),contactXMax=max(points,default=None),contactCount=len(points),axisX=current,omegaZ=x['spin']['z'],
    bodyY=1000*(x['position']['y']-x['tableTopY']),overlap=x['bodyPenetrationMm'],speedY=x['velocity']['y'])
   frames.append(last)
  q=t[release-1:];peak=max(q,key=lambda x:x['bodyPenetrationMm'])
  assert first and (not got or got>first)
  assert anyStep==t[-1]['rollingSteps']
  g=dict(**tag,release=release,firstImpulse=first,torqueFirst=got,torqueCount=anyStep,maxAcceleration=t[-1]['peakAcceleration'],flips=flips,
   peak=peak['bodyPenetrationMm'],peakAt=peak['frame'],lastDepth=t[-1]['bodyPenetrationMm'],lastHeight=last['bodyY'],
   speedEnd=math.hypot(*pos(t[-1]['velocity'])),spinEnd=math.hypot(*pos(t[-1]['spin'])),endTilt=t[-1]['cupTiltDeg'],
   peakTilt=max(x['cupTiltDeg']for x in q),driftMm=math.dist(pos(q[0]['position'])[::2],pos(q[-1]['position'])[::2])*1000)
  trials.append(g);group.append((g,t))
 (a,x),(c,z)=group
 firstDiff=next((i+1 for i,(q,u) in enumerate(zip(x,z)) if q['position']!=u['position'] or q['rotation']!=u['rotation']),None)
 pairs.append(dict(case=a['case'],n=a['n'],firstDiff=firstDiff,identicalUntilImpulse=firstDiff is None or firstDiff>min(a['firstImpulse'],c['firstImpulse']),
  releaseAligned=a['release']==c['release'],A=a['peak'],B=c['peak'],delta=c['peak']-a['peak'],torque=c['torqueCount'],angleDelta=c['peakTilt']-a['peakTilt'],
  driftDelta=c['driftMm']-a['driftMm'],speedA=a['speedEnd'],speedB=c['speedEnd'],spinA=a['spinEnd'],spinB=c['spinEnd']))
for case in sorted(set(x['case']for x in pairs)):
 g=[x for x in pairs if x['case']==case]
 print(case,len(g),*[round(max(x[k]for x in g),5)for k in ('A','B','speedB','spinB')],sum(x['delta']>0 for x in g),sum(not x['identicalUntilImpulse']for x in g))
save('roll-trials.csv',trials);save('roll-steps.csv',frames);save('roll-pairs.csv',pairs)