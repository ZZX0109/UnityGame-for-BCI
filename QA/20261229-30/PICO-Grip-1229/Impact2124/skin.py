from pathlib import Path
import sys,json,hashlib,math,csv,statistics,re,xml.etree.ElementTree as ET
base=Path(__file__).resolve().parent.parent
b=base/sys.argv[1]
runs=int(sys.argv[2])
root=b/'daily'/('ProbeSamePalm' if '--same' in sys.argv else 'ProbePalm51' if '--palm51' in sys.argv else 'ProbePalm'if '--palm' in sys.argv else 'ProbeSkin')
sha=(b/'base.txt').read_text(encoding='utf-8-sig').strip()
assert not (b/'tracked.patch').read_bytes()
def load(f):return [json.loads(x) for x in f.read_text(encoding='utf-8-sig').splitlines()]
def digest(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def save(name,data):
 with (b/name).open('x',encoding='utf-8-sig',newline='')as f:
  w=csv.DictWriter(f,fieldnames=data[0]);w.writeheader();w.writerows(data)
def p95(seq):
 seq=sorted(seq)
 return seq[math.ceil(.95*len(seq))-1]
rows=[];brief=[];paired=[];windows=[]
xml=ET.parse(b/'tests.xml').getroot()
print(xml.get('passed'),xml.get('failed'))
for leaf in sorted((root/'PicoGrip').glob('*/result.txt')):
 new=leaf.parent
 ref=root/'Reference'/'PicoGrip'/new.name
 case,serial=new.name.split('-')
 n=int(serial)
 order='AB'if (ref/'result.txt').stat().st_mtime_ns<leaf.stat().st_mtime_ns else 'BA'
 assert order==('AB'if n%2 else 'BA')
 inp=digest(new/'synthetic-pair.jsonl')
 assert any(f.exists() and digest(f)==inp for f in [base/q/('daily/ProbeCadence' if q=='impact10Raw' else 'daily')/'PicoGrip'/(case+'-1')/'synthetic-pair.jsonl' for q in ('impact10Raw','visualV6','visualOpen5')])
 variants=[]
 for arm,path in [('A',ref),('B',new)]:
  tag=dict(case=case,n=n,order=order,arm=arm)
  assert inp==digest(path/'synthetic-pair.jsonl')
  assert digest(ref/'cadence.txt')==digest(path/'cadence.txt')
  t=load(path/'trace.ndjson'); state={x['revision']:x for x in t}
  raw=load(path/'skin.ndjson')
  skin={(x['revision'],x['display']):x for x in raw}
  assert len(raw)==len(skin)
  assert max(x['boneErrorMm']for x in raw)<.02 and all(x['vertices']>0 for x in raw)
  assert all(x['protection'] and x['linearSpring']==1200 and abs(x['fixedDelta']-.02)<1e-6 for x in t)
  e=[x for x in load(path/'executor.ndjson')if x['event_type']=='physics_step' and x['object_id']==1]
  result=(path/'result.txt').read_text()
  opening=int(re.search(r' open=(\d+)',result)[1])
  begin=next(x['revision']for x in t if x['bound'])
  stop=next(x['revision']for x in t if not x['bound']and x['revision']>begin)
  assert all((r,y)in skin for r in range(begin,stop+37)for y in (False,True))
  variants.append((t,e,skin))
  for disp in (False,True):
   for phase,lo,hi in [('hold',begin,opening),('open',opening,stop+1),('released',stop+1,stop+37)]:
    pack=[skin[k,disp]for k in range(lo,hi)]
    limit=min(pack,key=lambda x:x['minEnvelopeMm'])
    wall=max(pack,key=lambda x:x['inside'])
    rec=dict(**tag,sha=sha,inp=inp,display=disp,phase=phase,count=len(pack),vertices=limit['vertices'],scale=str(limit['rendererScale']),
     scaleDifference=max(x['skinDeltaMm']for x in raw),first=begin,release=stop,normal=state[stop]['released'],lag=(stop-opening)*1000/72,early=stop<opening,
     score=any(x['success']for x in t),rebound=any(x['bound']for x in t if x['revision']>stop),result=result.split('result=')[-1].strip(),
     tableMax=max(x['tableMm']for x in pack),envelopeMin=limit['minEnvelopeMm'],at=limit['revision'],vertex=limit['nearest'],
     depth=max(x['wallMm']for x in pack),wallFrames=sum(x['inside']>0 for x in pack),worst=wall['revision'],most=wall['inside'],
     mean=statistics.mean(x['inside']for x in pack),cavity=max(x['cavity']for x in pack),sample95=p95(x['sampleUs']for x in t[50:]),gc50=statistics.median(x['editorFrameBytes']for x in t[50:]))
    for i,k in enumerate(('thumb','index','middle','ring','little','other')):
     rec[k+'Min']=min(x['minimumMm'][i]for x in pack)
     rec[k+'Hits']=sum(x['inWall'][i]for x in pack)
     rec[k+'Air4mm']=sum(x['minimumMm'][i]>.004*1000 for x in pack)
    rows.append(rec)
   for k in range(stop-36,stop+37):
    x=skin[k,disp]; y=state[k]
    windows.append(dict(**tag,frame=k,ms=(k-stop)*1000/72,display=disp,bound=y['bound'],mask=y['mask'],table=x['tableMm'],envelope=x['minEnvelopeMm'],wall=x['inside'],depth=x['wallMm'],cavity=x['cavity'],vertex=x['nearest'],thumb=x['minimumMm'][0],index=x['minimumMm'][1],middle=x['minimumMm'][2]))
 a,c=variants
 assert [x['source_revision']for x in a[1]]==[x['source_revision']for x in c[1]]
 keys=['mask','bound','generation','other','released','scoredRevision','success']
 assert [[x[k]for k in keys]for x in a[0]]==[[x[k]for k in keys]for x in c[0]]
 assert a[2].keys()==c[2].keys()
 diff=lambda k: max(abs(a[2][i][k]-c[2][i][k])for i in a[2]if not i[1])
 paired.append(dict(case=case,n=n,order=order,input=inp,schedule=True,sameConsumption=True,sameContactDecisions=True,
  preEnvelopeDelta=diff('minEnvelopeMm'),preMaxCountDiff=diff('inside'),rawPosDelta=max(math.dist(x['position'].values(),y['position'].values())*1000 for x,y in zip(a[0],c[0]))))
for case,phase,display,arm in sorted({(x['case'],x['phase'],x['display'],x['arm'])for x in rows}):
 g=[x for x in rows if (x['case'],x['phase'],x['display'],x['arm'])==(case,phase,display,arm)]
 assert sorted(x['n']for x in g)==list(range(1,runs+1))
 rec=dict(case=case,phase=phase,display=display,arm=arm,runs=len(g),frames=sum(x['count']for x in g))
 for k in ('normal','early','score','rebound','wallFrames','thumbHits','indexHits','middleHits','ringHits','littleHits','otherHits','thumbAir4mm','indexAir4mm'):
  rec[k]=sum(x[k]for x in g)
 for k in ('envelopeMin','mean','tableMax','depth','most','cavity','lag','sample95','gc50'):
  for fun in (min,max,statistics.median):
   rec[k+fun.__name__]=fun(x[k]for x in g)
 brief.append(rec)
 if phase=='hold':print(case,arm,'display'if display else 'input',*[round(rec[k],4)for k in ('wallFrames','frames','envelopeMinmin','meanmedian','mostmax','cavitymax','thumbAir4mm','indexAir4mm')])
print('scale',rows[0]['scale'],rows[0]['scaleDifference'],'delta',[(k,max(x[k]for x in paired))for k in ('preEnvelopeDelta','preMaxCountDiff','rawPosDelta')])
save('skin-trials.csv',rows);save('skin-summary.csv',brief);save('skin-pairs.csv',paired);save('skin-windows.csv',windows)
