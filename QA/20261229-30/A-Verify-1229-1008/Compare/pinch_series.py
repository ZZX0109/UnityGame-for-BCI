"""Track initial dual support, first lost owner and final release. Preserve truncated clips."""
from exchange_window import read,window,root
from pathlib import Path
import sys,csv,json
for run in sys.argv[1:]:
 dest=root/run;dest.mkdir(exist_ok=True)
 results=[["case","firstSupport","firstOwnerLoss","receiverHeld","separating","lastStep","lastState","clip"]]
 for clip in sorted((root.parent/run/'pinch').glob('exchange-*-*')):
  if not (clip/'events.ndjson').is_file():continue
  d=read(run,clip.name)
  pts=d['steps']
  phases=d['transitions']
  sep=next((t for t,v in phases if v=='Separating'),None)
  rec=next((t for t,p in pts.items() if p[0]['held']),None)
  drop=next((t for t,v in phases if v=='Released'),None)
  touch=next((t for t,p in pts.items() if p[0]['mask'].bit_count()>=2 and not p[0]['refusal']),None)
  end=max(pts)
  pivot=(sep+1 if sep else drop) or end
  record=window(clip.name,d,pivot,dest)
  (dest/(clip.name+'.json')).write_text(json.dumps(record,indent=2),encoding="utf8")
  results.append([clip.name,touch,drop,rec,sep,end,pts[end][0]['state'],record["observed"]])
  print(results[-1])
 with (dest/'window.csv').open('x',encoding='utf-8-sig',newline='') as f:csv.writer(f).writerows(results)
