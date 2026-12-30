"""Read-only leave-out audit for paired V7 inputs. Never computes a replacement joint or sends a contact.
The Palm display surface and the tip centre are not the same geometry. Compare a displacement veto with
fresh contact samples on unmasked inputs. This test must not turn a per-frame diagnostic into grip evidence.
"""
from pathlib import Path
import sys,json,math,statistics as st,csv,hashlib,collections as co
p=Path(__file__).resolve().parent.parent
b=p/sys.argv[1];N=int(sys.argv[2])
def load(f):return [json.loads(x) for x in f.read_text(encoding='utf-8-sig').splitlines()]
def rows(f):return list(csv.DictReader((b/f).open(encoding='utf-8-sig')))
def save(f,data):
 with (b/f).open('x',encoding='utf-8-sig',newline='')as out:
  w=csv.DictWriter(out,fieldnames=data[0]);w.writeheader();w.writerows(data)
def xyz(v):return tuple(v[k]for k in 'xyz')
def sub(a,c):return tuple(x-y for x,y in zip(a,c))
def dot(a,c):return sum(x*y for x,y in zip(a,c))
def local(point,body):
 x,y,z=xyz(body['rotation']);w=body['rotation']['w'];v=sub(xyz(point),xyz(body['position']))
 return (dot((1-2*(y*y+z*z),2*(x*y+z*w),2*(x*z-y*w)),v),
         dot((2*(x*y-z*w),1-2*(x*x+z*z),2*(y*z+x*w)),v),
         dot((2*(x*z+y*w),2*(y*z-x*w),1-2*(x*x+y*y)),v))
def tip(sample,q,i):
 idx=5*(i+1)
 if not sample['valid'][idx]:return None
 x,y,z=local(sample['tracked'][idx]['position'],q)
 if not 0<y<.188:return None
 r=math.hypot(x,z)
 if r<1e-6:return None
 return (r*1000-45,x/r,z/r,y*1000)
def h(f):return hashlib.sha256(f.read_bytes()).hexdigest()
names=('thumb','index','middle','ring','little')
missing=dict(Little=33554431,Thumb=67108831,Wrist=67108862,Whole=0)
challenge={'Band50','Band65','Spike','Sustained','Impact','ModerateImpact','SwitchFinger','Lift'}
check=rows('check.csv');sessions=rows('event-windows.csv')
from functools import lru_cache
@lru_cache(None)
def window(file):
 return [x for x in load(b/'windows'/file) if x['phase']=='sample' and x['side']==0 and 89<=round(x['received']*72)<=93]
details=[];episodes=[];summary=[]
for item in check:
 case=item['case'];n=int(item['trial']);arm=item['arm']
 if case not in missing and case not in challenge:continue
 path=b/'daily/ProbeV7Safety'/('Reference' if arm=='A'else '')/'PicoGrip'/(case+'-'+str(n))
 assert h(path/'executor.ndjson')==item['executor'] and h(path/'synthetic-pair.jsonl')==item['source']
 raw=[x for x in load(path/'synthetic-pair.jsonl') if x['side']=='Left']
 track=load(path/'trace.ndjson')
 assert len(raw)==len(track)+3 and all(x["frame"]==k for k,x in enumerate(raw,1))
 # Include negative controls and original opening movement. No averaging of missing slots.
 ref=track[88];base=raw[88];assert ref['bound']and all(base['valid'])
 chosen=[i for i in range(5) if (1<<i)&ref['mask']]
 assert 0 in chosen and len(chosen)>=2
 key=dict(case=case,n=n,arm=arm)
 if case in missing:
  assert item['terminal']=='Cancelled' and item['end']=='90' and item['rebound']=='False'
  assert item['peerLost']=='False' and item['newLeftScoreWhileRevoked']=='False'
  assert not any(x['bound']for x in track[89:])
  assert all(x['revision']==89 and x['mask']==0 for x in track[89:92])
  assert track[92]['revision']==90
  events=[r for r in sessions if r['case']==case and r['hand']=='0' and r['digest']==item['executor'] and r['release']==item['release']and r['first'] in ('TrackingLost','Partial')]
  assert events and all(int(r['inputSlot'])==90 and int(r['firstRevision'])==89 for r in events)
  # Require the same conclusions from *each* equivalent window if no unique mapping is possible.
  for r in events:
   samples=window(r['file'])
   obs={round(s['received']*72):s for s in samples}
   assert set(obs)==set(range(89,94)) and obs[89]['fresh'] and obs[89]['bound']
   for i in range(90,93):
    y=obs[i]
    assert y['bits']==missing[case] and y['sourceEpoch']!=obs[89]['sourceEpoch']
    assert not any((y['fresh'],y['bound'],y['proposed'],y['accepted'],*[y[k]['measured']for k in names]))
   assert obs[93]['fresh']and not obs[93]['bound']and obs[93]['epoch']!=obs[89]['epoch']
 start=len(details)
 for i in list(range(89,94))+([] if case in missing or not track[122]['bound'] else list(range(154,163))):
  s=raw[i-1];q=track[i-1]
  bits=sum(int(v)<<j for j,v in enumerate(s['valid']))
  assert s['frame']==i and abs(s['time']*72-i)<1e-6
  if case in missing and 90<=i<=92:assert bits==missing[case]
  valid=s['valid'][0] and s['valid'][1] and all(all(s['valid'][max(2,5*k+1):5*k+6])for k in chosen)
  r=dict(**key,slot=i,knownBits=bits,selected=ref['mask'],wristAndChosen=valid,lastValidElapsed=(s['time']-base['time'])*1000,
   bound=q['bound'],revision=q['revision'],scoredRevision=q['scoredRevision'],peer=q['other'],peerGeneration=q['secondGeneration'])
  values=[]
  for k,name in enumerate(names):
   current=tip(s,q,k);previous=tip(base,ref,k)
   delta=current[0]-previous[0]if current and previous else None
   # Contact mm in Tick lacks a measured flag. Report no inferred missing gap.
   r[name+'DeltaRadialMm']=delta
   r[name+'HeightMm']=current[-1]if current else None
   values.append((current,delta))
  thumb=values[0][0]
  oriented=valid and bool(thumb) and all(x[0] and dot(x[0][1:3],thumb[1:3])<-.1 for k,x in enumerate(values)if k and k in chosen)
  largest=max(values[k][1]for k in chosen)if oriented else None
  r.update(opposed=oriented,maxOutward=largest,wouldVeto4=largest is None or largest>=4,wouldVeto5=largest is None or largest>=5,
   actualMask=q['mask'],thumbGapDiagnostic=q['thumbMm']if bits==67108863 and q['bound']else None)
  details.append(r)
 if case in missing:
  g=details[start+1:start+4];ok=all(x['opposed']for x in g)
  elapsed=(raw[92]['time']-base['time'])*1000
  episodes.append(dict(**key,lastGood=89,missing=90,recovery=93,elapsedMs=elapsed,epochChanged=True,matchingWindows=len(events),
   observedOnly=ok,veto4=any(x['wouldVeto4']for x in g),veto5=any(x['wouldVeto5']for x in g),rawRadialMax=max(x['maxOutward']for x in g)if ok else None,
   measuredSkinSamples=0,leftBoundAtRecovery=False,peerLost=False,**{'within'+str(d):ok and elapsed<d for d in [0,30,50,65]}))
assert len(episodes)==8*N
for case in sorted(missing.keys()|challenge):
 for arm in 'AB':
  g=[x for x in details if x['case']==case and x['arm']==arm and 90<=x['slot']<=92]
  assert len(g)==3*N
  def agg(k,f):
   a=[x[k]for x in g if x[k]is not None];return f(a)if a else None
  summary.append(dict(case=case,arm=arm,observations=len(g),complete=sum(x['knownBits']==67108863 for x in g),usable=sum(x['opposed']for x in g),
    veto4=sum(x['wouldVeto4']for x in g),veto5=sum(x['wouldVeto5']for x in g),denied=sum(not x['bound']for x in g),maxOutwardMm=agg('maxOutward',max),
    medianThumbDeltaMm=agg('thumbDeltaRadialMm',st.median),medianBoundThumbTickMm=agg('thumbGapDiagnostic',st.median)))
for k in ('observedOnly','within0','within30','within50','within65'):print(k,sum(x[k]for x in episodes),len(episodes))
for x in summary:
 if x['arm']=='B':print(x['case'],x['usable'],x['veto4'],x['veto5'],x['denied'],x['maxOutwardMm'])
save('partial-slots.csv',details);save('partial-events.csv',episodes);save('partial-summary.csv',summary)
