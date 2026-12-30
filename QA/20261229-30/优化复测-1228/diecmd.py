from pathlib import Path
import json,csv,sys,re
out=csv.writer(sys.stdout,lineterminator='\n')
out.writerow('run phase steps angleStartDeg angleEndDeg deltaAngleDeg liftDeltaMm newTargets migrations maxSlipMm maxGapMm endLimitedChannels p95ArmManualMs p95RecordMs maxContactBytes'.split())
for name in sys.argv[1:]:
 path=max(Path(name+'-operator').glob('input-Die-*/events.ndjson'),key=lambda p:p.stat().st_size)
 frames={};inputs={};skin={};cost={}
 for l in path.open(encoding='utf-8-sig'):
  if '"kind":"render"' in l:continue
  d=json.loads(l)
  kind=d.get('kind')
  if kind not in ('training','input','skin','step_cost'):continue
  k=d['step']
  if kind=='skin'and d['hand']==1 and d['digit']<3:skin.setdefault(k,[]).append(d)
  elif kind=='training':frames[k]=d
  elif kind=='input':inputs[k]=d
  elif kind=='step_cost':cost[k]=d
 # Match the first PAD frame to the transition into the operator loop.
 last=max(frames)-14
 checks=re.findall(r'^PAD 11 frame (\d+) angle ([\d.-]+).*?targets (\d+)',Path(name+'.log').read_text(encoding='utf-8-sig',errors='replace'),re.M)
 matches=[x for x in range(last-1250,last-1250+500) if all(x+1+int(n) in frames and abs(frames[x+1+int(n)]['angle']-float(deg))<=.051 and frames[x+1+int(n)]['requests']==int(req)for n,deg,req in checks)]
 assert len(matches)==1,(name,matches[:5])
 first=matches[0]
 def phase(title,start,stop):
  i=first+start;j=min(last,first+stop)
  if i>=j:return
  a,b=frames[i],frames[j]
  group=[d for t in range(i+1,j+1) for d in skin.get(t,[])if d['valid']]
  limits=sum(v<.005 or v>.995 for v in inputs[j]['input']['rightHandControls20'][:12])
  from collections import Counter
  joint=lambda t:inputs[t]['input']['rightHandControls20'][:12]
  cmds=[tuple(joint(t)) for t in range(i+1,j+1)]
  print(name,title,'new',b['requests']-a['requests'],'unique',len(set(cmds)),'mask',Counter(frames[t]['mask']for t in range(i+1,j+1)), 'err',Counter(frames[t]['refusal'] for t in range(i+1,j+1)), 'last',*[round(x,3) for x in cmds[-1]])
 phase('initial',0,206)
 for n,t in enumerate(range(206,1250,260),1):
  phase('return'+str(n),t,min(t+110,1250))
  phase('drive'+str(n),t+110,min(t+260,1250))
