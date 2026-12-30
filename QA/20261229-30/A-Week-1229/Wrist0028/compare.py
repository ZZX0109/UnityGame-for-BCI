from pathlib import Path
import csv,json,sys,math,statistics,xml.etree.ElementTree as ET
w=Path(__file__).resolve().parent
output=w/sys.argv[1]
def quant(s,q):return sorted(s)[math.ceil(len(s)*q)-1]
rows=[]
for label in sys.argv[2:]:
 d=w/label
 sha=(d/'base.txt').read_text(encoding='utf-8-sig').strip()
 root=ET.parse(d/'tests.xml').getroot()
 for task in ('adl','free'):
  f=next(d.glob(task+'-*/events.ndjson'))
  samples={};ix=[];vectors={}
  with f.open(encoding='utf-8-sig') as source:
   for line in source:
    if '"kind":"input"'in line:
     x=json.loads(line)
     assert x['source']=='SyntheticDesktop'
     ix.append(x)
    elif '"kind":"skin"' in line and '"id":601,"hand":0' in line:
     x=json.loads(line);key=x['step']
     samples[key,x['digit']]=x
     if x['digit']==0:vectors[key]=x
  inputs=[x['step'] for x in ix]
  assert set(inputs)==set(vectors)
  p=inputs[-1]
  def dot(k):
   return sum(samples[k,0]['normal'][axis]*samples[k,1]['normal'][axis]for axis in 'xyz')
  def distance(x,y):return math.dist(list(x.values()),list(y.values()))*1000
  def gap(step,digit):return samples[step,digit]['gap']*1000
  near=min(inputs,key=lambda k:max(gap(k,0),gap(k,1)))
  grip=[s for s in inputs if s>=near-30]
  hits=[k for k in inputs if vectors[k]['held']]
  costs=[x['contactAndPhysicsMs']for x in ix]
  gc=[x['contactAndPhysicsBytes']for x in ix]
  row=dict(label=label,task=task,sha=sha,source=str(f.relative_to(w)),input=len(inputs),held=len(hits),firstHeld=hits[0] if hits else None,
   final=p,thumb=gap(p,0),index=gap(p,1),middle=gap(p,2),ring=gap(p,3),little=gap(p,4),dot=dot(p),mask=vectors[p]['mask'],
   nearest=near,nearThumb=gap(near,0),nearIndex=gap(near,1),nearDot=dot(near),minSkin=min(r['minimumFullSkinM']*1000 for r in vectors.values()),
   maxIndexJump=max(distance(samples[k,1]['finger'],samples[l,1]['finger']) for k,l in zip(grip,grip[1:])),
   cost50=statistics.median(costs),cost95=quant(costs,.95),costMax=max(costs),gc50=statistics.median(gc),gc95=quant(gc,.95),gcMax=max(gc))
  rows.append(row)
  print(label,task,len(inputs),len(hits),*[round(row[k],3)for k in ('thumb','index','dot','minSkin','nearThumb','nearIndex','nearDot','cost95','maxIndexJump')])
with output.open('x',encoding='utf-8-sig',newline='')as f:
 w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
