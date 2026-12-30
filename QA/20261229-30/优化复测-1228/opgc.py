import sys,json,csv
from pathlib import Path
from collections import Counter
w=csv.writer(sys.stdout,lineterminator='\n')
w.writerow('run case stepdelta frames median_B p95_B peak_B mean_B sum_MB'.split())
for run in sys.argv[1:]:
 for path in sorted(Path(run+'-operator').glob('input-*/events.ndjson')):
  prev={};groups={}
  for line in path.open(encoding='utf-8-sig'):
   if '"previousFrameGcBytes"' not in line:continue
   r=json.loads(line);f=r['frame'];v=r['previousFrameGcBytes']
   prev[f]=r['step']
   if v<0 or f-1 not in prev or f-2 not in prev:continue
   groups.setdefault(prev[f-1]-prev[f-2],[]).append(v)
  for k,a in sorted(groups.items()):
   a.sort();n=len(a)
   w.writerow([run,path.parent.name,k,n,a[n//2],a[int(.95*(n-1))],a[-1],round(sum(a)/n),round(sum(a)/1e6,2)])


