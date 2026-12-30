"""Cross-check actual synthetic desktop transfer events, independent from score and lab counters."""
import sys,json,csv
from pathlib import Path
ev=Path(__file__).resolve().parents[1]
run=ev/sys.argv[1]
rows=[['case','hand','physicsStep','phase','reason','holdId','seq','sourceEpoch','sourceSeq','explicitOpen','tracked','supported','rawRelease','valid']]
err=0;count=0
for clip in sorted((run/'pinch').glob("exchange-*-*")):
 idx=clip/'index.ndjson'
 if not idx.exists():continue
 ref=clip/'events.ndjson'
 parts=clip.name.split('-')
 if len(parts)!=3:continue
 endings=set()
 for line in ref.open(encoding='utf8'):
  if '"RecordKind":"grasp_transition"' not in line: continue
  x=json.loads(line)
  if x['GraspTransition']=='GraspReleased' and x['PreviewCommand']=='Release':
   endings.add((x['ObjectId'],x['Hand'],x['SourceEpoch'],x['Revision']))
 current=None;closed=set();observations=[]
 for i,line in enumerate(idx.open(encoding='utf8'),1):
  x=json.loads(line)
  ok=x['seq']==i and x['objectId']==int(parts[1])
  hold=x['holdId']
  if x['phase']=='start':
   ok &= current is None and hold not in closed
   current=hold
  ok &= current==hold
  if x['phase']=='hold':
   if not ok:err+=1
   continue
  if x['phase'] in {'release','cancel'}:
   current=None;closed.add(hold)
  raw=(x['objectId'],int(x['hand']=='right'),x['sourceEpoch'],x['sourceSeq']) in endings
  if raw or x['phase']=='release':ok &= raw and x['explicitOpen'] and x['tracked'] and x['phase']=='release'
  if not ok:err+=1
  rows.append([clip.name,*[x[k]for k in rows[0][1:-2]],raw,ok]);observations.append(x['phase'])
 if observations!=['start','cancel','start','release'] or current:err+=1
 print(clip.name,observations)
 count+=1
with (run/'index-check.csv').open("w",encoding="utf-8-sig",newline="") as f:csv.writer(f).writerows(rows)
print('clips',count,'mismatches',err)
sys.exit(0 if count and not err else 1)
