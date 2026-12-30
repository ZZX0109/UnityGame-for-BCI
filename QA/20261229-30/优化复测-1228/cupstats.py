from pathlib import Path
import sys,csv,json
w=csv.writer(sys.stdout,lineterminator="\n")
w.writerow("run trial hand grab lift release placed stable drops peak_mm penetration_steps".split())
for arg in sys.argv[1:]:
 for line in Path(arg+'.log').read_text(encoding='utf8',errors='ignore').splitlines():
  if not line.startswith('C:/') or 'NL-OTH' not in line:continue
  p=Path(line)/'events.jsonl'
  if not p.exists():continue
  r=[json.loads(t) for t in p.read_text(encoding='utf-8-sig').splitlines()]
  for id in (101,102):
   e={t['event']:t for t in r if t.get('object_id')==id}
   if 'grab' not in e:continue
   f=next((t for t in r[-1].get('last_frame',[]) if t['object_id']==id),{})
   w.writerow([arg,p.parent.name,e['grab']['side'],*[e.get(i,{}).get('step') for i in ('grab','lift','release','placed')],f.get('stable_steps'),f.get('drops'),round(f.get('peak_m',0)*1000,5),f.get('penetration_steps')])

