import sys,json,pathlib,csv
def summary(path):
 metrics=[[],[],[],[]]
 for line in path.open(encoding='utf-8-sig'):
  if '"step_cost"' in line:
   d=json.loads(line)
   metrics[0].append(d['armMs']+d['manualMs'])
   metrics[1].append(d['observerMs'])
  elif '"previousFrameGcBytes"' in line:
   g=json.loads(line)['previousFrameGcBytes']
   if g>=0:metrics[2].append(g)
  elif '"contactAndPhysicsBytes"' in line:metrics[3].append(json.loads(line)['contactAndPhysicsBytes'])
 def describe(a):
  a.sort()
  return [len(a),*(round(a[int((len(a)-1)*q)],3) for q in (.5,.95,1))] if a else [0,'','','']
 return [path.parents[1].name,path.parent.name]+sum(map(describe,metrics),[])
out=csv.writer(sys.stdout,lineterminator='\n')
out.writerow(['run','scenario']+[n+'_'+q for n in ['armManualMs','observerMs','renderGCBytes','manualBytes'] for q in ['n','median','p95','max']])
for run in sys.argv[1:]:
 for path in sorted(pathlib.Path(run+'-operator').glob('input-*/events.ndjson')):
  out.writerow(summary(path))
