"""Keep per-run verdicts and release samples independent of contact and timing signals."""
import csv, re, sys, xml.etree.ElementTree as ET
from pathlib import Path
root=Path(__file__).resolve().parents[1]
out=[]
fields="批次 提交 用例 结果 XML种子 全批退出码 物体 全任务持有物体步数 全任务持有意图下丢失 全任务最大压入mm 全任务最大滑动mm 释放事件 主动释放样本 解算前负值 解算前最小mm 解算后样本 解算后负值 解算后最小mm 解算后最小间隙帧 同步物理步 不同步 手臂和抓握P95毫秒 渲染间隔P95毫秒 GC0 额外表面查询 接近内侧点 松手内侧点 法向残差峰值mm 两次释放步 原日志".split()
for run in sys.argv[1:]:
 folder=root/run
 if not (folder/'exit.txt').exists():raise SystemExit('incomplete '+run)
 xml=ET.parse(folder/'tests.xml')
 sha=(folder/'base.txt').read_text(encoding="utf-8-sig").strip()
 code=(folder/'exit.txt').read_text().strip()
 log=(folder/'unity.log').read_text(encoding="utf8",errors="replace")
 for name,task,ids in [('C_Cut','CutPotato',('603','605')),('A1_Lid','UnscrewLid',('607',)),('C_CutFreeSurfaces','',('凸面',))]:
  nodes=[n for n in xml.iter('test-case') if n.get('name')==name]
  if not nodes:continue
  assert len(nodes)==1
  node=nodes[0]
  def sample(kind,item=None):
   tag=f"ADL {kind}] {task} " if task else "FreeSurface] releaseSteps="
   result=[]
   for m in re.finditer(r"^\["+re.escape(tag)+".*$",log,re.M):
    row=dict(re.findall(r"(\w+)=([^\s]+)",m[0]))
    if item is None or row.get("id")==item:result.append(row)
   if len(result)>1:raise ValueError((run,name,kind,item,'ambiguous'))
   return result[0] if result else {}
  def get(kind,f,i=None):return sample(kind,i).get(f,"")
  for i in ids:
   common=[run,sha,node.get("fullname"),node.get('result'),node.get('seed'),code,i]
   if task:
    row=common+[get('Contact',k) for k in ('heldObjectTicks','lossWithIntent','depthMm','slipMm')]+[get('Release',k,i) for k in ('events','samples','negative','minMm')]+[get('Solved',k,i) for k in ('samples','negative','minMm','frame')]+[get('Steps',k) for k in ('synced','unsynced','p95')]+[get('Timing','p95'),get('Opens','gc0')]+['']*5
   else:
    row=common+['']*17+[get('',k) for k in ('rays','entry','open','maxMm','releaseSteps')]
   row.append(run+'/unity.log')
   if len(row)!=len(fields):raise ValueError((row,len(row),len(fields)))
   out.append(row)
with (root/'释放与耗时.csv').open('w',encoding='utf-8-sig',newline='') as f:
 w=csv.writer(f);w.writerow(fields);w.writerows(out)
print(len(out),'rows')
