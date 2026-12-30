from pathlib import Path
import csv,json,hashlib,statistics,sys
base=Path(__file__).resolve().parent.parent
b=base/sys.argv[1]
with (b/'verified/firm.csv').open(encoding='utf-8-sig')as f:trials=list(csv.DictReader(f))
rows=[]
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def lines(p):return [json.loads(x)for x in p.read_text(encoding='utf-8-sig').splitlines()]
for a in trials:
 if a['arm']!='A':continue
 key=a['case']+'-'+a['n']
 ref=next(x for x in trials if x['arm']=='B' and x['case']==a['case'] and x['n']==a['n'])
 dst=b/'daily/ProbeCadence'
 row={'case':a['case'],'n':a['n'],'order':a['order'],'input':a['source']}
 phases=[];consumed=[]
 for profile,r in zip(('Reference',''),(a,ref)):
  arm=r['arm']
  f=dst/profile/'PicoGrip'/key
  assert digest(f/'synthetic-pair.jsonl')==row['input']
  t=lines(f/'trace.ndjson')
  cadence=(f/'cadence.txt').read_text()
  assert len(cadence)==len(t)-1 and cadence==''.join(str(round((y['fixedTime']-x['fixedTime'])/.02))for x,y in zip(t,t[1:]))
  phases.append(cadence)
  history=[x['source_revision']for x in lines(f/'executor.ndjson')if x['event_type']=='physics_step' and x['object_id']==1]
  consumed.append(history)
  assert r['normal']=='True' and r['early']=='False' and r['score']=='False' and r['reacquired']=='False'
  stop=int(r['endSample'])-1
  rel=t[stop]
  assert rel['released'] and not rel['bound']
  free=[x for x in t[stop:] if x['fixedTime']>rel['fixedTime']]
  velocity=(free[0]['position']['y']-rel['position']['y'])*1000/(free[0]['fixedTime']-rel['fixedTime'])
  start=next((x for x in t[stop:]if x['bodyPenetrationMm']>0),None)
  for k,v in dict(unbind=stop+1,baseY=rel['position']['y']*1000,tilt=rel['cupTiltDeg'],firstFreeDeltaMmPerS=velocity,first=start['frame']if start else None,
     peakAt=r['peakFrame'],depth=float(r['releasedDepth']),turn=float(r['rot']),returnDeg=float(r['returnAngle']),recordedPeak=226 in history if a['case']=='Rotate'else None).items():row[arm+k]=v
 row.update(sameSchedule=phases[0]==phases[1],sameRevisions=consumed[0]==consumed[1],slot=phases[0][:36],
  depthDelta=row['Bdepth']-row['Adepth'])
 rows.append(row)
with (b/'verified/phase.csv').open('x',encoding='utf-8-sig',newline='') as f:
 w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
for k in sorted(set(r['case']for r in rows)):
 g=[x for x in rows if x['case']==k]
 print(k,len(g),sum(x['sameSchedule']for x in g),sum(x['sameRevisions']for x in g),len(set(x['slot']for x in g)))
 for h in ('A','B'):
  print(h,'med/max',round(statistics.median(x[h+'depth']for x in g),6),round(max(x[h+'depth']for x in g),6),'turn',sum(x[h+'turn']>=45 and x[h+'returnDeg']<=5 for x in g), 'peak input',sum(bool(x[h+'recordedPeak'])for x in g))
 print('deeper',sum(x['depthDelta']>0 for x in g))
