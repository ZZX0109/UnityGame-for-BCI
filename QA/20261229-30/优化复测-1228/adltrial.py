from pathlib import Path
import sys,re,csv,collections
w=csv.writer(sys.stdout,lineterminator='\n')
fields='samples peakOwners heldObjectTicks lossWithIntent depthMm slipMm duration renderFps frames p50 p95 maxTicks worst'.split()
w.writerow(['run','task','trial','score','result']+fields)
for run in sys.argv[1:]:
 name=Path(run+'.log')
 counts=collections.Counter()
 data={}
 for line in name.open(encoding='utf-8-sig',errors='replace'):
  m=re.match(r'^\[ADL (Contact|Timing|Result)\] (\w+) (.*)',line)
  if not m:continue
  kind,task,content=m.groups()
  if kind=='Contact':data[task]={}
  d=data.setdefault(task,{})
  d.update(dict(re.findall(r'(\w+)=([^ ]+)',content)))
  if kind=='Result':
   counts[task]+=1
   w.writerow([run,task,counts[task],d.get('score',''),content.split(' ',2)[-1]]+[d.get(k,'')for k in fields])
   del data[task]
