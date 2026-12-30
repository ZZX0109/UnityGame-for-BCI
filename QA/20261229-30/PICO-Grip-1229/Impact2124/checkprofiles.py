from pathlib import Path
import json,sys,collections
folder=Path(__file__).resolve().parent.parent/sys.argv[1]
settings={'Base12':(.0012,6),'Base16':(.0016,6),'Velocity12':(.0008,12)}
seen=collections.Counter()
for f in (folder/'daily').rglob('trace.ndjson'):
 tag=next(part[5:] for part in f.parts if part.startswith('Probe'))
 ref='Reference'in f.parts
 t=[json.loads(v)for v in f.read_text(encoding='utf-8-sig').splitlines()]
 start=next(i for i,r in enumerate(t) if r['bound'])
 end=next(i for i,r in enumerate(t[start:],start) if not r['bound'])
 assert all(r['linearSpring']==1200 and r['velocityIterations']==(settings[tag][1] if i>=end and not ref else 6) and abs(r['baseContactOffset']-(settings[tag][0] if i>=end and not ref else .0008))<1e-9 for i,r in enumerate(t))
 seen[(tag,ref)]+=1
print('configuration audit',seen)
