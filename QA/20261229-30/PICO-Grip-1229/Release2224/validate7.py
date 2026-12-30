"""Editor ReleaseRecord aggregate is a float sum of axis caps, not the actual applied force.
Retain raw input and emit standards-compliant companion, no replacement numerical value for overflow.
"""
from pathlib import Path
import json,sys,hashlib
b=Path(__file__).resolve().parent.parent/sys.argv[1]
def reject(x):raise ValueError(x)
files=sorted((b/'daily').rglob('retire.ndjson'))
assert len(files)==14*int(sys.argv[2])
overflow=0
docs=[]
for f in files:
 lines=f.read_text(encoding='utf-8-sig').splitlines()
 assert len(lines)==4
 for i,line in enumerate(lines):
  invalid='"maximum":Infinity' in line
  if invalid:
   assert i==0
   overflow+=1
   line=line.replace('"maximum":Infinity','"maximum":null')
  x=json.loads(line,parse_constant=reject)
  if i>0:assert x['maximum']==0 and not x['unbounded']
  docs.append(dict(raw=str(f.relative_to(b)),rawSha256=hashlib.sha256(f.read_bytes()).hexdigest(),sumOverflow=invalid,**x))
with (b/'retire-validated.ndjson').open('x',encoding='utf-8')as o:
 for x in docs:o.write(json.dumps(x,allow_nan=False)+'\n')
print('snapshots',len(docs),'sum cap overflow before release',overflow,'after',0)
