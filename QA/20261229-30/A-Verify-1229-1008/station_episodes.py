"""Verify the seven additional station inputs. Do not mix them into the two regrip recordings."""
from pathlib import Path
import re,json,csv,sys,shutil
batch=Path(__file__).resolve().parent/sys.argv[1]
records=[]
def rows(path):return [json.loads(s) for s in path.read_text(encoding='utf-8-sig').splitlines()]
for line in (batch/'unity.log').read_text(encoding='utf8',errors='replace').splitlines():
 m=re.search(r'^\[BreakfastStation\] level=(\d+) fault=(\w*) (\w+) (.+?) (C:.+?\.jsonl)$',line)
 if not m:continue
 level,fault,status,chair,o=m.groups()
 p=Path(o);q=p.with_suffix('.result.json')
 c=Path(chair)/'station-index.ndjson'
 frames=rows(c);d=rows(p);result=rows(q)[0]
 k=(result['runId'],result['session'],result['epoch'])
 assert all(k) and k[0]==Path(chair).name and all((z['runId'],z['session'],z['epoch'])==k for z in d+frames)
 assert result['input']=='Synthetic' and result['permit']=='C.station'
 conf=sum(z['action']=='confirm' for z in d)
 locked=[f for f in frames if f['kind']=='locked']
 assert locked and all(f['driveLocked'] and f['axle']==locked[0]['axle'] for f in locked)
 assert [z['kind'] for z in frames if z['kind']!='locked']==['enter','cancel' if fault else 'exit']
 assert result['status']==('aborted' if fault else 'ended')
 assert conf==((1 if fault=='disconnect' else 0) if fault else (2 if level=='3' else 1))
 assert sum(z['action']=='complete' for z in d)==int(not fault)
 out=batch/'orders'/(level+'-'+(fault or 'ok'))
 out.mkdir(exist_ok=False,parents=True)
 for path in [c,p,q]:shutil.copyfile(path,out/path.name)
 records.append([k[0],level,result['task'],fault,result['status'],result['reason'],len(locked),conf,out.name])
assert len(records)==7
with (batch/'orders/验收.csv').open('x',encoding='utf-8-sig',newline='') as f:
 w=csv.writer(f);w.writerow(['会话','关卡','订单','注入故障','最终结果','原因','驾驶锁定步','单件确认数','记录子目录']);w.writerows(records)
print([(r[2],r[3],r[4],r[6],r[7])for r in records])
