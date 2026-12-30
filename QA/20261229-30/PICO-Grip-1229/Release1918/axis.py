from check_landing import *
batch=root/sys.argv[1]
with (batch/'paired.csv').open(encoding='utf-8-sig') as f:
 rows=list(csv.DictReader(f))
def q(v):
 n=math.sqrt(sum(x*x for x in v.values()))
 return tuple(v[k]/n for k in 'xyzw')
def inv(a):return -a[0],-a[1],-a[2],a[3]
def mul(a,b):
 x,y,z,w=a
 X,Y,Z,W=b
 return w*X+x*W+y*Z-z*Y,w*Y+y*W+z*X-x*Z,w*Z+z*W+x*Y-y*X,w*W-x*X-y*Y-z*Z
def turn(a,b):return mul(q(a),inv(q(b)))
def error(a,b):return 2*math.degrees(math.acos(min(1,abs(sum(x*y for x,y in zip(a,b))))))
def signed(a):return (math.degrees(2*math.atan2(a[2],a[3]))+180)%360-180
out=[]
for row in rows:
 d=batch/'daily/PicoGrip'/(row['case']+'-'+row['trial'])
 assert digest(d/'synthetic-pair.jsonl')==row['sha']
 trace=read(d/'trace.ndjson')
 w={v['frame']:v['tracked'][0]['rotation'] for v in read(d/'synthetic-pair.jsonl') if v['side']=='Left'}
 start=int(row['B_acquire']);opening=int(row['B_onset']);end=int(row['B_release'])
 assert all(x['bound'] and x['generation']==trace[start-1]['generation'] for x in trace[start-1:end-1])
 early=[x['frame'] for x in trace if x['drive']=='opening' and x['frame']<opening]
 last=[x['frame'] for x in trace if x['drive']=='opening' and opening<=x['frame']<end]
 if row['case']=='SwitchFinger':assert early and min(early)>=71 and max(early)<=82
 else:assert not early
 assert last and last[0]==opening
 samples=[]
 for i in last:
  actual=turn(trace[i-1]['rotation'],trace[start-1]['rotation'])
  target=turn(w[i],w[start])
  samples.append([signed(target),signed(actual),error(actual,target)])
 targets,observed,errors=zip(*samples)
 if row['case']=='TiltedRelease':
  assert min(targets)>5.9 and min(observed)>5.9
 out.append(dict(case=row['case'],trial=row['trial'],fingerChange=early,openFrames=last,
   firstOpen=opening,unbind=end,minWristSignedZ=min(targets),minCupSignedZ=min(observed),
   maxCupSignedZ=max(observed),maxAxisErrorDeg=max(errors)))
for case in sorted({r['case'] for r in out}):
 g=[r for r in out if r['case']==case]
 print(case,len(g),'detect',min(len(r['openFrames']) for r in g),'swap',min(len(r['fingerChange']) for r in g),
  *[round(f(r[k] for r in g),6) for f,k in ((min,'minCupSignedZ'),(max,'maxCupSignedZ'),(max,'maxAxisErrorDeg'))])
output(batch,'axis.csv',out)
