import sys,csv
from pathlib import Path
o=csv.writer(sys.stdout,lineterminator='\n')
o.writerow("run frame deskMs contactMs oppositeMs fingerMs vesselMs minimumMs sampleMs bakeMs".split())
for run in sys.argv[1:]:
 for l in Path(run+'.log').read_text(encoding='utf-8-sig',errors='replace').splitlines():
  if not l.startswith("COST "):continue
  _,frame,desk,contact,hz,*v=l.split()
  o.writerow([run,frame,round(float(desk),3),round(float(contact),3),*[round(float(x)*1000/int(hz),3) for x in v]])
