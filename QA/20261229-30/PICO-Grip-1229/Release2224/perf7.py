"""Independent analysis of tracked simulation steps, not a target device profiler."""
import csv,math,json,sys,statistics as st
from pathlib import Path
p=Path(__file__).resolve().parent.parent
b=p/sys.argv[1]
read=lambda f:[json.loads(x)for x in f.read_text(encoding='utf-8-sig').splitlines()]
rows=lambda f:list(csv.DictReader((b/f).open(encoding='utf-8-sig')))
def save(name,data):
 with (b/name).open('x',encoding='utf-8-sig',newline='') as s:
  w=csv.DictWriter(s,fieldnames=data[0]);w.writeheader();w.writerows(data)
def perc(x,q=.95):return sorted(x)[math.ceil(len(x)*q)-1]
def v(a):return [a[k]for k in 'xyz']
def angle(q,r):
 u=[q[k]for k in 'xyzw'];w=[r[k]for k in 'xyzw']
 return math.degrees(2*math.acos(min(1,abs(sum(a*c for a,c in zip(u,w)))/math.hypot(*u)/math.hypot(*w))))
out=[];perf=[];fixed=[];windows=[]
for item in rows('check.csv'):
 case=item['case'];arm=item['arm'];trial=item['trial']
 root=b/'daily'/('Probe'+item['study'] if arm!='Default'else '')/('Reference'if arm=='A'else '')/'PicoGrip'/(case+'-'+trial)
 t=read(root/'trace.ndjson')
 tag=dict(case=case,arm=arm,n=trial)
 fresh=[x for i,x in enumerate(t) if i>=50 and x['revision']>t[i-1]['revision']]
 step=[x for i,x in enumerate(t) if i>=50 and x['physicsStep']>t[i-1]['physicsStep']]
 assert fresh and step
 gcm=[x['editorFrameBytes']for x in t[50:] if x['editorFrameBytes']>=0]
 row=dict(**tag,samples=len(fresh),fixedSteps=len(step),frameGCMissing=len(t)-50-len(gcm),editorMedian=st.median(gcm)if gcm else None)
 for group,k in [(fresh,'sample'),(step,'executor')]:
  for what in ('Us','Bytes'):
   vals=[x[k+what] for x in group]
   row[k+what+'P95']=perc(vals);row[k+what+'Max']=max(vals)
 out.append(row)
 if case not in ('Lift','ImmediateLift','Stationary','Translate','SlowTranslate','Rotate'):continue
 # End of scripted movement, before the first non-zero open input.
 openAt=int((root/'result.txt').read_text().split(' open=')[1].split()[0])
 first=int(item['established'])-1
 h=t[first:openAt]
 assert all(x['bound']and x['generation']==h[0]['generation']for x in h)
 z=[x for i,x in enumerate(h) if not i or x['physicsStep']!=h[i-1]['physicsStep']]
 start=h[0]['position'];baseGoal=h[0]['goal']
 d=lambda x,key:1000*(x[key]['y']-start['y'])
 turn=lambda x,key:angle(x[key],h[0]['rotation'])
 def delta(x):return 1000*(x['goal']['y']-x['position']['y'])
 def travel(x,key):return 1000*(start['x']-x[key]['x'])
 def align(x):return 1000*math.dist(v(x['position']),v(x['goal']))
 endpoint=h[-1]; k=endpoint['linearSpring']
 assert k==1200
 # Unit check from existing PourTask cup 0.085 kg and scene gravity.
 expected=.085*9.81*1000/k
 m=dict(**tag,boundAt=first+1,releaseAt=item['end'],lastClosed=openAt,heldSteps=len(z),gravityEstimateMm=expected,
  releaseHeldY=d(endpoint,'position'),releaseGoalY=d(endpoint,'goal'),releaseSag=delta(endpoint),endpointFitError=delta(endpoint)-expected,
  maxHeight=max(d(x,'position')for x in h),maxGoalY=max(d(x,'goal')for x in h),maxGoalTravelY=max(1000*(x['goal']['y']-baseGoal['y'])for x in h),
  maxTravel=max(travel(x,'position')for x in h),maxGoalTravel=max(travel(x,'goal')for x in h),
  maxTurn=max(turn(x,'rotation')for x in h),maxGoalTurn=max(turn(x,'desiredRotation')for x in h),returnDeg=turn(endpoint,'rotation'),
  maxCenterError=max(align(x)for x in h),maxAngleError=max(angle(x['rotation'],x['desiredRotation'])for x in h))
 if case=='Stationary':
  hold=t[153:openAt]
  assert len(hold)==721 and all(x['bound']for x in hold)
  m.update(lastHalfMedianSag=st.median(delta(x)for x in hold[-360:]),sagMin=min(delta(x)for x in hold),sagMax=max(delta(x)for x in hold))
 else:m.update(lastHalfMedianSag=None,sagMin=None,sagMax=None)
 fixed.append(m)
 for x in h:
  windows.append(dict(**tag,input=x['frame'],step=x['physicsStep'],y=d(x,'position'),goalY=d(x,'goal'),dy=delta(x),x=travel(x,'position'),goalX=travel(x,'goal'),
    angle=turn(x,'rotation'),goalAngle=turn(x,'desiredRotation'),poseError=align(x),angleError=angle(x['rotation'],x['desiredRotation']),vy=x['velocity']['y']))
for arm in sorted(set(x['arm']for x in out)):
 a=[x for x in out if x['arm']==arm]
 r={'arm':arm,'trials':len(a)}
 for k in ('sampleUsP95','executorUsP95','sampleBytesP95','executorBytesP95','editorMedian','sampleBytesMax','executorBytesMax'):
  z=[x[k]for x in a if x[k]!=None]
  r[k+'Median']=st.median(z)if z else None;r[k+'Max']=max(z)if z else None
 print(arm,len(a),[round(r[k],3)for k in ('sampleUsP95Median','executorUsP95Median','sampleBytesP95Median','executorBytesP95Median','editorMedianMedian','sampleBytesMaxMax','executorBytesMaxMax')])
 perf.append(r)
 s=[x['lastHalfMedianSag']for x in fixed if x['case']=='Stationary'and x['arm']==arm]
 if s:print('stationary sag',min(s),max(s))
save('timings.csv',out);save('perf.csv',perf)
if fixed:save('motion7.csv',fixed);save('movement-frames.csv',windows)
