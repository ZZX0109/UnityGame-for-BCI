# Reference geometry of PourTask.Build. Solid base radius 44.5 mm, height 4 mm.
# The disk envelope bounds the polygonal cylinder, not a replacement for PhysX.
from check_landing import *
batch=root/sys.argv[1]
with (batch/'paired.csv').open(encoding='utf-8-sig') as f:pairs=list(csv.DictReader(f))
results=[]
def geometry(r):
 q=r['rotation']
 n=sum(v*v for v in q.values())
 x,y,z,w=(q[c]/math.sqrt(n) for c in 'xyzw')
 ux,uy,uz=2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)
 assert uy>.5
 center=(r['position']['y']+.355)*1000
 radius=44.5*math.hypot(ux,uz)
 lowest=1e10
 for i in range(16):
  a=math.radians(22.5*i)
  along=ux*math.sin(a)+uz*math.cos(a)
  across=ux*math.cos(a)-uz*math.sin(a)
  lowest=min(lowest,center+4*uy+43.5*along-1.5*abs(along)-8.7*abs(across))
 return center,center-radius,lowest,math.degrees(math.atan2(ux,uy))
for r in pairs:
 for side in 'AB':
  path=batch/'daily'/('Reference' if side=='A' else '')/'PicoGrip'/(r['case']+'-'+r['trial'])
  assert digest(path/'synthetic-pair.jsonl')==r['sha']
  t=read(path/'trace.ndjson')
  peak=int(r[side+'_rigidFrame'])
  assert t[peak-1]['bodyPenetrationMm']==float(r[side+'_rigidMm'])
  table=[geometry(v) for v in t]
  center,disk,walls,tilt=table[peak-1]
  prior=next(i for i in range(peak-2,-1,-1) if t[i]['physicsStep']!=t[peak-1]['physicsStep'])
  results.append(dict(case=r['case'],trial=r['trial'],arm=side,peak=peak,bound=t[peak-1]['bound'],
   depthMm=t[peak-1]['bodyPenetrationMm'],signedBaseCenterMm=center,lowerDiskEnvelopeMm=disk,wallHeightMm=walls,
   signedRoll=tilt,previousFrame=prior+1,previousDiskMm=table[prior][1],previousRoll=table[prior][3],
   minWallMm=min(x[2] for x in table),lastBaseCenterMm=table[-1][0],lastDiskMm=table[-1][1]))
for case in sorted({r['case'] for r in results}):
 for arm in 'AB':
  g=[r for r in results if r['case']==case and r['arm']==arm]
  worst=max(g,key=lambda r:r['depthMm'])
  print(case,arm,round(min(x['minWallMm'] for x in g),5),round(max(abs(x['lastDiskMm']) for x in g),6),
    *[round(worst[k],5) for k in ['peak','depthMm','lowerDiskEnvelopeMm','previousRoll','signedRoll']])
output(batch,'wall-base.csv',results)
