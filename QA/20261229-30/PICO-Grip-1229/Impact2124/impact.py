"""Offline diagnostics. Reference and candidate stay separate, even on assertion failures."""
from pathlib import Path
import csv,json,sys,math,hashlib,statistics,collections,re
import xml.etree.ElementTree as ET
base=Path(__file__).resolve().parent.parent
b=base/sys.argv[1]
runs=int(sys.argv[2])
xml=ET.parse(b/'tests.xml').getroot()
sha=(b/'base.txt').read_text(encoding='utf-8-sig').strip()
assert not (b/'tracked.patch').read_bytes()
def write(file,rows):
 with (b/file).open('x',encoding='utf-8-sig',newline='')as f:
  w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
def read(f):return [json.loads(x)for x in f.read_text(encoding='utf-8-sig').splitlines()]
def digest(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def norm(v):return math.sqrt(sum(k*k for k in v.values()))
def distance(a,b):return math.dist(list(a.values()),list(b.values()))
data=[];snap=[];pairs=[];summary=[]
def first(rows,prop):return next((x for x in rows if prop(x)),None)
def extract(group,case,n,h,f):
 t=read(f/'trace.ndjson')
 e=read(f/'executor.ndjson')
 coll=read(f/'table.ndjson')
 assert all(k['source']=='UNITY_SIMULATION'for k in e)
 assert all(t[i]['frame']==i+1 and abs(t[i]['fixedDelta']-.02)<1e-7 and t[i]['protection'] and t[i]['ccd']=='ContinuousSpeculative' for i in range(len(t)))
 assert all(x['bodyPenetrationMm']==max(x['baseDepthMm'],x['wallDepthMm']) for x in t)
 source=digest(f/'synthetic-pair.jsonl')
 assert source==digest(base/'phase10V6/daily/ProbeCadence/PicoGrip'/(case+'-1')/'synthetic-pair.jsonl'),(case,n)
 hits=collections.defaultdict(list)
 for hit in coll:
  hits[round(hit['fixedTime'],6)].append(hit)
 info=(f/'result.txt').read_text()
 openAt=int(re.search('open=(\\d+)',info)[1])
 start=next(i for i,x in enumerate(t)if x['bound'])
 stop=next(i for i in range(start+1,len(t))if not t[i]['bound'])
 history=[r['source_revision']for r in e if r['event_type']=='physics_step' and r['object_id']==1]
 assert history
 free=t[stop:]; rel=t[stop]
 tag=dict(group=group,case=case,n=n,arm=h)
 def contacts(x):return hits[round(x['fixedTime'],6)]
 def impulse(x,part):return sum(a['impulse']['y']for a in contacts(x)if a[part]>0)
 def touched(x):return any(norm(a['impulse'])>0 for a in contacts(x))
 def height(x):return 1000*(x['position']['y']-x['tableTopY'])
 def gap(x):return height(x)-44.5*math.sin(math.radians(x['cupTiltDeg']))
 peak=max(free,key=lambda x:x['bodyPenetrationMm'])
 force=first(free,touched)
 inside=first(free,lambda x:x['bodyPenetrationMm']>0)
 assert force,tag
 impact=force['frame']
 s={round(x['fixedTime'],6) for x in free}
 stamps=[a for a in coll if round(a['fixedTime'],6)in s]
 trueRelease=rel['released'] and any(x['event_type']=='command' and x['object_id']==1 and x['terminal']=='Released' and x['accepted'] for x in e)
 row=dict(**tag,input=source,sourceSha=sha,cadence=digest(f/'cadence.txt'),result=info.split('result=')[-1].strip(),
  K=rel['linearSpring'],bind=start+1,release=stop+1,early=stop<openAt,normal=trueRelease,lag=(stop-openAt)*1000/72,
  rebound=any(x['bound']for x in free),falseScore=any(x['success']for x in t),
  firstImpulse=impact,baseFirstNs=impulse(force,'basePoints'),wallFirstNs=impulse(force,'wallPoints'),
  firstPos=inside['frame']if inside else None,firstMm=inside['bodyPenetrationMm']if inside else 0,
  peakAt=peak['frame'],peakMm=peak['bodyPenetrationMm'],peakBase=peak['baseDepthMm'],maxWall=max(x['wallDepthMm']for x in free),
  yAtPeak=height(peak),gapAtPeak=gap(peak),peakTilt=peak['cupTiltDeg'],lastGap=gap(t[-1]),lastTilt=t[-1]['cupTiltDeg'],
  lastSpeed=norm(t[-1]['velocity']),lastSpin=norm(t[-1]['spin']),maxSpin=max(norm(x['spin'])for x in free),
  wallHits=sum(x['wallPoints']>0 for x in stamps),wallImpulses=sum(x['wallPoints']>0 and norm(x['impulse'])>0 for x in stamps),
  peakBaseNs=max([abs(x['impulse']['y'])for x in stamps if x['basePoints']]+[0]),maxWallNs=max([abs(x['impulse']['y'])for x in stamps if x['wallPoints']]+[0]))
 data.append(row)
 for x in t[max(0,impact-37):impact+36]:
  c=contacts(x)
  snap.append(dict(**tag,sample=x['frame'],physics=x['physicsStep'],relativeMs=(x['frame']-impact)*1000/72,bound=x['bound'],
     baseMm=x['baseDepthMm'],wallMm=x['wallDepthMm'],yMm=height(x),gapMm=gap(x),tilt=x['cupTiltDeg'],vy=x['velocity']['y'],wz=x['spin']['z'],
     baseNs=impulse(x,'basePoints'),wallNs=impulse(x,'wallPoints'),basePoints=sum(a['basePoints'] for a in c),
     wallPoints=sum(a['wallPoints']for a in c),baseSeparationMm=min((a['separationMm']for a in c if a['basePoints']),default=None)))
 return row,rel,history
for root in sorted((b/'daily').glob('Probe*')):
 for f in sorted((root/'PicoGrip').glob('*/result.txt')):
  case,n=f.parent.name.split('-')
  old=root/'Reference/PicoGrip'/f.parent.name
  assert ((old/'result.txt').stat().st_mtime_ns<f.stat().st_mtime_ns)==(int(n)%2==1)
  a,x,l=extract(root.name,case,int(n),'A',old)
  c,y,r=extract(root.name,case,int(n),'B',f.parent)
  assert a['input']==c['input'] and a['cadence']==c['cadence'] and l==r
  pairs.append(dict(group=root.name,case=case,n=n,releasePosDeltaMm=distance(x['position'],y['position'])*1000,
    rotDelta=distance(x['rotation'],y['rotation']),speedDelta=distance(x['velocity'],y['velocity']),spinDelta=distance(x['spin'],y['spin']),
    A=a['peakMm'],B=c['peakMm'],delta=c['peakMm']-a['peakMm'],later=c['firstImpulse']-a['firstImpulse']))
for k,name in sorted(set((r['group'],r['case'])for r in pairs)):
 sub=[r for r in pairs if r['group']==k and r['case']==name]
 assert len(sub)==runs,(k,name,len(sub))
 stats=dict(group=k,case=name,pairs=runs,deeper=sum(r['delta']>0 for r in sub),differentStart=sum(max(r[v]for v in ('releasePosDeltaMm','rotDelta','speedDelta','spinDelta'))>0 for r in sub))
 for h in 'AB':
  q=[r for r in data if r['arm']==h and r['group']==k and r['case']==name]
  for field in ('peakMm','maxWall','maxWallNs','wallHits','wallImpulses','firstMm','peakBaseNs','lastGap','lastTilt','lastSpeed','lastSpin','maxSpin'):
   vals=[r[field]for r in q]
   for agg in (min,max,statistics.median):
    stats[h+agg.__name__+field]=agg(vals)
  stats[h+'fail']=sum(not r['normal'] or r['early'] or r['result']!='ok' or r['rebound'] or r['falseScore']for r in q)
 summary.append(stats)
 print(k,name, 'max/med',*[round(stats[h+field],5)for h in 'AB'for field in ('maxpeakMm','medianpeakMm')], 'deeper',stats['deeper'],'start',stats['differentStart'],'fail',stats['Afail'],stats['Bfail'])
print('trials',len(data),'NUnit',xml.get('passed'),xml.get('failed'),'wall impulses',sum(x['wallImpulses']for x in data))
assert len(data)==2*runs*int(xml.get('total'))
write('impacts.csv',data);write('impact-windows.csv',snap);write('impact-pairs.csv',pairs);write('impact-summary.csv',summary)
