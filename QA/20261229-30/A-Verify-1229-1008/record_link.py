from pathlib import Path
import re,json,sys,shutil
here=Path(__file__).resolve().parent
batch=here/sys.argv[1]
log=(batch/'unity.log').read_text(encoding='utf8',errors='replace')
for status,chair,order in re.findall(r'^\[BreakfastStation\] (completed|aborted) (.+?) (C:.+?\.jsonl)$',log,re.M):
 folder=Path(chair)
 order=Path(order)
 dest=batch/'episodes'/status
 dest.mkdir(parents=True,exist_ok=False)
 assert folder.name in str(json.loads(order.read_text(encoding='utf-8-sig').splitlines()[0])['runId'])
 for file in [order,order.with_suffix('.result.json'),folder/'station-index.ndjson',folder/'events.csv',folder/'session.json',folder/'drive.csv']:
  if file.exists():shutil.copyfile(file,dest/file.name)
 result=json.loads(order.with_suffix('.result.json').read_text(encoding='utf-8-sig'))
 frames=[json.loads(s) for s in (dest/'station-index.ndjson').read_text(encoding='utf-8-sig').splitlines()]
 locked=[f for f in frames if f['kind']=='locked']
 assert locked and all(f['driveLocked'] and f['axle']==locked[0]['axle'] for f in locked)
 assert result['runId']==folder.name and all(f['runId']==result['runId'] for f in frames)
 print(status,folder.name,result['status'],len(locked),[f['kind'] for f in frames if f['kind']!='locked'])
