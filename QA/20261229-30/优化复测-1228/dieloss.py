import csv,json,sys
from pathlib import Path
w=csv.writer(sys.stdout,lineterminator='\n')
w.writerow('run step held phase reason mask requests minMm thumb index middle ring little'.split())
for run in sys.argv[1:]:
 path=max(Path(run+'-operator').glob('input-Die-*/events.ndjson'),key=lambda x:x.stat().st_size)
 skin={};train={}
 for l in path.open(encoding='utf-8-sig'):
  if '"kind":"skin"'in l:
   d=json.loads(l)
   if d['hand']==1:skin.setdefault(d['step'],{})[d['digit']]=d
  elif '"kind":"training"' in l:
   d=json.loads(l);train[d['step']]=d
 last=max(k for k,v in skin.items() if any(d['held'] for d in v.values()))
 for k in range(last-30,last+5):
  if k not in skin:continue
  v=skin[k];a=train[k]
  w.writerow([run,k,int(any(d['held'] for d in v.values())),a['phase'],a['refusal'],a['mask'],a['requests'],round(min(d['minimumFullSkinM'] for d in v.values())*1000,4),*[round(v[i]['gap']*1000,3)for i in range(5)]])
