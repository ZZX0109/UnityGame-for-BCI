"""Local, synthetic-only commands. No initial body state, ownership, score or permission is injected."""
from pathlib import Path
import json,hashlib
ev=Path(__file__).resolve().parents[1]
folder=ev/'Synthetic'
folder.mkdir(exist_ok=False)
files={}
for name,expected in (('exchange-406-Left',539),('exchange-407-Right',1724)):
 source=ev/'repeat12'/'pinch'/name/'events.ndjson'
 dest=folder/(name+'.ndjson')
 rows=[];step=55
 for line in source.open('rb'):
  if b'"kind":"input"' not in line:continue
  x=json.loads(line);step+=1
  assert x['session']==name and x['source']=='SyntheticDesktop' and x['schema']=='hoi/2'
  assert x['step']==step and abs(x['dt']-.02)<1e-7 and x['targets']==[404,405,406,407]
  assert x['left'] and x['right'] and x['rightSource']=='MANUAL'
  rows.append(line)
 assert len(rows)==expected
 dest.write_bytes(b''.join(rows))
 files[name]=dict(rows=len(rows),first=56,last=step,sourceSHA256=hashlib.sha256(source.read_bytes()).hexdigest(),sha256=hashlib.sha256(dest.read_bytes()).hexdigest())
(folder/'manifest.json').write_text(json.dumps(files,indent=2))
print(files)
