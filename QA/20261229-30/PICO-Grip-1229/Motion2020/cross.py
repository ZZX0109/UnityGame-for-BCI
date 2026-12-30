"""Re-use the prior independent acceptance analysis for the sampled exercise arms."""
import csv,runpy,statistics
from pathlib import Path
here=Path(__file__).resolve().parent
batch=here.parent/'firm10V6'
prior=runpy.run_path(str(here.parent/'Trials/audit_grip.py'))
class Exercise:
 def __init__(self,arm):
  self.name='firm10V6/'+arm
  self.root=batch/'daily/ProbeFirm'/('Reference' if arm=='A' else '')
 def __truediv__(self,filename):
  assert filename=='daily/PicoGrip'
  return self.root/'PicoGrip'
with (batch/'verified/firm.csv').open(encoding='utf-8-sig')as f:pairs=list(csv.DictReader(f))
results=[]
for r in pairs:
 if r['item']!='1' or r['case'] not in prior['CASES']:continue
 x,_=prior['run'](Exercise(r['arm']),r['case'],int(r['n']),'独立读取轨迹，结果见 tests.xml')
 assert x['合成输入SHA256']==r['source'] and not x['代次更替'] and not x['同伴连带'] and not x['重吸']
 assert bool(x['提前失去'])==(r['early']=='True')
 assert bool(x['主动释放'])==(r['normal']=='True')
 assert x['意图可判'] and not x['意图未知'] and x['首持有']==int(r['binding'])
 if r['case']=='Stationary':assert x['静持物理步数']==500
 results.append(x)
assert len(results)==200
with (here/'paired-measurements.csv').open('x',encoding='utf-8-sig',newline='')as f:
 w=csv.DictWriter(f,fieldnames=results[0]);w.writeheader();w.writerows(results)
for key in ('Lift','ImmediateLift','Stationary','Translate','SlowTranslate','Rotate'):
 for arm in 'AB':
  group=[x for x in results if x['用例']==key and x['批次']=='firm10V6/'+arm]
  assert len(group)==10
  print(key,arm,sum(x['严格达到'] for x in group),*[round(f(x[k] for x in group),5) if group[0][k]!=None else None for k,f in (('最初误差mm',max),('半程滞后ms',statistics.median),('半程滞后ms',max),('转腕期间杯底中心水平位移峰值mm',max),('角度误差峰值度',max),('静持起点后最大抖动mm',max))])
