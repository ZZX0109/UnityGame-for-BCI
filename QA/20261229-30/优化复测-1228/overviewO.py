from pathlib import Path
import csv,xml.etree.ElementTree as ET, subprocess,sys
p=Path(__file__).resolve().parent
label=sys.argv[1]
assert label.isalnum()
head=subprocess.check_output(['git','-C',str(p.parent/'Opt'),'rev-parse','HEAD'],text=True).strip()
def rows(path):
 with path.open(encoding='utf-8-sig') as data:return list(csv.DictReader(data))
def link(name,title):
 assert (p/name).is_file(),name
 return f'[{title}]({name})'
def run(name):
 result=ET.parse(p/(name+'.xml')).getroot()
 base=(p/(name+'.base')).read_text(encoding='utf-8-sig').strip()
 patch=p/(name+'.patch')
 if name.startswith(label+'-'):assert base==head and patch.stat().st_size==0
 out=link(name+'.xml',f"{name} {result.get('passed')}/{result.get('total')}")
 return out+' '+link(name+'.base',base[:8])+(' '+link(patch.name,'差异') if patch.stat().st_size else '')
cases=rows(p/(label+'-paired.csv'))
paired=[r for r in cases if r['before'] in ('Passed','Failed')]
assert len(paired)==128
report=[f'# Neuralife 软件回归导航 · {label}', '',f'Opt · optimization/hands-unified-1228 · {head}', '',
'本页汇总各模块最近一批有代表性的实测。各行版本可能不同，基准提交旁的差异链接给出运行时跟踪源码补丁。各套测试有重叠，不累计通过总数。真人操作留待手测，实体设备验证均为 BLOCKED。','',
'## 统一工程原清单','',
link(label+'-paired.csv','原清单逐例对照')+f" 122/128 → {sum(r['after']=='Passed' for r in paired)}/128，原通过转为未通过 {sum(r['before']=='Passed' and r['after']!='Passed' for r in paired)}，同种子 {sum(r['sameSeed']=='True' for r in paired)}/128。按用例名配对，不能视为逐帧相同输入。",'',
'、'.join(run(label+'-'+s) for s in ('coreNext','armproxy','extraNext')),'',
'未通过项包括 '+'、'.join(r['case'] for r in cases if r['after']!='Passed') if any(r['after']!='Passed' for r in cases) else '此轮全部通过。','',
'## 分模块证据','','| 模块 | Unity 报告和源码版本 | 量化结果与限制 |','|---|---|---|']
for line in """握拳及单指 closeA,handMeasureF 末节至掌面最大间隙约 41.23 → 5.35 mm，82 个采样姿态未见跨组交叉。动态动作另查。
桌面与交接 exchangeTable,exchangeOptI,exchangeOptJ,rimEnergy 球块柱双向各交接一次，双持 0。右递柱释放后位移约 901 → 87 mm，曾滚落。
掌内操作 handMeasureF,rollU 转柱 X 与换指各从零持有增至 139、155 条唯一持有记录。补偿预设单列。
自然重力翻骰与调笔 dieBQ,dieBT,dieBU,dieBV,dieBW 翻骰 81.04° → 连续四次 90.56°，稳定 8 步。调笔 32.20 mm。右手按记录精度未见跨组穿透，翻骰 1269 帧、调笔 641 帧，腕部接缝仍可见。
托盘与帧率 trayTimingB,trayNegative,trayTimingG 在未去重时捕获渲染改写，修正后 32780 次无改写。统一组托盘推进帧峰值约 102 → 31 ms。变化受帧率影响。\n瓶身与拧盖 bottleProfileB,bottleProfileD,bottleLidA 原标量试验差异保留。4096 点精确一致，历史推进帧峰值 102.1 → 40.2 ms。下行单列松手阶段。
开手复测 openGuardBase,openGuardB,openGuardC,openGuardD,openGuardE 同序 49 次松盖解算后 147→0/588 步穿入，松土豆 4→0/12 步，刀柄 0/12 步。持有期仍有局部穿入。
切片几何 toolGapA,toolGapB,toolGapC,toolHullA,toolHullB,toolHullC 512 次查询，刀柄 155.49→41.75 ms，土豆凸体 116.36→10.03 ms。切片同序 p95 31.37→33.34→30.66 ms，时间波动待查。
裸手失追 lossA,lossC 帧间失追与恢复分代。扩展组与原组数量不同，PICO 遮挡需真机。
键盘、九键、钢琴 keyPerfB,keysB 98304 次键面查询 120.20 → 16.04 ms。手腕截断待复核。
手套与三手映射 syncD,syncE 仿真 53248 个映射量一致，代理手套无真实压力读回。
七轴臂 reachB 固定基座搬运自由手 5/5，虚拟臂 1/5。不可达预检通过不代表搬运成功。
步态 stanceB2 两人体支撑滑移 11.699 → 最高 0.00029 mm，停步过渡待体验。
轮椅 chairC,chairF 四分之一圆终点误差 0.002744 → 0.000084 mm，操纵杆与拇指间隙待核。
眼动 eyeM 眼动子集 31/31，组合中左递柱失败。无真实个体校准结论。
信号与历史预测 signalB,predA,r2B 预测回放 72/72 应用，R2 需指定本地输入目录。MI 留出 19/36。
评估与共享控制 assessBadB,r56C 异常输入拒绝和撤回助力按软件夹具复核。
R4–R6 rehabA,rehabC R4 杯壁仍有短时穿入，R5 使用软件夹具，R6 仅仿真。""".splitlines():
 title,names,body=line.split(' ',2)
 report.append('| '+title+' | '+'、'.join(run(name) for name in names.split(','))+' | '+body+' |')
report+=['',link(label+'-trials.csv','双手递球轨迹')+' · '+link('exchangeOptJ-trials.csv','六向交接')+' · '+link('die-BQBW.csv','翻骰终态')+' · '+link('assess42.csv','42 次软件评估')+' · '+link('roll-HJ.csv','圆柱释放')+' · '+link('adlcost-MNO.csv','日常任务物理步耗时')+' · [分时进度和风险](../Neuralife_算法优化_STATUS.md)']
report+=['',link('run-index-3e28b6f9.csv','测试及补丁索引')+' · '+link('local-commits-3e28b6f9.csv','本地提交')+' · '+link('local-files-3e28b6f9.csv','变更文件')+' · '+link('perf-ABCDEFGHIJKLMNO.csv','双向递球物理步和渲染')+' · [人工测试入口](../Neuralife_ManualQA/人工测试索引.md)']
report+=['','## 复核与恢复','',
'最新工作树为 Opt，基准 Unified-Next 保持 c2e3df27。实际交互验收仍由用户进行。一次未通过的详细手模型测试见 '+link(label+'-coreNext.xml','核心报告')+'，'+link('modelA.xml','详细模型隔离测试')+' 单独统计。','',
link('opening-optO.md','逐次释放对照、截图与性能')+' · '+link('opening-optO-peak.csv','整段峰值及手别')+' · '+link('opening-optO-window.csv','解算前后窗口')+'。测试使用同一任务输入和场景，日志记录实际随机种子。确认差异从 08c3dcdd 至 123f357a、ea2d2d10 至 8e844b99、8e844b99 至 3e28b6f9 分别与 openGuardBase、openGuardD、toolHullC 的跟踪源码补丁逐字节一致。','',
'GitHub 开发分支核对时为 08c3dcdd，未推送这四次本地提交。保持原统一工程、独立工作树、Windows 成品与主分支。','',
link('Neuralife-c2e3df27-3e28b6f9.bundle','本地 Git 增量包')+' 包含从 c2e3df27 到 3e28b6f9 的 71 个分支提交。需要基准历史，未收录本机工作区未提交设置、模型缓存和产生的运行证据。已在 Unified-Next 上执行 git bundle verify。','',
'在包含基准历史的本地副本中，若需要恢复到独立新分支，可从工作区根目录使用以下命令。已有 Opt 可直接使用，无需恢复。','',
'~~~powershell',"$bundle = (Resolve-Path '优化复测-1228/Neuralife-c2e3df27-3e28b6f9.bundle').Path",'git -C Opt bundle verify $bundle','git -C Opt fetch --no-tags $bundle refs/heads/optimization/hands-unified-1228:refs/heads/restore/neuralife-3e28b6f9','git -C Opt rev-parse restore/neuralife-3e28b6f9','~~~']
f=p/('overview-'+label+'.md')
with f.open('x',encoding='utf8') as file:file.write('\n'.join(report)+'\n')
print(f.name)
