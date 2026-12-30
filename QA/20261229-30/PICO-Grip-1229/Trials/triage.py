"""Summarize ADL grip incidents locally. Never merge replay with device observations."""
from pathlib import Path
import argparse,json,csv,sys
from collections import Counter,defaultdict
cli=argparse.ArgumentParser()
cli.add_argument('folder',type=Path,help='directory of grip-live-... or grip-replay-... jsonl files')
cli.add_argument('dest',type=Path)
cli.add_argument('--source',required=True,choices=('LIVE','REPLAY'))
args=cli.parse_args()
def read(p):
 return map(json.loads,p.read_text(encoding='utf-8-sig').splitlines())
results=[]
counts=Counter()
groups=defaultdict(list)
for path in sorted(args.folder.glob('grip-*.jsonl')):
 if not path.name.startswith('grip-'+args.source.lower()+'-'):raise AssertionError('unexpected input source; isolate streams')
 groups[path.stem.rsplit('-',1)[0]].append(path)
if not groups:raise SystemExit('no matching diagnostic windows')
for key,files in groups.items():
 seen=set();groupsides=[[],[]]
 for path in files:
  for r in read(path):
   assert r['source']==args.source and r['side'] in (0,1)
   fields=('now','phase','side','dyn','physics','revision','signal','id','sourceEpoch')
   k=tuple(r.get(x) for x in fields)
   if k in seen:counts['overlap']+=1;continue
   seen.add(k)
   assert r['count']==int(r['bits']).bit_count(),(key,k)
   r['file']=path.name
   groupsides[r['side']].append(r)
 for side,series in enumerate(groupsides):
  if not series:continue
  seq=sorted(series,key=lambda r:r['now'])
  events=[r for r in seq if r.get('signal') and r['phase'] not in ('stop','reset','before-clear')]
  acquired=[r for r in seq if r['bound'] and r['validBinding']]
  first=acquired[0] if acquired else None
  priority=[r for r in events if r['signal'] not in ('Bound','TouchOnly','SupportWeak') and
            (not first or r['now']>=first['now'])]
  if not first and not events:continue
  cause=priority[0] if priority else (events[-1] if events else first)
  rolled=[r for r in seq if r['phase']=='before-clear']
  causeCode=cause['signal'] or 'Unknown'
  if rolled and not priority:causeCode='Collateral' if rolled[0].get('collateral') else rolled[0].get('signal') or 'GlobalClear'
  elif not first and causeCode=='TouchOnly':causeCode='Unacquired'
  movement='未知'
  if causeCode=='GraspReleased' and any(r['opening']=='opening' and r['phase']=='sample' and 0<=cause['now']-r['now']<=.15 for r in seq):movement='张手趋势'
  loss=next((r for r in seq if first and r['now']>=first['now'] and not r['bound'] and r['phase'] in ('sample','after-failure','physics')),None)
  terminal=next((r for r in seq if r.get('action') in ('GraspCancelled','GraspReleased')),None)
  firstHard=next((r for r in seq if r.get('signal') in ('SlipExceeded','SlipDropped','SupportLost','TrackingLost','Partial','SessionLost','ConstraintLost','RecoveryTimeout')),None)
  field=firstHard or cause
  # The offline source step, not an invented device time. Live traces use receipt wall time.
  def stamp(r):return r['now'] if args.source=='LIVE' else r['stamp']
  before=sum(1 for r in seq if r['phase']=='sample' and r['fresh'] and 0<stamp(field)-stamp(r)<=.5+1e-6)
  after=sum(1 for r in seq if r['phase']=='sample' and r['fresh'] and 0<stamp(r)-stamp(field)<=.5+1e-6)
  counts[(causeCode,side)]+=1
  results.append(dict(文件=field['file'],输入=args.source,任务=field['task'],启用防护=field.get('protection',''),容错ms=field.get('recoveryMs',''),
      侧='左' if side==0 else '右',物体=field['id'],名称=field['body'],观察过绑定=bool(first),首事件=causeCode,
      发生时刻=stamp(field),动态序号=field['dyn'],revision=field['revision'],物理步=field['physics'],数据年龄ms=field['ageMs'],
      实际关节数=field['count'],有效关节位=field['bits'],支撑位=field['support'],确认位=field['mask'],
      目标更新拒绝=field['refusal'],候选偏差mm=round(field['candidateErrorM']*1000,4) if field['proposed'] else '',
      原目标偏差mm=round(field['actualErrorM']*1000,4) if field['bound'] else '',
      前半秒新样本=before,后半秒新样本=after,主动张手=movement,
      解绑观测=stamp(loss) if loss else '',物权终态=terminal['action'] if terminal else '未观察',
      全局清理=bool(rolled),连带清理=any(r.get('collateral') for r in rolled),
      故障首侧=rolled[0].get('causeSide','') if rolled else '',故障物体=rolled[0].get('causeObject','') if rolled else ''))
if not results:raise SystemExit('no diagnostic incident or binding')
with args.dest.open('x',encoding='utf-8-sig',newline='') as f:
 w=csv.DictWriter(f,fieldnames=results[0]);w.writeheader();w.writerows(results)
print('streams',len(groups),'hand rows',len(results),'summary',dict(counts))
