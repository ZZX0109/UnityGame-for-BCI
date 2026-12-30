"""Audit every ReleaseRecord field with a strict JSON reader. Retain historical non-JSON entries as negative controls."""
import json,hashlib,sys,math,csv
from pathlib import Path
folder=Path(__file__).resolve().parent
p=folder.parent
b=p/sys.argv[1];n=int(sys.argv[2])
def invalid(x):raise ValueError(x)
def hash(f):return hashlib.sha256(f.read_bytes()).hexdigest()
files=sorted((b/'daily').rglob('retire.ndjson'))
assert len(files)==14*n
rows=[];bad=0
for f in files:
 baseline=p/'r7Stage'/f.relative_to(b)
 assert hash(f.parent/'synthetic-pair.jsonl')==hash(baseline.parent/'synthetic-pair.jsonl')
 assert hash(f.parent/'cadence.txt')==hash(baseline.parent/'cadence.txt')
 a=baseline.read_text(encoding='utf-8-sig').splitlines()
 c=f.read_text(encoding='utf-8-sig').splitlines()
 assert len(a)==len(c)==4
 for i,(old,line) in enumerate(zip(a,c)):
  try:json.loads(old,parse_constant=invalid)
  except ValueError:
   assert i==0 and '"maximum":Infinity'in old
   bad+=1
  x=json.loads(line,parse_constant=invalid)
  assert x['stage']==('before','cleared','disconnected','retired')[i]
  assert x['invalidAxes']==x['unboundedAxes']==0 and x['finiteAxes']==(63 if i<3 else 0)
  assert x['gravity'] and x['maximum']>=0 and math.isfinite(x['maximum'])
  if i:assert x['spring']==x['damper']==x['maximum']==0
  rows.append(dict(trial=f.parent.name,arm='A'if 'Reference'in f.parts else 'B',slot=i,**{k:x[k]for k in ['step','stage','free','gravity','finiteAxes','unboundedAxes','invalidAxes','maximum','spring','damper','attached']}))
assert bad==len(files)
with (b/'finite.csv').open('x',encoding='utf-8-sig',newline='')as out:
 w=csv.DictWriter(out,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
print(len(rows),'records, invalid constants',bad,'-> 0, largest finite sum',max(x['maximum']for x in rows))
