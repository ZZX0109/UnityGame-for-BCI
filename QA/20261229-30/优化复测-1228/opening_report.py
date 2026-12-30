"""Build local evidence only from saved runs. Do not combine suite counts."""
from pathlib import Path
import sys, subprocess, io, csv, xml.etree.ElementTree as ET
here=Path(__file__).resolve().parent
out,focus,*runs=sys.argv[1:]
assert focus in runs and all(s.replace('-','').isalnum() for s in runs+[out])
def read(s):
 return (here/s).read_text(encoding='utf-8-sig').strip()
def link(name,title=None):
 assert (here/name).is_file(),name
 return f'[{title or name}]({name})'
def run(tag):
 t=ET.parse(here/(tag+'.xml')).getroot()
 delta=(here/(tag+'.patch')).stat().st_size
 return ' '.join([link(tag+'.xml',tag+' '+t.get('passed')+'/'+t.get('total')),link(tag+'.base',read(tag+'.base')[:8]),link(tag+'.patch','差异') if delta else '无源码差异',link(tag+'.log','日志')])
def table(script,suffix):
 text=subprocess.check_output([sys.executable,script,*runs],encoding='utf8',cwd=here)
 f=here/(out+'-'+suffix+'.csv')
 with f.open('x',encoding='utf-8-sig') as dst:dst.write(text)
 return link(f.name),list(csv.DictReader(io.StringIO(text)))
window,rows=table('releaseaudit.py','window')
times,_=table('adlcost.py','cost')
peaks,_=table('depthcompare.py','peak')
selected=[r for r in rows if r['run']==focus]
assert len(selected)==6
lines=['# 切片与拧盖 · 松手接触回归','',
 'Opt · optimization/hands-unified-1228 · Unity 2022.3.62f3c1 · PhysicalGraspLab · Win64 PlayMode。均为桌面预设。真人待手测，真实设备 BLOCKED。',
 '','从确有物权到主动松手的第一个无物权步开始，连续核对 12 个物理步。每步先读取授权蒙皮与物体的有符号间隙，再对同一蒙皮按 PhysX 解算后的物体姿态复算。正值为分离，负值为穿入。物体 607 是瓶盖，603 是土豆，605 是刀柄。两个时点按同一步配对，不累计为独立样本。','',
 '## 每组原始运行','','| 版本与报告 | 物体 | 松手次数 | 物理步 | 解算前负间隙 | 解算后负间隙 | 解算前最小值 mm | 解算后最小值 mm | 持有意图下丢失 | 臂和手动步 p95 ms | GC0 |',
 '|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
for name in runs:
 for obj,title in [('607','盖'),('603','土豆'),('605','刀柄')]:
  d={r['phase']:r for r in rows if r['run']==name and r['object']==obj}
  if not d:continue
  a=d['Release'];b=d.get('Solved',{})
  if name==focus:
   assert a['result']=='Passed' and a['missing']==b['missing']=='0' and a['negative']==b['negative']=='0'
   assert a['lostWithIntent']=='0' and int(a['releases'])>0
  lines.append('| '+' | '.join([run(name), title,a['releases'],a['logged'],a['negative'],b.get('negative','未测'),a['gapMinMm'],b.get('gapMinMm','未测'),a['lostWithIntent'],a['taskArmManualP95Ms'],a['gc0']])+' |')
lines+=['','同一试次的刀柄、土豆共用任务级计时和 GC0。p95 为同一步手臂控制与手动抓握时间之和，不覆盖整个渲染或引擎物理解算。GC0 为该预设区间进程的第 0 代回收次数。各轮 NUnit 随机种子见明细，输入来自同一预设，种子没有锁定。',
 '','## 复核范围','',window+' · '+times+' · '+peaks,'',
 '完整任务的持物期、接近及重新换握可能仍有负间隙。松手窗口通过只覆盖对应物体的离散蒙皮点与任务几何面，不代表连续时间、任意视角、全部附属网格或真手已通过。对照保留第一版单次求解和零穿透断言捕捉的失败。','',
 '## Unity 原相机截图','']
for name in ['openGuardBase',focus]:
 images=sorted((here/(name+'-hands')).glob('*.png'))
 assert images,name
 lines += [name+' · '+' · '.join(link(name+'-hands/'+p.name,p.stem) for p in images),'']
with (here/(out+'.md')).open('x',encoding='utf8') as f:f.write('\n'.join(lines)+'\n')
print(out,len(rows))

