"""A review of one C station and one D exercise. No scoring or control input."""
import csv,json,sys,math
from pathlib import Path
from collections import Counter
def require(x,reason):
 if not x:raise ValueError(reason)
def check(c,d,result):
 require(len(c)>=4 and d and result,'missing logs')
 identity=c[0]['runId'],c[0]['session'],c[0]['epoch']
 require(all(identity) and all((r['runId'],r['session'],r['epoch'])==identity for r in [*c,*d,result]),'foreign run/session or stale epoch')
 for rows,col,time in ((c,'sequence','sourceTime'),(d,'seq','ms')):
  require(all(math.isfinite(r[time]) and r[time]>=0 for r in rows),'timestamp')
  require(all(i[col]<j[col] and i[time]<=j[time] for i,j in zip(rows,rows[1:])),'duplicate or out of order')
 require(c[0]['kind']=='enter' and len([r for r in c if r['kind']=='enter'])==1,'entry')
 require(result['status'] in ('ended','aborted') and result['permit']=='C.station','terminal')
 success=result['status']=='ended'
 end='exit' if success else 'cancel'
 require([r['kind'] for r in c if r['kind']!='locked']==['enter',end,'reauthorized','first_motion'],'order or multiple terminals')
 require(c[-3]['physicsStep'] < c[-2]['physicsStep'] < c[-1]['physicsStep'],'unauthorized motion')
 require(c[-2]['reason']=='regrip' and c[-2]['fresh'],'no new input')
 locked=c[:-3]
 require(all(r['vehicleId']=='E50' and r['driveLocked'] and r['docked'] and r['fresh'] for r in locked),'bad permit')
 require(all(r['axle']==c[0]['axle'] and r['heading']==c[0]['heading'] for r in c[:-1]),'drift while locked')
 events=Counter(r['action'] for r in d)
 require(events['contact']==1 and events['cleared']==1 and events['lift']==1,'incomplete fixture')
 require(events['confirm']==events['complete']==int(success) and events['aborted']==int(not success),'score or cancellation')
 if success:
  require(result['handsFree'] and not result['pending'] and c[-3]['result']['holdId']==str(result['holdId']),'unresolved hand')
  require(d[-1]['action']=='complete' and not events['cancel'],'terminal not clean')
 else:require(d[-1]['action']=='aborted' and events['cancel']==1,'missing fault')
 return [*identity,result['input'],result['layout'],result['seed'],result['status'],len(locked)-1,max(r['boxMm'] for r in d),events['confirm'],events['cancel'],d[-1]['ms'],c[-2]['physicsStep'],c[-1]['physicsStep']]
def read(folder):
 def rows(file):return list(map(json.loads,file.read_text(encoding='utf-8-sig').splitlines()))
 return rows(folder/'station-index.ndjson'),rows(next(folder.glob('order-*.jsonl'))),rows(next(folder.glob('*.result.json')))[0]
if __name__=='__main__':
 import copy
 folder=Path(__file__).resolve().parent/sys.argv[1]/'episodes'
 with (folder/'对照.csv').open('w',encoding='utf-8-sig',newline='') as f:
  out=csv.writer(f)
  out.writerow('runId session epoch 输入 布局 种子 终态 锁定步 拨盒毫米 确认次数 取消次数 订单模拟毫秒 重新授权步 首次移动步'.split())
  for name in ('completed','aborted'):
   args=read(folder/name)
   row=check(*args);print(row);out.writerow(row)
   for k,v in [('epoch',-1),('session','expired'),('driveLocked',False),('fresh',False),('sequence',1),('heading',180)]:
    c,d,result=copy.deepcopy(args);c[1][k]=v
    try:check(c,d,result)
    except ValueError:continue
    raise AssertionError(k)
 print('12 offline negative controls rejected')
