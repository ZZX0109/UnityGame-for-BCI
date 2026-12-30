"""Compare both tool paths without counting a practice trial as a formal hold."""
from pathlib import Path
import csv,sys,json,hashlib,collections
ev=Path(__file__).resolve().parents[1]
source=ev.parent/'Opt/evidence/HOI'
def read(p):
 gaps=collections.defaultdict(list)
 intents=set()
 steps={}
 for raw in p.open(encoding='utf-8-sig'):
  if '"kind":"' not in raw:continue
  d=json.loads(raw)
  kind=d['kind']
  if kind=='initial' and d['id']==605:size=d['dimensions']
  if kind=='task':steps[d['step']]=d
  if kind=='input' and d['right']:intents.add(d['step'])
  if kind=='skin' and d['id']==605 and d['hand']==1:gaps[d['step']].append(d)
 practice={s['practice'] for s in steps.values()}
 assert len(practice)==1
 active=sorted(intents & gaps.keys())
 assert active and all(len(gaps[k])==5 for k in active)
 held=[k for k in active if any(a['held'] for a in gaps[k])]
 def distances(k):return sorted(a['gap']*1000 for a in gaps[k])
 k=min(active,key=lambda n:distances(n)[1])
 return [p.parent.name,practice.pop(),*(round(1000*size[i],2) for i in 'xyz'),active[0],active[-1],len(held),held[0] if held else '',k,*(round(v,5) for v in distances(k)[:3]),max(d['slices'] for d in steps.values()),steps[max(steps)]['status'],hashlib.sha256(p.read_bytes()).hexdigest()]
for run in sys.argv[1:]:
 root=ev/run
 start=(root/'args.txt').stat().st_mtime
 end=(root/'exit.txt').stat().st_mtime
 files=sorted(p for p in source.glob('input-CutPotato-*/events.ndjson') if start<=p.stat().st_mtime<=end)
 rows=[read(p) for p in files]
 assert len(rows)==2 and {r[1] for r in rows}=={True,False},files
 with (root/'单手与双手切片.csv').open('x',encoding='utf-8-sig',newline='') as f:
  w=csv.writer(f)
  w.writerow('本机轨迹,练习,工具Xmm,工具Ymm,工具Zmm,意图起步,末步,持有步,首次持有,次近距离最小步,最近mm,次近mm,第三mm,片数,末状态,轨迹SHA256'.split(','))
  w.writerows(rows)
 for r in rows:print(run,r[:-1])
