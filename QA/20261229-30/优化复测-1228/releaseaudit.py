"""Summarise measured windows only. Keep integration phase, score and assertion status distinct."""
import csv, re, sys
from pathlib import Path
import xml.etree.ElementTree as ET
out=csv.writer(sys.stdout,lineterminator='\n')
out.writerow('run commit sourceDelta test result seed task object hand releases phase logged expected missing negative gapMinMm worstFrame worstTick heldTicks lostWithIntent peakSlipMm taskDepthMm gc0 taskArmManualP95Ms'.split())
for name in sys.argv[1:]:
 p=Path(name+'.log')
 root=ET.parse(name+'.xml')
 head=Path(name+'.base').read_text(encoding='utf-16' if Path(name+'.base').read_bytes().startswith(b'\xff\xfe') else 'utf-8-sig').strip()
 changes=Path(name+'.patch').stat().st_size
 entries={}
 for s in p.read_text(encoding='utf8',errors='replace').splitlines():
  m=re.match(r'^\[ADL (Release|Solved|Opens|Contact|Steps)\] (UnscrewLid|CutPotato) (.*)',s)
  if not m:continue
  kind,task,line=m.groups()
  d=dict(re.findall(r'(\w+)=([\w.-]+)',line))
  entries.setdefault(task,{})[kind,d.get('id')]=d
 for task,group in entries.items():
  case='A1_Lid' if task=='UnscrewLid' else 'C_Cut'
  test=root.find('.//test-case[@name="'+case+'"]')
  if test is None:raise ValueError((task,name))
  contact=group['Contact',None]
  for k,id in group:
   if k!='Release':continue
   start=group[k,id]
   for phase in ('Release','Solved'):
    d=group.get((phase,id))
    if not d:continue
    count=int(d['samples']);expected=12*int(start['events'])
    out.writerow([name,head[:8],changes,case,test.get('result'),test.get('seed'),task,id,start['hand'],start['events'],phase,count,expected,expected-count,d['negative'],d['minMm'],d['frame'],d['tick'],contact['heldObjectTicks'],contact['lossWithIntent'],contact['slipMm'],contact['depthMm'],group['Opens',None]['gc0'],group['Steps',None]['p95']])

