from pathlib import Path
import math,json,csv,sys,statistics
base=Path(__file__).resolve().parent.parent
b=base/sys.argv[1]
probe=next((b/'daily').glob('Probe*'))
def read(f):return [json.loads(x)for x in f.read_text(encoding='utf-8-sig').splitlines()]
def dist(x,y):return math.dist(list(x.values()),list(y.values()))*1000
def save(f,items):
 with (b/f).open('x',encoding='utf-8-sig',newline='')as f:
  w=csv.DictWriter(f,fieldnames=items[0]);w.writeheader();w.writerows(items)
def median(v):return statistics.median(v)
out=[];pairs=[]
for f in (probe/'PicoGrip').glob('*/result.txt'):
 tag=f.parent.name; c,n=tag.split('-')
 stages=[]
 for arm,path in [('A',probe/'Reference'/'PicoGrip'/tag),('B',f.parent)]:
  t=read(path/'trace.ndjson')
  e=read(path/'executor.ndjson')
  r=read(path/'skin.ndjson')
  z={(x['revision'],x['display']):x for x in r}
  start=next(x['frame'] for x in t if x['bound'])
  stop=next(x['frame']for x in t if x['frame']>start and not x['bound'])
  opening=stop-4
  assert opening in (154,318)
  for phase,lo,hi in [('hold',start,opening),('open',opening,stop+1),('free',stop+1,len(t)+1)]:
   a=[v for v in r if lo<=v['revision']<hi and v['display']]
   if not a:continue
   worst=min(a,key=lambda x:x['minEnvelopeMm'])
   excursion=max(a,key=lambda x:x['wallMm'])
   def strongest(x):return min(x['minimumMm'][1:5])
   def unsupported(x):return x['minimumMm'][0]>=4 or strongest(x)>=4
   out.append(dict(case=c,n=n,arm=arm,phase=phase,count=len(a),emptyFrames=sum(unsupported(x)for x in a),wallFrames=sum(x['inside']>0 for x in a),
    wallMax=excursion['wallMm'],wallCountMax=max(x['inside']for x in a),wallFirst=next((x['revision']for x in a if x['inside']>0),None),wallWorst=excursion['revision'],wallBone=excursion.get('deepestBone'),minEnvelope=worst['minEnvelopeMm'],minRev=worst['revision'],minBone=worst.get('nearestBone'),cavity=max(x['cavity']for x in a),tableMax=max(x['tableMm']for x in a),
    thumbMed=median(x['minimumMm'][0]for x in a),thumbMax=max(x['minimumMm'][0]for x in a),indexMed=median(x['minimumMm'][1]for x in a),supportMax=max(strongest(x)for x in a),
    errorMm=max(x['boneErrorMm']for x in r),altMm=max(x['alternateErrorMm']for x in r)))
  stages.append((t,z))
 (a,sa),(d,sd)=stages
 assert list(sa)==list(sd) and len(a)==len(d)
 for phase,lo,hi in [('hold',start,opening),('open',opening,stop+1),('free',stop+1,len(t)+1)]:
  frames=range(lo,hi)
  gap=[abs(sa[k,False]['minEnvelopeMm']-sd[k,False]['minEnvelopeMm'])for k in frames if(k,False)in sa]
  delta=[dist(a[k-1]['position'],d[k-1]['position'])for k in frames]
  pairs.append(dict(case=c,n=n,phase=phase,positionMm=max(delta),positionAt=lo+delta.index(max(delta)),preSkinMm=max(gap),maxGapDiff=max(abs(a[k-1][j]-d[k-1][j]) for k in frames for j in ('thumbMm','indexMm','middleMm','ringMm','littleMm')),tableOverlapDiff=max(abs(a[k-1]['bodyPenetrationMm']-d[k-1]['bodyPenetrationMm'])for k in frames)))
for phase in ('hold','open','free'):
 g=[x for x in pairs if x['phase']==phase]
 print(phase,'delta',[round(max(x[k]for x in g),7)for k in ('positionMm','preSkinMm','maxGapDiff','tableOverlapDiff')])
 for arm in ('A','B'):
  a=[x for x in out if x['phase']==phase and x['arm']==arm]
  print(arm,'frames/inWall/noSupport',*[sum(x[k]for x in a)for k in ('count','wallFrames','emptyFrames')],'depth,vertices,cavity,table,thumbMax,supportMax',*[round(max(x[k] for x in a),4)for k in ('wallMax','wallCountMax','cavity','tableMax','thumbMax','supportMax')],'worst', min(a,key=lambda x:x['minEnvelope'])['minBone'],round(min(x['minEnvelope']for x in a),4),'thumb/index median',*[round(median(x[k] for x in a),4)for k in ('thumbMed','indexMed')])
save('geometry.csv',out);save('geometry-delta.csv',pairs)