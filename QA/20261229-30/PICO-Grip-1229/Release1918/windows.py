from check_landing import *
batch=root/sys.argv[1]
with (batch/'paired.csv').open(encoding='utf-8-sig') as f:
 rows=list(csv.DictReader(f))
def get(r,arm):
 d=batch/'daily'/('Reference' if arm=='A' else '')/'PicoGrip'/(r['case']+'-'+r['trial'])
 assert digest(d/'synthetic-pair.jsonl')==r['sha']
 trace=read(d/'trace.ndjson')
 assert all(v['frame']==i and v['revision']==i for i,v in enumerate(trace,1))
 return trace
# Same stimulus frame, not assumed same PhysX phase. The trigger indicates first
# measurable motion of the cup in the control, not the user's intent time.
events=[]
for name in ('SwitchFinger','TableRelease','TiltedRelease'):
 options=[r for r in rows if r['case']==name]
 if not options:continue
 r=max(options,key=lambda r:float(r['A_rigidMm']))
 t,u=get(r,'A'),get(r,'B')
 onset=int(r['A_onset'])
 assert onset==int(r['B_onset'])
 k=next(v['frame'] for v in t if v['frame']>=(70 if name=='SwitchFinger' else onset)
    and (tilt(v)>.1 if name!='TiltedRelease' else v['bodyPenetrationMm']>.1))
 peak=int(r['A_rigidFrame'])
 for center,label in [(k,'first'),(peak,'control_peak')]:
  assert center>36 and center+36<=min(len(t),len(u))
  for i in range(center-36,center+37):
   line=dict(case=name,run=r['trial'],window=label,event=center,frame=i,relativeMs=round((i-center)*1000/72,4),inputSHA=r['sha'])
   for arm,v in [('A',t[i-1]),('B',u[i-1])]:
    line.update({arm+'_'+key:v[key] for key in ('physicsStep','bound','released','drive','mask','indexMm','angleError','slipMm','bodyPenetrationMm','tablePenetrationMm')})
    line[arm+'_tilt']=tilt(v)
    for target in ('position','goal'):
     line.update({arm+'_'+target+c+'Mm':v[target][c]*1000 for c in 'xyz'})
   events.append(line)
 print(name,r['trial'],k,peak,*[tuple(round(x,5) for x in (tilt(v),v['bodyPenetrationMm'])) for v in (t[k-1],u[k-1],t[peak-1],u[peak-1])])
output(batch,'first-windows.csv',events)
def pct(v,q):return round(sorted(v)[math.ceil(q*len(v))-1],4)
stats=[]
for arm in 'AB':
 samples=[];steps=[];gc=[]
 for r in rows:
  t=get(r,arm)
  for prev,v in zip(t,t[1:]):
   if v['frame']<50 or not v['bound']:continue
   samples.append(v['sampleUs'])
   gc.append(v['editorFrameBytes'])
   if v['physicsStep']!=prev['physicsStep']:steps.append(v['executorUs'])
 assert min(gc)>0
 s=dict(arm=arm,samples=len(samples),steps=len(steps),sampleUs95=pct(samples,.95),executorUs95=pct(steps,.95),frameBytes50=pct(gc,.5),frameBytes95=pct(gc,.95))
 print(s)
 stats.append(s)
output(batch,'timing.csv',stats)
