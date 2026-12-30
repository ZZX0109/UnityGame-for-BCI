"""Recheck each input stream and the actual executor and diagnostic profile. A missing session is an error."""
import csv,math,hashlib,json,re,sys,statistics as st,collections as co
from pathlib import Path
from xml.etree import ElementTree as ET
p=Path(__file__).resolve().parent.parent
b=p/sys.argv[1]
N=int(sys.argv[2])
def load(f):return [json.loads(x)for x in f.read_text(encoding='utf-8-sig').splitlines()]
def h(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def save(name,data):
 with (b/name).open('x',encoding='utf-8-sig',newline='')as f:
  w=csv.DictWriter(f,fieldnames=data[0]);w.writeheader();w.writerows(data)
def p95(x):return sorted(x)[math.ceil(.95*len(x))-1]
def angle(a,b):
 return math.degrees(2*math.acos(min(1,abs(sum(a[k]*b[k]for k in 'xyzw'))/math.sqrt(sum(v*v for v in a.values())*sum(v*v for v in b.values())))))
def mode(f):
 study=next((x[5:] for x in f.parts if x.startswith('Probe')),'Default')
 case=f.parent.name.split('-')[0]
 ms=int(case[4:])if case in ('Band0','Band30','Band50','Band65')else 50 if study!='Default' or case=='SwitchFinger' else 0
 candidate='Reference' not in f.parts
 return ms,False,candidate and study in ('Retire','V7Safety'),study=='P8Edge' or candidate and study in ('V7Palm','V7Safety')
def config(x):return x['recoveryMs'],x['firmVessels'],x['preserveReleasePose'],x['protectVesselPalm']
report=ET.parse(b/'tests.xml').getroot()
print('NUnit',report.get('passed'),report.get('failed'))
sha=(b/'base.txt').read_text(encoding='utf-8-sig').strip()
assert not (b/'tracked.patch').read_bytes()
assert report.get('failed')=='0' and report.get('skipped')=='0'
assert sha=='df67beeeb68dedf63f0adcae677686088d35defc'
results=list((b/'daily').rglob('result.txt'))
assert {x.parent for x in results}=={x.parent for x in (b/'daily').rglob('executor.ndjson')}
paired=any((b/'daily').glob('Probe*'))
assert len(results)==(int(report.get('total'))*2 if paired else 24)*N
index=co.defaultdict(list);seen={};data=[];events=[];summary=[];observed=[];emitted=set()
for f in sorted((b/'daily').rglob('executor.ndjson')):
 index[h(f),*mode(f)].append(f)
for f in sorted((b/'windows').glob('grip-*.jsonl')):
 assert f.name.startswith('grip-replay-')
 ex=h(f.with_suffix('.executor.ndjson'))
 raw=load(f)
 signature=ex,*config(raw[0])
 files=index.get(signature,[])
 assert files,(signature,f)
 missing={33554431:'Little',67108831:'Thumb',67108862:'Wrist',0:'Whole'}
 evidence={missing[x['bits']]for x in raw if x['side']==0 and x['phase']=='sample'and round(x['received']*72)==90 and x['bits']in missing}
 if evidence:
  assert len(evidence)==1
  files=[x for x in files if x.parent.name.split('-')[0] in evidence]
  assert files,(evidence,f)
 session=f.stem.rsplit('-',1)[0]
 assert seen.setdefault(session,signature)==signature
 grouped={0:{},1:{}}
 for x in raw:
  assert x['task']=='Pour' and x['source']=='REPLAY' and x['protection'] and (ex,*config(x))==signature
  assert x['bits'].bit_count()==x['count']
  if x['phase']=='sample':grouped[x['side']].setdefault(x['dyn'],x)
 for hand,v in grouped.items():
  values=sorted(v.values(),key=lambda x:x['dyn'])
  allPhases=[x for x in raw if x['side']==hand]
  onset=next((x for x in allPhases if x.get('signal') not in (None,'','SessionEnd','TouchOnly','Bound','GraspReleased')),None)
  for y in values:
   if not y.get('releasedId'):continue
   uid=(session,hand,y['dyn'])
   if uid in emitted:continue
   emitted.add(uid)
   assert y['signal']=='GraspReleased' and y['releasedId']==y['id'] and not y['bound']
   before,screen,after=(y[k] for k in ('releaseBefore','releaseDisplay','releaseAfter'))
   def gap(a,b):return 1000*math.dist([a['position'][k]for k in 'xyz'],[b['position'][k]for k in 'xyz'])
   observed.append(dict(session=session,file=f.name,case='|'.join(sorted({x.parent.name.split('-')[0] for x in files})),match='|'.join(x.parent.name for x in files),side=hand,obj=y['id'],dyn=y['dyn'],revision=y['revision'],physics=y['physics'],ms=signature[1],release=signature[3],palm=signature[4],jump=gap(before,after),deg=angle(before['rotation'],after['rotation']),screenBefore=gap(before,screen),screenAfter=gap(after,screen),digest=ex))
  if not onset:onset=next((x for x in values if x.get('signal')=='GraspReleased'),None)
  ctr=onset['received']if onset else 0
  focus=[x for x in values if abs(x['received']-ctr)<.500001]if onset else []
  events.append(dict(session=session,file=f.name,hand=hand,case='|'.join(sorted({x.parent.name.split('-')[0] for x in files})),match='|'.join(x.parent.name for x in files),digest=ex,ms=signature[1],firm=signature[2],release=signature[3],palm=signature[4],sampleCount=len(values),
   first=onset['signal'] if onset else 'no_sample_event',sample=onset['dyn']if onset else None,before=sum(x['received']<ctr and x['fresh']for x in focus),
   after=sum(x['received']>ctr and x['fresh']for x in focus),missing=sum(x['count']<26 for x in focus),collateral=any(x.get('collateral')for x in allPhases),firstPhase=onset['phase'] if onset else None,inputSlot=round(ctr*72)if onset else None,firstRevision=onset['revision']if onset else None,firstRecord=onset['record']if onset else None,firstTime=ctr if onset else None,preTime=ctr-min((x['received'] for x in focus),default=ctr),postTime=max((x['received']for x in focus),default=ctr)-ctr,signals='|'.join(x['phase']+'='+x['signal']for x in allPhases if x.get('signal'))))
assert co.Counter(seen.values())==co.Counter({k:len(v) for k,v in index.items()}),(len(seen),len(index),sum(map(len,index.values())))
for f in sorted((b/'daily').rglob('result.txt')):
 item=f.parent; name=item.name
 case,r=name.split('-')
 study=next((x[5:]for x in f.parts if x.startswith('Probe')),'Default')
 arm=('A'if 'Reference'in f.parts else 'B') if study!='Default'else 'Default'
 ms,firm,release,palm=mode(f)
 e=load(item/'executor.ndjson');t=load(item/'trace.ndjson')
 assert all(x['source']=='UNITY_SIMULATION' for x in e)
 assert all(x['releaseOption']==release and x['palmOption']==palm and x['protection'] and x['linearSpring']==1200 for x in t)
 if study=='P8Edge':mask=18 if arm=='B' else 0
 else:mask=18 if palm and study!='V7Palm' else 0
 assert all(x['distalMask']==mask and x['rollingRate']==0 and x['rollingSteps']==0 for x in t)
 src=h(item/'synthetic-pair.jsonl')
 source=p/'visualV6/daily/PicoGrip'/(case+'-1')/'synthetic-pair.jsonl'
 if not source.exists():source=p/'band6Pair/daily/ProbeFirm/PicoGrip'/(case+'-1')/'synthetic-pair.jsonl'
 assert src==h(source),case
 order='';cadence='';same=True
 hist=[x for x in e if x['event_type']=='physics_step'and x['object_id']==1]
 assert hist and all((x['applied_force_limit_n'],x['applied_torque_limit_nm'])=={'Pinch':(22.0,3.3000001907348633),'Power':(40,6)}[x['grasp_mode']] and abs(x['max_slip_m']-.08)<1e-6 and abs(x['physics_step_dt_s']-.02)<1e-6 for x in hist)
 if arm!='Default':
  base=b/'daily'/('Probe'+study); a=base/'Reference/PicoGrip'/name;c=base/'PicoGrip'/name
  order='AB' if (a/'result.txt').stat().st_mtime_ns<(c/'result.txt').stat().st_mtime_ns else 'BA'
  assert order==('AB' if int(r)%2 else 'BA')
  cadence=h(a/'cadence.txt')
  assert cadence==h(c/'cadence.txt')and h(a/'synthetic-pair.jsonl')==h(c/'synthetic-pair.jsonl')
  assert (item/'cadence.txt').read_text()==''.join(str(round((y['fixedTime']-x['fixedTime'])/.02))for x,y in zip(t,t[1:]))
  if arm=='B':
   raw=load(a/'executor.ndjson')
   seq=lambda e:[(x['object_id'],x['source_revision'],x['host_physics_step'])for x in e if x['event_type']=='physics_step']
   same=seq(e)==seq(raw)
 verdict=f.read_text(encoding='utf-8-sig').strip()
 strike,count=map(int,re.search(r' strike=(\d+) count=(\d+)',verdict).groups())
 if arm=='B':assert [strike,count]==list(map(int,re.search(r' strike=(\d+) count=(\d+)',(a/'result.txt').read_text()).groups())),case
 terminal=next((x for x in e if x['object_id']==1 and x['terminal']!='None'),None)
 opening=int(re.search(r' open=(\d+)',verdict)[1])
 start=next(i for i,x in enumerate(t) if x['bound'])
 stop=next(i for i,x in enumerate(t) if i>start and not x['bound'])
 initial=t[start]; held=t[start:min(opening,stop)]
 assert held and all(x['generation']==initial['generation']for x in held)
 normal=t[stop]['released'] and any(x['object_id']==1 and x['terminal']=='Released'and x['accepted']for x in e)
 two=case in ('Impact','ModerateImpact','Focus','Spike','Sustained','Little','Thumb','Wrist','Whole','BottleReturn')
 peer=two and (not t[88]['other'] or any(not x['other']or x['secondOwner']!='Right' or x['secondGeneration']!=t[88]['secondGeneration']for x in t[88:opening]))
 revoked=case in ('Little','Thumb','Wrist','Whole','Focus')
 extra=max(x['scoredSteps'] for x in t[88:92])-t[88]['scoredSteps'] if revoked else None
 oldScore=any(x['scoredRevision']>89 for x in t[89:92]) if revoked else None
 scores=[x for x in t if x['bound']and 90<=x['scoredRevision']<=92] if case.startswith('Band')else []
 duration=t[opening-1]['fixedTime']-t[153]['fixedTime']if case=='Stationary' and len(t)>=opening else None
 resting=t[153:opening] if case=='Stationary' else []
 staticSteps=resting[-1]['physicsStep']-resting[0]['physicsStep']if resting else None
 staticValid=bool(resting) and all(x['bound'] and x['position']['y']-initial['position']['y']>=.09 for x in resting)
 data.append(dict(study=study,case=case,pinchSteps=sum(x['grasp_mode']=='Pinch'for x in hist),trial=int(r),arm=arm,order=order,ms=ms,sha=sha,source=src,palm=palm,release=release,cadence=cadence,
   sameConsumption=same,executor=h(item/'executor.ndjson'),result=verdict.split('result=')[-1].strip(),established=start+1,end=stop+1,last=t[-1]['frame'],
   fault=t[-1]['fault'],normal=normal,early=stop<opening,peerLost=peer and case!='Focus',two=two,revokedGlobalSteps=extra,newLeftScoreWhileRevoked=oldScore,wholeStop=peer and case=='Focus',
   rebound=any(x['bound'] for x in t[stop:]),wrongScore=any(x['success']for x in t),weakScored=bool(scores),
   strike=strike,count=count,terminal=terminal['terminal']if terminal else None,terminalRecord=terminal['record_sequence']if terminal else None,terminalRev=terminal['source_revision']if terminal else None,
   motionMs=(stop-opening)*1000/72 if normal else None,boundaryMs=(stop+1-opening)*1000/72 if normal else None,
   lift=max(x['position']['y']-initial['position']['y']for x in held)*1000,shift=max(initial['position']['x']-x['position']['x']for x in held)*1000,
   turn=max(angle(x['rotation'],initial['rotation'])for x in held),back=angle(held[-1]['rotation'],initial['rotation']),stableDuration=duration,staticSteps=staticSteps,staticValid=staticValid,nominalTime=(len(resting)-1)/72 if resting else None,
   table=max(x['bodyPenetrationMm'] for x in t[stop:]),sample95=p95([x['sampleUs']for x in t[50:]]),exec95=p95([x['executorUs']for x in t[50:]]),
   frameGC=st.median(x['editorFrameBytes'] for x in t[50:])))
for study,case,arm in sorted({(x['study'],x['case'],x['arm'])for x in data}):
 g=[x for x in data if(x['study'],x['case'],x['arm'])==(study,case,arm)]
 assert sorted(x['trial'] for x in g)==list(range(1,N+1)),(case,len(g))
 row=dict(study=study,case=case,arm=arm,trials=len(g),phases=len(set(x['cadence']for x in g)),ok=sum(x['result']=='ok' for x in g))
 for k in ('normal','early','peerLost','wholeStop','rebound','wrongScore','weakScored','sameConsumption'):row[k]=sum(x[k] for x in g)
 for k in ('motionMs','boundaryMs','lift','shift','turn','back','stableDuration','table','sample95','exec95','frameGC'):
  vals=[x[k]for x in g if x[k]!=None]
  for fn in (min,max,st.median):row[k+fn.__name__]=fn(vals)if vals else None
 good=[x for x in g if x['normal']and not(x['early']or x['rebound']or x['wrongScore']or x['fault'])]
 row.update(strict100=sum(x['lift']>=100 for x in good)if case in ('Lift','ImmediateLift')else None,strict200=sum(x['shift']>=200 for x in good)if case in ('Translate','SlowTranslate')else None,
  strict45=sum(x['turn']>=45 and x['back']<=5 for x in good)if case=='Rotate'else None,strict10=sum(x['staticValid'] and x['stableDuration']>=10 for x in good)if case=='Stationary'else None,fullSteps=sum(x['staticValid'] and x['staticSteps']>=500 and x['nominalTime']>=10 for x in good)if case=='Stationary'else None)
 summary.append(row)
assert sum(x['side']==0 for x in observed)==sum(x['normal']for x in data)
assert all(x['jump']==0 for x in observed if x['release'])
print('release telemetry',len(observed),'normal left',sum(x['normal']for x in data),'by side',co.Counter(x['side']for x in observed))
save('release-trace.csv',observed)
save('check.csv',data);save('summary.csv',summary);save('event-windows.csv',events)
print('trials',len(data),'sessions',len(seen),'windows',len(events)//2,'distributions',co.Counter((x['ms'],x['palm'],x['release'])for x in data))
for k in ('normal','early','peerLost','wholeStop','rebound','wrongScore','weakScored','sameConsumption'):print(k,sum(x[k]for x in data))
print('mismatches',[(x['case'],x['arm'],x['trial'],x['result'])for x in data if not x['sameConsumption']or x['result']!='ok'][:12])