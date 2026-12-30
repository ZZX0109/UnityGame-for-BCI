import csv,sys,re
from pathlib import Path
out=csv.writer(sys.stdout,lineterminator='\n')
out.writerow('run task result physicsSynced unsynced armManualP95Ms worstArmManualFrame ownersAtPeak armMs manualMs slowestAdvanceFrame slowestAdvanceIntervalMs heldTicks lostWithIntent maxDepthMm slipMm'.split())
for label in sys.argv[1:]:
 state={}
 for line in Path(label+'.log').read_text(encoding='utf8',errors='replace').splitlines():
  m=re.match(r'^\[ADL (Contact|Steps|Peak|Timing|Result)\] (\w+) (.*)',line)
  if not m:continue
  key,name,values=m.groups()
  if key=='Contact':state={}
  if key not in state:state[key]=dict(re.findall(r'(\w+)=([\w.\-]+)',values))
  if key=='Result':
   def get(k,fields):return [state.get(k,{}).get(f,'') for f in fields.split()]
   out.writerow([label,name,*get(key,'score'),*get('Steps','synced unsynced p95'),*get('Peak','frame owners arm manual'),*get('Steps','intervalPeakFrame'),*get('Timing','worst'),*get('Contact','heldObjectTicks lossWithIntent depthMm slipMm')])
   state={}
