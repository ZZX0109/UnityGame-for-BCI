"""Recompare only equal profiles, matched chronological inputs & command cadence. Do not count the first three as additional independent pairs."""
from pathlib import Path
import collections as co,math,statistics as st,json,csv,hashlib,sys
y=Path(__file__).resolve().parent
p=y.parent
source='df67beeeb68dedf63f0adcae677686088d35defc'
def rows(f):
 with f.open(encoding='utf-8-sig',newline='') as stream:return list(csv.DictReader(stream))
def read(f):return list(map(json.loads,f.read_text(encoding='utf-8-sig').splitlines()))
def save(path,r):
 with path.open('x',encoding='utf-8-sig',newline='')as stream:
  writer=csv.DictWriter(stream,fieldnames=r[0]);writer.writeheader();writer.writerows(r)
def dist(x,z):return math.dist(list(x.values()),list(z.values()))*1000
def collect(tag):
 b=p/tag
 out={}
 for row in rows(b/'check.csv'):
  assert source==row['sha']
  parent=b/'daily'/('Probe'+row['study'])
  if row['arm']=='A':parent=parent/'Reference'
  out[row['case'],row['trial'],row['arm']]=row,parent/'PicoGrip'/(row['case']+'-'+row['trial'])
 return out
def compare(left,right,group,case,n,arm,segment=False):
 a,pa=left; b,pb=right
 assert all(a[k]==b[k]for k in ('source','cadence','ms','palm','release','order'))
 for name in ('synthetic-pair.jsonl','cadence.txt'):assert (pa/name).read_bytes()==(pb/name).read_bytes()
 t=read(pa/'trace.ndjson');u=read(pb/'trace.ndjson')
 assert len(t)==len(u)
 release=int(a['end'])
 assert all(x['frame']==z['frame'] and x['physicsStep']==z['physicsStep'] for x,z in zip(t,u))
 def changes(fields):return next((x['frame']for x,z in zip(t,u)if any(x[k]!=z[k]for k in fields)),None)
 assert not changes(('releaseOption','palmOption','protection','linearSpring','ccd','fixedDelta'))
 if not segment:assert not changes(('distalMask',))
 body=[dist(x['position'],z['position'])for x,z in zip(t,u)]
 depth=[abs(x['bodyPenetrationMm']-z['bodyPenetrationMm'])for x,z in zip(t,u)]
 frame=body.index(max(body))+1
 ret=dict(study=group,case=case,n=n,arm=arm,release=int(a['release']=='True'),palm=int(a['palm']=='True'),rate=a['ms'],
   sameEnd=release==int(b['end']),end=release,endOther=b['end'],firstState=changes(('bound','other','released','mask','owner','generation','scoredRevision')),
   firstTarget=changes(('goal','desiredRotation')),firstBody=changes(('position','rotation')),firstSpeed=changes(('velocity','spin')),
   preBodyMaxMm=max(body[:release-1]),atEndMm=body[release-1],postMaxMm=max(body[release-1:]),maxAt=frame,
   maxDepthDelta=max(depth),firstDepth=changes(('bodyPenetrationMm',)),peakA=float(a['table']),peakB=float(b['table']),
   peakDelta=abs(float(a['table'])-float(b['table'])),source=a['source'],cadence=a['cadence'])
 if segment:
  for x,z,db,dd in zip(t,u,body,depth):
   i=x['frame']
   if min(abs(i-k)for k in [release,frame])<=36:
    values=dict(case=case,n=n,slot=i,step=x['physicsStep'],offsetReleaseMs=(i-release)*1000/72,rawIndexA=x['indexMm'],rawIndexB=z['indexMm'],
      end=release,bound=x['bound'],differentGoal=x['goal']!=z['goal'],bodyDeltaMm=db,velocityDeltaMps=dist(x['velocity'],z['velocity'])/1000,
      depthA=x['bodyPenetrationMm'],depthB=z['bodyPenetrationMm'],depthDiff=dd)
    for sign,row in zip('AB',(x,z)):
     for axis in 'xyz':values[sign+axis+'Mm']=row['position'][axis]*1000
    frames.append(values)
 return ret
def summarize(r):
 for group in sorted({x['study']for x in r}):
  for arm in sorted({x['arm']for x in r if x['study']==group}):
   s=[x for x in r if x['study']==group and x['arm']==arm]
   print(group,arm,len(s),'state,goal,body',*[sum(x[k]!=None for x in s)for k in ('firstState','firstTarget','firstBody')],
     'pre/end/max/depth',*[round(max(x[k]for x in s),7)for k in ('preBodyMaxMm','atEndMm','postMaxMm','peakDelta')])
mode=sys.argv[1];results=[];frames=[]
assert mode in ('edge','guard')
start=collect(mode+'8Prod3');ten=collect(mode+'8Prod10')
for (case,n,arm),left in sorted(start.items()):results.append(compare(left,ten[case,n,arm],mode+'-repeat',case,n,arm))
if mode=='edge':
 for (case,n,arm),left in sorted(ten.items()):
  if arm=='A':results.append(compare(left,ten[case,n,'B'],'edge-compare',case,n,'AB',True))
 save(y/'edge-release-window.csv',frames)
save(y/(mode+'-repeats.csv'),results)
summarize(results)