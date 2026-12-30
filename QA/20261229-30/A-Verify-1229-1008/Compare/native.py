"""Index completed Unity batches, preserving separate process, console, fixture and case states."""
from pathlib import Path
import hashlib,json,sys,re,csv
from xml.etree import ElementTree as ET
from collections import Counter
ev=Path(__file__).resolve().parents[1]
def digest(path):return hashlib.sha256(path.read_bytes()).hexdigest() if path.is_file() else ""
def read(path):return path.read_text(encoding='utf-8-sig',errors='replace').strip()
for batch in sys.argv[1:]:
 d=ev/batch
 if not (d/'exit.txt').exists() or not (d/'tests.xml').exists():
  print('incomplete',batch)
  continue
 x=ET.parse(d/'tests.xml').getroot()
 cases=list(x.iter('test-case'))
 stats=Counter(c.get('result') for c in cases)
 log=read(d/'unity.log')
 errors=re.compile(r"^(?:\S*Exception:|Error:|Assertion failed|.*error CS\d{4}:|Fatal error|Crash!!!|Couldn't create a Convex Mesh)",re.M)
 lines=[(n,l) for n,l in enumerate(log.splitlines(),1) if errors.match(l)]
 with (d/'console-summary.csv').open("w",encoding="utf-8-sig",newline="") as f:
  w=csv.writer(f);w.writerow(['行号','信息']);w.writerows(lines)
 info=dict(sha=read(d/'base.txt'),process=read(d/'exit.txt'),results=stats,actual=len(cases),xml=x.get('total'),
           duration=x.get("duration"),xmlSHA=digest(d/'tests.xml'),logSHA=digest(d/'unity.log'),
           consoleLines=len(lines),partialHull=log.count("Couldn't create a Convex Mesh"))
 assert len(cases)==int(x.get('total'))
 (d/'native-summary.json').write_text(json.dumps(info,indent=2))
 print(batch,info['process'],len(cases),dict(stats),'console lines',len(lines),'partial hull',info['partialHull'])
 for t in cases:
  if t.get('result')=='Failed':
   print(t.get('name'),(t.findtext('failure/message')or'').strip().replace('\n',' ')[:130])
 if (d/'bench').is_dir() and any((d/'bench').glob('bench-*.json')):
  before=Path('D:/NeuralifeQA/NextEvidence/BenchNext')
  names=sorted(set(p.name for folder in (before,d/'bench') for p in folder.glob('bench-*.json')))
  with (d/'bench-hashes.csv').open("w",encoding='utf-8-sig',newline="") as f:
   w=csv.writer(f);w.writerow(['输入和任务','原基线SHA256','候选SHA256','逐字节相同']);same=0
   for name in names:
    a=digest(before/name);b=digest(d/'bench'/name)
    w.writerow([name,a,b,bool(a) and a==b]);same+=bool(a) and a==b
  print('bench identical',same,'/',len(names))

