from pathlib import Path
import re,subprocess,csv,io,statistics,xml.etree.ElementTree as ET,datetime,hashlib,json
here=Path(__file__).resolve().parent
p=here.parent
qa=p.parent/'A-Sim-1229'
manual=p.parent/'Neuralife_ManualQA'
sha='291a4647fa3959f90a8f6fdb44169f3c7edaf6ec'
release='fe3d8d85334738e89b44c2345884377db3736bbd'
def git(*args):return subprocess.check_output(['git','-C',qa,*args]).decode().strip()
assert git('rev-parse','HEAD')==sha and not git('status','-uno','--short') and not (qa/'Temp/UnityLockfile').exists()
assert git('diff','--name-only',release,sha)=='Assets/VirtualHand/Tests/PlayMode/PicoGripJourneyTests.cs'
assert git('branch','--show-current')=='qa/neuralife-a-isolated-1229'
assert json.loads((p/'Pack/Candidate6/manifest.json').read_text())['source_revision']==release
def load(f):
 with f.open(encoding='utf-8-sig')as h:return list(csv.DictReader(h))
names={'ReverseOpen':'反向转腕时张手','RollOpen':'正向转腕时张手','TiltedRelease':'倾斜 6° 后松手','Rotate':'45° 往返后松手'}
summ=[]
for run,n in [('phase3cV6',3),('phase10V6',10)]:
 folder=p/run
 assert (folder/'base.txt').read_text(encoding='utf-8-sig').strip()==sha
 assert not (folder/'tracked.patch').read_bytes()
 r=ET.parse(folder/'tests.xml').getroot()
 assert r.get('passed')=='4' and r.get('total')=='4'
 rows=load(folder/'verified/phase.csv')
 assert len(rows)==4*n and all(x['sameSchedule']==x['sameRevisions']=='True' for x in rows)
 assert len(load(folder/'trace-profiles.csv'))==n*8
 trials=load(folder/'verified/firm.csv')
 assert len(trials)==n*8 and all(x['early']==x['score']==x['reacquired']=='False' and x['normal']=='True' for x in trials)
 for key,label in names.items():
  group=[x for x in rows if x['case']==key]
  assert len(group)==n
  def ab(k,op):
   return ' → '.join(f"{op(float(x[h+k])for x in group):.5f}"for h in 'AB')
  summ.append(f"| {label} | {n} | {len(set(x['slot']for x in group))} | {ab('depth',statistics.median)} | {ab('depth',max)} | {sum(float(x['depthDelta'])>0 for x in group)}/{n} |")
def group(key):return [x for x in rows if x['case']==key]
def count(key):
 return ' → '.join(str(sum(float(x[h+'turn'])>=45 and float(x[h+'returnDeg'])<=5 for x in group(key)))+'/10'for h in 'AB')
def peak(key):
 return ' → '.join(str(sum(x[h+'recordedPeak']=='True'for x in group(key)))+'/10'for h in 'AB')
def delta(key,suffix):
 vals=[float(x['B'+suffix])-float(x['A'+suffix])for x in group(key)]
 return f"{min(vals):.5f} 至 {max(vals):.5f}"
worst=max(group('ReverseOpen'),key=lambda x:float(x['Bdepth']))
def phases(x,h):return f"第 {x[h+'unbind']} 帧解绑，第 {x[h+'first']} 帧记录到重叠，第 {x[h+'peakAt']} 帧达到 {float(x[h+'depth']):.5f} mm"
def period():
 peaks=[]
 for h in 'AB':
  complete=[x for x in group('Rotate') if x[h+'recordedPeak']=='True']
  peaks.append(f"{sum(float(x[h+'turn'])>=45 and float(x[h+'returnDeg'])<=5 for x in complete)}/{len(complete)}")
 return ' → '.join(peaks)
body=f"""# 1.0.6 练习驱动补测 · 同一输入与物理步顺序

**PICO 未复测。** 当前本地 qa/neuralife-a-isolated-1229 @ {sha} 仅改动 PicoGripJourneyTests.cs。交付 APK 仍取 fe3d8d85，未重新打包。新驱动保持默认关闭。[前轮交付及原始失败](驱动与复测.md)

上一批每个动作虽用相同输入，Unity 物理步分布却不同。这次在加载场景前调节编辑器时钟的起始相位，成对比较多个时序。录入仍为每秒 72 帧合成双手，物理步仍为 20 ms。倒奶、左手杯 1、抓握保护、50 ms 练习窗不变，A 为原驱动，B 为增强驱动。两侧的输入文件、逐帧步进顺序及持有期执行器实际使用的输入序号逐对一致。交替 A/B 先后，初筛与复测分列。均已建立物权并主动释放，没有提前失权、误吸回或误计分。

| 动作 | 对数 | 不同时序 | 解绑后最大重叠的中位 mm | 最深一次 mm | B 更深 |
|---|---:|---:|---:|---:|---:|
{chr(10).join(summ)}

**如何使用这组结果**　在普通起跑时序的 10 对中，反向松手峰值从 0.2311 增至 1.0768 mm。同相位补测里两个驱动都能出现重叠较深的试次。两批的起跑方式不同，各组均保留，不能选一批替代另一批。看每次的深度变化比单看最大值更能定位触发条件。试验保留原来的 50 Hz 物理步，未增加持握等待。

**同相位仍需关注落杯。** 反向第 {worst['n']} 对的 A 在{phases(worst,'A')}。B 在{phases(worst,'B')}。6° 组在解绑时杯底中心 B 比 A 高 {delta('TiltedRelease','baseY')} mm，倾角差 {delta('TiltedRelease','tilt')}°，解绑到下一物理步的竖直位移除以时间相差 {delta('TiltedRelease','firstFreeDeltaMmPerS')} mm/s。该值包含自由下落，不能直接当作松开瞬间的手速。下一步保留重力、碰撞和原始手腕输入，区分入射深度、首次桌面冲量和杯壁接触。

**45° 往返**　执行器确实收到峰值输入第 226 帧的次数为 {peak('Rotate')}。以完整未舍入角度和回正约束计算的达标次数为 {count('Rotate')}。仅查看收到峰值输入的子集为 {period()}。保留浮点边界和未消费峰值，不以截图或 NUnit 通过代替达标。

[三对数据](../phase3cV6/verified/phase.csv) · [十对数据](../phase10V6/verified/phase.csv) · [执行器核对](../phase10V6/trace-profiles.csv) · [原始断言](../phase10V6/tests.xml) · [逐对复核脚本](phase.py) · [独占运行记录](serial.log)

编辑器测试前两次分别因局部变量重名和分组括号缺失未能编译，保留 [第一次](../phase3V6/unity.log) 与 [第二次](../phase3bV6/unity.log)。修正后两轮各 4/4，不合并初筛与复测。两次失败均未运行任何试次。"""
for link in re.findall(r'\]\(([^)]+)\)',body):assert (here/link).is_file()
with (here/'同相位复测.md').open('x',encoding='utf8')as f:f.write(body+'\n')
print(body[body.index('| 动作'):body.index('[三对数据]')])
