"""Compare editor-only timings on a verified pair. No headset claims."""
from pathlib import Path
import csv,json,math,sys,statistics,hashlib
P=Path(__file__).resolve().parents[1]
run=P/sys.argv[1]
out=run/'per-case-cost.csv'
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def pct(seq,p):
 a=sorted(seq)
 if not a:return ''
 return round(a[math.ceil(p*len(a))-1],4)
def stat(rows,mode,case):
 group={'模式':mode,'动作':case,'有效持有样本':len(rows)}
 for key in ('sampleUs','executorUs','sampleBytes','executorBytes','editorFrameBytes','bodyPenetrationMm'):
  v=[row[key] for row in rows if key in row and row[key]>=0 and (not key.startswith('executor') or row['unique'])]
  if 'Bytes' in key and not any(v):v=[]
  for frac in (.50,.95,1.0):group[key+str(int(frac*100))]=pct(v,frac)
 return group
groups=[]
for side,folder in [('A',run/'daily/Legacy/PicoGrip'),('B',run/'daily/PicoGrip')]:
 if not folder.exists():continue
 per_case={}
 for path in sorted(folder.glob('*/trace.ndjson')):
  case=path.parent.name.split('-')[0]
  if side=='A':assert sha(path.parent/'synthetic-pair.jsonl')==sha(run/'daily/PicoGrip'/path.parent.name/'synthetic-pair.jsonl')
  previous=None
  for row in map(json.loads,path.read_text().splitlines()):
   assert row['protection']==(side=='B')
   row['unique']=row['physicsStep']!=previous
   previous=row['physicsStep']
   if not row['bound'] or row['frame']<50 or row['frame']>88 and case in ('Spike','Sustained'):continue
   per_case.setdefault(case,[]).append(row)
 for case,rows in per_case.items():groups.append(stat(rows,side,case))
 groups.append(stat(sum(per_case.values(),[]),side,'全体'))
with out.open('x',encoding='utf-8-sig',newline='') as f:
 w=csv.DictWriter(f,fieldnames=groups[0].keys());w.writeheader();w.writerows(groups)
for g in groups:
 if g['动作'] in ('全体','Lift','Rotate','Stationary'):
  print(*(g[k] for k in ('模式','动作','有效持有样本','sampleUs50','sampleUs95','executorUs50','executorUs95','editorFrameBytes50')))
