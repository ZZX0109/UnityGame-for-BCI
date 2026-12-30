"""Paired physical release analysis. Treat body, displayed transform and terminal record separately."""
from pathlib import Path
import json,sys,csv,statistics,hashlib,math,re,xml.etree.ElementTree as ET
p=Path(__file__).resolve().parent.parent
b=p/sys.argv[1];n=int(sys.argv[2])
sha=(b/'base.txt').read_text(encoding='utf-8-sig').strip()
assert not (b/'tracked.patch').read_bytes()
def read(f):return [json.loads(x)for x in f.read_text(encoding='utf-8-sig').splitlines()]
def dist(a,b):return 1000*math.dist(list(a.values()),list(b.values()))
def angle(a,b):return math.degrees(2*math.acos(min(1,abs(sum(a[k]*b[k]for k in 'xyzw'))/math.sqrt(sum(v*v for v in a.values())*sum(v*v for v in b.values())))))
def h(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def p95(z):return sorted(z)[math.ceil(len(z)*.95)-1]
def save(file,rows):
 with (b/file).open('x',encoding='utf-8-sig',newline='')as f:
  w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
root=ET.parse(b/'tests.xml').getroot()
print('XML',root.attrib.get('passed'),root.attrib.get('failed'))
data=[];pairs=[];snap=[];summary=[]
for candidate in sorted((b/'daily').glob('Probe*/PicoGrip/*/result.txt')):
 f=candidate.parent;study=f.parent.parent.name
 ref=f.parent.parent/'Reference'/'PicoGrip'/f.name
 case,index=f.name.split('-')
 source=h(f/'synthetic-pair.jsonl')
 baseline=[p/a/'daily/PicoGrip'/(case+'-1')/'synthetic-pair.jsonl' for a in ('visualV6','visualOpen5','motion3Repeat')]
 assert any(x.exists()and h(x)==source for x in baseline),case
 assert source==h(ref/'synthetic-pair.jsonl')
 order='AB'if (ref/'result.txt').stat().st_mtime_ns<candidate.stat().st_mtime_ns else 'BA'
 assert order==('AB' if int(index)%2 else 'BA')
 both=[]
 for arm,folder in [('A',ref),('B',f)]:
  verdict=(folder/'result.txt').read_text()
  opening=int(re.search(r' open=(\d+)',verdict)[1])
  t=read(folder/'trace.ndjson');e=read(folder/'executor.ndjson')
  stages=read(folder/'retire.ndjson')
  release=[x for x in e if x['object_id']==1 and x['terminal']=='Released' and x['accepted']]
  assert len(release)==1
  release=release[0]
  assert all(x['source']=='UNITY_SIMULATION' for x in e)
  assert all(x['frame']==i+1 and x['linearSpring']==1200 and x['protection']and abs(x['fixedDelta']-.02)<1e-6 for i,x in enumerate(t))
  series=[x for x in e if x['event_type']=='physics_step'and x['object_id']==1]
  assert all(abs(x['max_slip_m']-.08)<1e-6 and x['applied_force_limit_n']==40 and x['applied_torque_limit_nm']==6 for x in series)
  assert [x['stage'] for x in stages]==['before','cleared','disconnected','retired']
  st,cl,dis,r=stages
  assert cl['spring']==cl['damper']==cl['maximum']==0 and cl['free'] and dis['free'] and all(x['gravity']for x in stages)
  assert st['attached'] and cl['attached']
  start=next(x['frame'] for x in t if x['bound'])
  stop=next(x['frame'] for x in t if x['frame']>start and not x['bound'])
  held=t[start-1:opening]; before=t[stop-2]; drop=t[stop-1];free=t[stop-1:]
  assert stop==release['source_revision'] and drop['released']
  assert all(x['generation']==held[0]['generation'] for x in held)
  assert not any(x['hasJoint']for x in free)
  step=st['step']
  peak=max(free,key=lambda x:x['bodyPenetrationMm'])
  cadence=(folder/'cadence.txt').read_text()
  assert cadence==''.join(str(round((y['fixedTime']-x['fixedTime'])/.02))for x,y in zip(t,t[1:]))
  tags=dict(study=study,case=case,n=int(index),order=order,arm=arm)
  off=dict(**tags,sha=sha,source=source,orderHash=h(folder/'cadence.txt'),result=verdict.split('result=')[-1].strip(),
    begin=start,end=stop,lagBoundary=(stop-opening)*1000/72,lagMotion=(stop-opening-1)*1000/72,early=stop<=opening,normal=drop['released'],
    rebound=any(x['bound'] for x in free),wrongScore=any(x['success'] for x in t),otherLost=case=='BottleReturn' and any(not x['other']for x in t[60:opening]),
    releaseStep=step,firstUnboundStep=drop['physicsStep'],jointReconnected=not dis['attached'],
    beforeMm=dist(before['position'],st['body']['position']),initialDisplayMm=dist(st['body']['position'],st['screen']['position']),
    clearMm=dist(st['body']['position'],cl['body']['position']),detachMm=dist(cl['body']['position'],dis['body']['position']),
    destroyMm=dist(dis['body']['position'],r['body']['position']),terminalMm=dist(st['body']['position'],release['actual_position_m']),
    screenMm=dist(st['screen']['position'],release['actual_position_m']),terminalDeg=angle(st['body']['rotation'],release['actual_rotation_xyzw']),
    terminalSpeedDiff=dist(st['velocity'],r['velocity']),terminalSpinDiff=dist(st['spin'],r['spin'])/1000,
    postMm=dist(st['body']['position'],drop['position'])if step==drop['physicsStep'] else None,
    maxTable=peak['bodyPenetrationMm'],peakAt=peak['frame'],finalSpeed=dist(t[-1]['velocity'],dict(x=0,y=0,z=0)),maxWall=max(x['wallDepthMm'] for x in free),
    lift=max((x['position']['y']-held[0]['position']['y'])*1000 for x in held),turn=max(angle(x['rotation'],held[0]['rotation']) for x in held),
    back=angle(held[-1]['rotation'],held[0]['rotation']),sample95=p95([x['sampleUs']for x in t[50:]]),
    exec95=p95([x['executorUs']for x in t[50:]]),gc50=statistics.median(x['editorFrameBytes']for x in t[50:]))
  data.append(off)
  both.append((t,series,off))
  for x in t[stop-37:stop+36]:
   snap.append(dict(**tags,frame=x['frame'],relMs=(x['frame']-stop)*1000/72,step=x['physicsStep'],bound=x['bound'],joint=x['hasJoint'],mask=x['mask'],generation=x['generation'],bodyX=x['position']['x'],bodyY=x['position']['y'],bodyZ=x['position']['z'],screenY=x['rendered']['position']['y'],vy=x['velocity']['y'],spinZ=x['spin']['z'],overlap=x['bodyPenetrationMm']))
 (a,ae,am),(c,ce,cm)=both
 assert am['orderHash']==cm['orderHash']and [x['source_revision']for x in ae]==[x['source_revision']for x in ce]
 assert am['end']==cm['end']
 keys=('mask','generation','bound','other','released','scoredRevision')
 same=all(all(x[k]==y[k]for k in keys) for x,y in zip(a,c))
 pmax=lambda s,e:max(dist(x['position'],y['position'])for x,y in zip(a[s:e],c[s:e]))
 pairs.append(dict(case=case,n=int(index),study=study,order=order,source=source,matchingCadence=True,matchingConsumed=True,
   sameDecisions=same,preDeltaMm=pmax(0,stop-1),freeDeltaMm=pmax(stop-1,None),At=am['terminalMm'],Bt=cm['terminalMm'],
   Amax=am['maxTable'],Bmax=cm['maxTable'],deeper=cm['maxTable']>am['maxTable']))
for study,case in sorted(set((x['study'],x['case'])for x in data)):
 for arm in ('A','B'):
  g=[x for x in data if (x['study'],x['case'],x['arm'])==(study,case,arm)]
  assert sorted(x['n'] for x in g)==list(range(1,n+1)),(case,len(g))
  row=dict(study=study,case=case,arm=arm,n=len(g),phases=len({x['orderHash'] for x in g}))
  for k in ('early','normal','rebound','wrongScore','otherLost'):row[k]=sum(x[k]for x in g)
  for k in ('beforeMm','initialDisplayMm','clearMm','detachMm','destroyMm','terminalMm','screenMm','terminalDeg','terminalSpeedDiff','terminalSpinDiff','postMm','maxTable','maxWall','lift','turn','back','lagMotion','sample95','exec95','gc50'):
   z=[x[k]for x in g if x[k]!=None]
   for op in (min,max,statistics.median):row[k+op.__name__]=op(z)if z else None
  row['strictLift']=sum(x['lift']>=100 for x in g)
  row['strictTurn']=sum(x['turn']>=45 and x['back']<=5 for x in g)
  summary.append(row)
  print(case,arm,*[round(row[k]or 0,6) for k in ('clearMmmax','detachMmmax','destroyMmmax','terminalMmmax','terminalDegmax','postMmmax','maxTablemax','maxTablemedian')])
save('release.csv',data);save('release-pairs.csv',pairs);save('release-summary.csv',summary);save('release-windows.csv',snap)
