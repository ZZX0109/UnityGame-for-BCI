"""Measure edge-digit display clearance separately from actual grip and body motion."""
from pathlib import Path
import json,csv,statistics as st,sys,math,hashlib
p=Path(__file__).resolve().parent.parent
b=p/sys.argv[1]
def rows(name):return list(csv.DictReader((b/name).open(encoding='utf-8-sig')))
def read(f):return list(map(json.loads,f.read_text(encoding='utf-8-sig').splitlines()))
def save(name,out):
 with (b/name).open('x',encoding='utf-8-sig',newline='')as o:
  w=csv.DictWriter(o,fieldnames=out[0]);w.writeheader();w.writerows(out)
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def dist(a,c):return math.dist([a[k]for k in 'xyz'],[c[k]for k in 'xyz'])*1000
summary=[];details=[]
for x in rows('geometry8-trials.csv'):
 if x['arm']!='A':continue
 tag=dict(case=x['case'],trial=int(x['n']),side=x['side'])
 name=x['case']+'-'+x['n']
 path=b/'daily/ProbeP8Edge';a=path/'Reference/PicoGrip'/name;c=path/'PicoGrip'/name
 assert sha(a/'synthetic-pair.jsonl')==sha(c/'synthetic-pair.jsonl')
 assert sha(a/'cadence.txt')==sha(c/'cadence.txt')
 def geometry(d):return {(y['revision'],y['display']):y for y in read(d/x['skinFile'])}
 u=geometry(a);w=geometry(c)
 assert set(u)==set(w)
 start=int(x['start']);opening=int(x['open']);stop=int(x['release'])
 t=read(a/'trace.ndjson');v=read(c/'trace.ndjson')
 posKey='position'if x['side']=='Left'else 'secondPosition'
 rawKey=['mask','bound','other','released','owner','generation','secondGeneration','secondReleased','scoredRevision']
 gapKeys=['thumbMm','indexMm','middleMm','ringMm','littleMm']
 def delta(i,display):return max(abs(i-j)for i,j in zip(u[i,display]['minimumMm'],w[i,display]['minimumMm']))
 def body(i):return dist(t[i-1][posKey],v[i-1][posKey])
 frames=sorted(i for i,d in u if d)
 hold=[i for i in frames if start<=i<opening]
 assert hold and all(x[0]['frame']==x[1]['frame']for x in zip(t,v))
 def count(z):return sum(z[i,True]['wallMm']>0 or z[i,True]['tableMm']>0 for i in frames)
 def maxRawGap(i):return max(abs(t[i-1][q]-v[i-1][q])for q in gapKeys)
 info=dict(**tag,frames=len(frames),held=len(hold),wallOrTableA=count(u),wallOrTableB=count(w),
  maxPreRaw=max(delta(i,False)for i in frames if i<stop),maxPostRaw=max(delta(i,False)for i in frames if i>=stop),
  maxPreBody=max(body(i)for i in frames if i<stop),maxPostBody=max(body(i)for i in frames if i>=stop),
  maxPreRawGripLeftMm=max(maxRawGap(i)for i in frames if i<stop),
  firstRawDiff=next((i for i in frames if delta(i,False)>0),None),
  firstBodyDiff=next((i for i in frames if body(i)>0),None),
  sameDecisions=all(all(a[k]==b[k]for k in rawKey)for a,b in zip(t,v)),release=stop)
 for idx,k in enumerate(['thumb','index','middle','ring','little']):
  vals=[[z[i,True]['minimumMm'][idx]for i in hold]for z in [u,w]]
  assert all(abs(x)<99 for v0 in vals for x in v0)
  for arm,array in zip('AB',vals):
   info[k+arm+'Median']=st.median(array)
   info[k+arm+'Min']=min(array)
   info[k+arm+'Max']=max(array)
   info[k+arm+'Over4']=sum(r>=4 for r in array)
  info[k+'Improved']=sum(c<a for a,c in zip(*vals))
 summary.append(info)
 for i in frames:
  details.append(dict(**tag,slot=i,step=t[i-1]['physicsStep'],held=start<=i<opening,afterRelease=i>=stop,
   bodyMm=body(i),rawDeltaMm=delta(i,False),displayDeltaMm=delta(i,True),
   indexA=u[i,True]['minimumMm'][1],indexB=w[i,True]['minimumMm'][1],littleA=u[i,True]['minimumMm'][4],littleB=w[i,True]['minimumMm'][4]))
save('cap-pairs.csv',summary);save('cap-times.csv',details)
for side in ('Left','Right'):
 g=[r for r in summary if r['side']==side]
 print(side,len(g),'held',sum(r['held'] for r in g),'preRaw, postRaw, preBody, postBody, leftGrip',*[round(max(r[k]for r in g),6)for k in ('maxPreRaw','maxPostRaw','maxPreBody','maxPostBody','maxPreRawGripLeftMm')])
 for k in ['index','little']:
  print(k,'at least 4mm A, B, improved',*[sum(r[k+q]for r in g) for q in ('AOver4','BOver4','Improved')], 'min/max B',min(x[k+'BMin']for x in g),max(x[k+'BMax']for x in g))
assert all(x['wallOrTableA']==x['wallOrTableB']==0 and x['sameDecisions'] for x in summary)
