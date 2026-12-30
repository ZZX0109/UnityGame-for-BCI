from pathlib import Path
import csv,statistics as st,hashlib,re,json
import xml.etree.ElementTree as ET
y=Path(__file__).resolve().parent
p=y.parents[1];base='e002819692f97eac6052d37a0038b751c423715a'
def read(d,f):return list(csv.DictReader((p/d/(f+'.csv')).open(encoding='utf-8-sig')))
def series(r,k):return [float(x[k])for x in r]
def pair(g,k,f=max):return ' → '.join(f'{f(series(g,s+k)):.6f}'for s in 'AB')
for name,total,n in [('pulse8Screen',7,3),('pulse8Ten',3,10)]:
 root=p/name
 assert (root/'base.txt').read_text(encoding='utf-8-sig').strip()==base and not(root/'tracked.patch').read_bytes()
 result=ET.parse(root/'tests.xml').getroot()
 assert result.get('total')==result.get('passed')==str(total)
 r=read(name,'pulse-check');check=read(name,'check')
 assert len(r)==total*n and len(check)==2*len(r)
 assert all(x['sameTrigger']=='True'and x['Apulse']=='0'and x['Arelease']==x['Brelease'] for x in r)
 assert all(x['normal']==x['sameConsumption']=='True' and x['result']=='ok'and not any(x[k]=='True' for k in ('wrongScore','weakScored','peerLost','rebound','early'))for x in check)
 assert all(x['sameDecisions']=='True'for x in read(name,'release-pairs'))
 assert all(x['Bpulse']==('1'if x['case']in ('RollOpen','ReverseOpen','TiltedRelease')else '0') for x in r)
 if n==3:screen=r
old=read('roll8Ten','roll-pairs')
assert len(old)==30
for x in r:
 for arm in ('Reference',''):
  tag=x['case']+'-'+x['n']
  src=p/'pulse8Ten/daily/ProbeP8Pulse'/arm/'PicoGrip'/tag
  ref=p/'roll8Ten/daily/ProbeP8Roll'/arm/'PicoGrip'/tag
  for f in ('synthetic-pair.jsonl','cadence.txt'):
   assert (src/f).read_bytes()==(ref/f).read_bytes()
deep=sum(float(x['peakDelta'])>0 for x in r)
zero=sum(float(x['BendSpin'])==0 and float(x['BendSpeed'])==0 for x in r)
same=sum(x['firstDivergence']==x['Btrigger']for x in r)
early=sum(bool(x['Bfirst'])and int(x['Bfirst'])<int(x['Btrigger'])for x in r)
slow=sum(float(x['spinB'])==0 and float(x['speedB'])==0 for x in old)
worst=max(r,key=lambda x:float(x['peakDelta']))
best=min(r,key=lambda x:float(x['peakDelta']))
def describe(x):
 return f"{x['case']} 第 {x['n']} 对，第 {x['Arelease']} 槽释放，第 {x['Btrigger']} 槽首次记录阻力，峰值 {pair([x],'peakMm')} mm"
lines=[f"""# 杯底碰撞后的单次转动阻力

**仅编辑器测试，PICO 未复测。** 这是本地 qa/neuralife-a-isolated-1229 上的 {base}。不进入 [1.0.8 (9) 候选包](../交付与复核.md)，不改变 Windows 或默认物理。现有证据仍不足以启用转动辅助。

[改动](PicoGripJourneyTests.patch) · [三次筛查](../../pulse8Screen/pulse-check.csv) · [十次逐对](../../pulse8Ten/pulse-check.csv) · [逐步接触](../../pulse8Ten/roll-steps.csv) · [持续阻力反例](../../roll8Ten/roll-pairs.csv)

两组均为原 ADL 5 倒奶回放、左杯、同一组 72 Hz 输入和 50 Hz 物理步，开保位，关掌面保护和刚度试验，练习窗口 50 ms。A 只观察。B 在解绑、无约束且上步有杯底正冲量时，检查底缘一步弧长超过实际接触偏移之和 1.6 mm、冲量超过一步重量冲量、质心向下且旋转趋向直立。只施加一次 6 s⁻¹ 转动阻力。未改速度或位姿、未关闭重力或碰撞。

[筛查 7/7](../../pulse8Screen/tests.xml) 共 21 对，落杯的 9 对触发，普通抬起、回桌、转腕返回和双物复位 12 对均无触发。三种落杯各十次交替，[3/3 跑完](../../pulse8Ten/tests.xml)，30 对 60 次正常释放，输入及物理消费配对。两组触发判据同槽，{same}/30 在施力步首次出现刚体轨迹差异。{early}/30 在施力之前已有非零杯底重叠。

| 动作 | A → B 最大重叠 mm | 峰值中位 mm | B 更深 |
|---|---|---|---|"""]
for case in ['RollOpen','ReverseOpen','TiltedRelease']:
 g=[x for x in r if x['case']==case]
 lines.append(f"| {case} | {pair(g,'peakMm')} | {pair(g,'peakMm',st.median)} | {sum(float(x['peakDelta'])>0 for x in g)}/10 |")
lines.append(f"""
- 变差最多的一对为 {describe(worst)}。改善最多的一对为 {describe(best)}。逐对差为正即计变差，未设舍入容差。
- 对照上一轮相同输入与物理步序列的持续阻力试验。累计施力 {sum(int(x['torque'])for x in old)} → {sum(int(x['Bpulse'])for x in r)} 次，末帧线速度与角速度同时为零 {slow}/30 → {zero}/30，较各自 A 组更深 {sum(float(x['delta'])>0 for x in old)}/30 → {deep}/30。跨批次存在碰撞分歧，不能将两次 A 视为完全相同的刚体轨迹。终速为零也不等同于实测已休眠。
- [性能](../../pulse8Ten/perf.csv) 仅供编辑器负载复核。后续先基于最差反例检查同一物理步内杯底碰撞点从一侧换到另一侧时的几何与冲量。不得据此放宽穿透判据或取消重力。""")
doc='\n'.join(lines)+'\n'
for link in re.findall(r'\]\(([^)]+)\)',doc):assert (y/link).exists(),link
with (y/'单次冲量.md').open('x',encoding='utf8')as f:f.write(doc)
print('\n'.join(lines[1:4]));print(deep,zero,same,early,describe(worst),describe(best))