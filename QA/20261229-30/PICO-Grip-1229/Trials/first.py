from pathlib import Path
import csv,hashlib,json,sys
base=Path(__file__).resolve().parents[1]
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def read(folder,action):
 path=folder/'daily/PicoGrip'/action
 ticks=[json.loads(x) for x in (path/'trace.ndjson').read_text().splitlines()]
 records=[json.loads(x) for x in (path/'executor.ndjson').read_text().splitlines()]
 return {t['frame']:t for t in ticks},records,digest(path/'synthetic-pair.jsonl')
def states(row):
 def flag(field):return '持有' if row[field] else '已解绑'
 return flag('bound')+' / '+flag('other')
a,b=[base/n for n in sys.argv[1:3]]
out=b/'first.md'
source=['# 最早异常帧对照','', '**PICO 未复测**。Unity 编辑器的合成回放。DailyTaskLab 的倒牛奶，左手杯 1，右手奶瓶 2，输入 72 Hz。第 90 帧在已授权接触后的左侧手掌目标上注入 120 mm 上跳。实际刚体和碰撞器不重定位。连续异常组在后续帧继续注入，直至失去绑定。', '', '表内先左杯、再右瓶。断帧表示原实验已失败停止，不补写后续状态。第 154 帧开始开指，后续第一个非零变化为 155。']
for case in ('Spike','Sustained'):
 source+=['','## '+('一次候选异常' if case=='Spike' else '持续候选异常'),'']
 for trial in range(1,4):
  action=f'{case}-{trial}'
  x,e,sha=read(a,action);y,f,sha2=read(b,action)
  assert sha==sha2
  assert x[89]['bound'] and x[89]['other'] and y[89]['bound'] and y[89]['other']
  assert not x[90]['bound'] and not x[90]['other'] and x[90]['fault']
  assert y[90]['bound'] and y[90]['other']
  assert all(t['other'] and t['secondGeneration']==y[89]['secondGeneration'] for i,t in y.items() if 89<=i<=154)
  assert y[91]['bound']==(case=='Spike')
  assert not any(t['success'] for t in y.values())
  source += [f'第 {trial} 对 · 同源 SHA-256 \x60{sha}\x60','','| 输入帧 | 基线两手 | 候选两手 | 候选正常放杯 | 杯位置误差 mm |','|---:|---|---|---|---:|']
  for i in (33,89,90,91,92,154,158,159,161):
   v=y[i];err=f"{v['slipMm']:.3f}" if v['bound'] else '—'
   source+=[f"| {i} | {states(x[i]) if i in x else '断帧'} | {states(v)} | {'是' if v['released'] else '否'} | {err} |"]
  def end(rows):return '，'.join(str(r['object_id'])+' '+r['terminal'] for r in rows if r['terminal'] not in ('None','',None))
  source+=['',f"基线执行器 {end(e)}。候选执行器 {end(f)}。",'',f"[基线轨迹](../{a.name}/daily/PicoGrip/{action}/trace.ndjson) · [候选轨迹](daily/PicoGrip/{action}/trace.ndjson) · [执行器](daily/PicoGrip/{action}/executor.ndjson)",'']
source+=['## 拒绝瞬间','','下表截取该批次内部最早一条左杯拒绝，时间从各自回放起点计。候选误差与已批准目标误差分别计算。超过约 80 mm 的是候选值。','', '| 批次 | 时间 s | 动态观测 revision | 候选误差 mm | 刚体对已批准目标误差 mm | 上限 mm | 拒绝时物理绑定 |','|---|---:|---:|---:|---:|---:|---|']
for folder in (a,b):
 for path in sorted((folder/'windows').glob('*.jsonl')):
  row=next((x for x in map(json.loads,path.read_text().splitlines()) if x['side']==0 and x['phase']=='sample' and x.get('refusal')=='SlipExceeded'),None)
  if row:
   assert row['bound'] and row['validBinding'] and row['revision']==90
   source+=[f"| [{folder.name}](../{folder.name}/windows/{path.name}) | {row['stamp']:.3f} | {row['revision']} | {1000*row['candidateErrorM']:.3f} | {1000*row['actualErrorM']:.3f} | {1000*row['maxSlipM']:.1f} | 有 |"]
   break
 else:raise AssertionError(folder)
source+=['','这能证明候选拒绝与真实脱落是两类事件。头显上的实际首因需要现场日志。']
with out.open('x',encoding='utf8') as f:f.write('\n'.join(source)+'\n')
print(out)
