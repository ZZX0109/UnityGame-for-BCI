import sys,csv,json,hashlib
from pathlib import Path
w=csv.writer(sys.stdout,lineterminator='\n')
w.writerow('run hand diameter repeat lane result success lifted p95_ms quality validCount autonomous seq_ok simulation terminal_match attempts_sha256 events_sha256'.split())
for name in sys.argv[1:]:
 for r in csv.DictReader(open(name+'-assess/matrix.csv',encoding='utf-8-sig')):
  p=Path(r['folder'])
  assert p.is_dir(),r
  files=[(p/f).read_bytes() for f in ('attempts.csv','events.ndjson')]
  a,=csv.DictReader(files[0].decode('utf-8-sig').splitlines())
  e=[json.loads(t) for t in files[1].decode('utf-8-sig').splitlines()]
  end=e[-1]
  seq=[i['seq'] for i in e]
  assert a['session']==p.name and a['hand']==r['hand']
  w.writerow([name,r['hand'],r['diameter'],r['repeat'],a['lane'],r['result'],r['success'],r['observedLift'],r['p95CoreMs'],a['quality'],a['validCount'],a['autonomous'],seq==list(range(seq[0],seq[0]+len(seq))),all(i['source']=='Simulation' for i in e),end['phase']=='End' and end['detail']==a['result']==r['result'],*[hashlib.sha256(f).hexdigest() for f in files]])

