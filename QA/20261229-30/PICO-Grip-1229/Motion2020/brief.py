from pathlib import Path
import json,hashlib,csv,subprocess,re,statistics,xml.etree.ElementTree as ET
here=Path(__file__).resolve().parent
p=here.parent
qa=p.parent/'A-Sim-1229'
rev='fe3d8d85334738e89b44c2345884377db3736bbd'
def git(*args):return subprocess.check_output(['git','-C',qa,*args]).decode().strip()
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def rows(f):
 with (p/f).open(encoding='utf-8-sig')as src:return list(csv.DictReader(src))
def verify(batch,num,fail=0):
 root=p/batch
 assert (root/'base.txt').read_text(encoding='utf-8-sig').strip()==rev,batch
 assert not (root/'tracked.patch').read_bytes(),batch
 t=ET.parse(root/'tests.xml').getroot()
 assert int(t.get('total'))==num and int(t.get('failed'))==fail and int(t.get('passed'))==num-fail,(batch,t.attrib)
 return t
verify('firm10V6',15)
verify('editV6',170)
verify('visualV6',31)
negative=verify('band6Pair',4,2)
assert {x.get('name') for x in negative.iter('test-case') if x.get('result')=='Failed'}=={'BandControl','BandShort'}
pack=p/'Pack/Candidate6'
info=json.loads((pack/'manifest.json').read_text(encoding='utf-8-sig'))
prev=json.loads((p/'Pack/Candidate5/manifest.json').read_text(encoding='utf-8-sig'))
assert sha(pack/'Neuralife-ADL5.apk')==info['sha256'] and sha(p/'Pack/Candidate5/Neuralife-ADL5.apk')==prev['sha256']
assert info['same_signer_as_original'] and info['certificate_sha256']==prev['certificate_sha256']
assert info['source_revision']==rev==git('rev-parse','HEAD') and git('branch','--show-current')==info['build_branch']=='qa/neuralife-a-isolated-1229'
assert info['version']=='1.0.6' and info['versionCode']==7 and info['package']=='com.neuralife.dailyhands.adl5' and info['scenes']==prev['scenes']
assert not git('status','--short','-uno') and not (qa/'Temp/UnityLockfile').exists()
assert (p/'firm3Trial/base.txt').read_text(encoding='utf-8-sig').strip().startswith('81248cb5')
assert not git('diff','--name-only','81248cb5',rev,'--','Assets/VirtualHand/Tests/PlayMode/PicoGripJourneyTests.cs','Assets/VirtualHand/Experiments/BareHandFreedom/Daily*.cs')
pairs=rows('firm10V6/verified/firm.csv')
summary=rows('firm10V6/verified/profile-summary.csv')
assert len(summary)==16 and len(pairs)==320
traces=rows('firm10V6/trace-profiles.csv')
assert len(traces)==300 and sum(x['firm']=='True' for x in traces)==150 and all(x['ms']=='50' for x in traces)
assert all(r['check']=='ok' and r['score']=='False' and r['reacquired']=='False' for r in pairs)
assert all(r['early']==str(r['case']=='Sustained') and r['peerLost']=='False' for r in pairs)
assert all(r['normal']==str(r['case']!='Sustained') for r in pairs)
assert all(r['AmaxforceLimitN']==r['BmaxforceLimitN'] for r in summary)
controls=rows('band6Pair/verified/firm.csv')
assert len(controls)==24
for ms in (0,30,50,65):
 c=[r for r in controls if r['case']=='Band'+str(ms)]
 assert len(c)==6 and all(r['early']==str(ms<50) and r['score']=='False' and r['reacquired']=='False'for r in c)
strict=rows('visualV6/trace-profiles.csv')
assert all(r['firm']=='False' for r in strict)
assert any(r['ms']=='0'for r in strict)
scenes=rows('firm3Trial/trace-profiles.csv')
assert len(scenes)==144
names=dict(Lift='确认后抬杯',ImmediateLift='立即抬杯',BottleReturn='双持回桌',Release='悬空张手',TableRelease='桌面张手',Translate='1 秒平移',SlowTranslate='2 秒平移',Rotate='45° 往返',Stationary='离桌 10 秒',Spike='瞬时突跳',Sustained='持续突跳',RollOpen='正向转腕时张手',ReverseOpen='反向转腕时张手',TiltedRelease='预先倾斜 6°',ModerateImpact='中等冲击')
def find(case,item='1'):return next(x for x in summary if x['case']==case and x['item']==item)
def pair(r,k,precision=4):return ' → '.join(f"{float(r[x+k]):.{precision}f}"for x in 'AB')
def rg(r,k):return f"{float(r['Bmin'+k]):.4f}–{float(r['Bmax'+k]):.4f}"
lines=[]
for key,name in names.items():
 for item in (('1','2') if key=='BottleReturn' else ('1',)):
  r=find(key,item)
  title=name+('，右瓶' if item=='2' else '，左杯' if key=='BottleReturn' else '')
  lines.append(f"| {title} | {r['Aearly']} → {r['Bearly']} | {pair(r,'maxpeakError')} | {pair(r,'maxmaxDepth',5)} | {r['Bnormal']}/10 |")
cup=find('BottleReturn')
milk=find('BottleReturn','2')
rot=find('Rotate')
lift=find('Lift')
imm=find('ImmediateLift')
st=find('Stationary')
normal=[r for r in pairs if r['item']=='1' and r['arm']=='B' and r['case']!='Sustained']
assert len(normal)==140
release=[float(r['lag'])for r in normal]
three=rows('firm3Trial/verified/firm.csv')
assert len(three)==150
cost=[]
for a in 'AB':
 t=[x for x in pairs if x['item']=='1' and x['arm']==a and x['case']!='Sustained']
 cost.append((statistics.median(float(x['sample95'])for x in t),statistics.median(float(x['gc50'])for x in t)))
body=f"""# ADL 5 1.0.6 · 持杯练习对照

**PICO 未复测。** [开始时](check.txt)及[出包后](after-build.txt)均未检测到已授权头显，无法确认实际运行 ADL 5、Training 或其他程序，也不能据此断定实际掉落原因。未安装、覆盖或启动头显应用。**新驱动仅供对照，默认关闭。** 仍有抬升欠量、倾斜落杯穿透和局部失追中止问题。

**打开方式**　在已授权且核对包名后，打开 Neuralife ADL 5，注视“倒牛奶”约 1.3 秒，确认“实时”，左手握杯 1，右手握奶瓶 2。

[1.0.6 (7) 测试包](../Pack/Candidate6/Neuralife-ADL5.apk) · [构建清单](../Pack/Candidate6/manifest.json) · [通用实机待测表](../Pack/Device/实机待测说明.md) · [同一版本练习配对表](练习实机待测.csv) · [1.0.5 回退包](../Pack/Candidate5/Neuralife-ADL5.apk)

## 如何做单变量比较

仅当倒奶任务、抓握保护、有效练习窗口、独立开关全部满足时，杯瓶才采用现有圆柱刚度 14000 N/m，按各自质量计算临界阻尼。常规为 1200 N/m。重力、碰撞、接触门槛、力和力矩上限及 80 mm 滑移限制均不变。腕部姿态不会因为握持不足而自动获得物权。

- 冷启动布尔 dailyMetrics=true、dailyGripTrace=true、dailyGripGuard=true，整数 dailyTask=2。实机关闭 dailyReplay。核对前台包名和实际版本，热切换任务不能替代冷启动。Training 请使用其[独立诊断](../Training/说明.md)。
- 常规评测使用整数 dailyPracticeMs=0，此时即使设置 dailyFirmVessels=true 也保持 1200。单独练习两组均设 dailyPracticeMs=50，A 组布尔 dailyFirmVessels=false，B 组为 true。只关闭此开关即可还原原练习驱动。dailyGripGuard=false 会同时关闭其他保护，不能作此项单变量对照。
- 界面仅标识练习模式。用 grip-live 日志的 firmVessels、recoveryMs 和执行器记录 linear_spring_n_per_m 确认实际配置，不根据界面猜测。每项先 3 次筛查，复现后同设备、同手、同物、同初始姿态交替 10 对。时间或意图不明则保留未知。配对模板未填入任何现场结果。

## 真实 Unity 场景中的合成回放

[初筛 24 项各 3 对](../firm3Trial/verified/firm.csv) 与 [候选 15 项各 10 对](../firm10V6/verified/firm.csv) 分开统计。前者源码 81248cb5，后者 {rev[:8]}。两轮 ADL 驱动、输入构造和测试源相同。逐次核对输入摘要、AB/BA 写入顺序、刚体与执行器状态、会话和释放。每次双持仍算一次尝试，右瓶另列。每组左杯建立物权 150/150，未建立 0 次，意图未知 0 次。在预设主动张手前，两组各 10/150 失权，全部发生在故意持续异常的安全中止试次。其余 140 次中两组均为 0/140。该试验没有显示新驱动进一步降低提前失权率。B 组其余 140 次均按计划主动释放，解绑中位 {statistics.median(release):.2f} ms，最长 {max(release):.2f} ms。上述持续异常左杯均中止，两组均无右瓶连带丢失。两组均无恢复后吸回、无误报倒奶成功。表内误差为绑定期间物理步记录，重叠为全程刚体与桌面的最大值。

| 每项 10 对 | 主动开指前失权 A → B | 目标位置误差峰值 mm | 桌面重叠峰值 mm | B 正常释放 |
|---|---:|---:|---:|---:|
{chr(10).join(lines)}

- 双持抬起后、下降前的末个物理步，杯底相对目标下沉中位 {pair(cup,'mediansag')} mm，奶瓶 {pair(milk,'mediansag')} mm。B 组峰值分别为 {rg(cup,'lift')} 和 {rg(milk,'lift')} mm。抬升不足保留。
- 100 mm 输入下，B 组立即抬起实测 {rg(imm,'lift')} mm，严格目标 {imm['B100mm']}/10，确认后抬起 {rg(lift,'lift')} mm，严格目标 {lift['B100mm']}/10。静持 10 秒的离桌和连续持有断言 10/10。常速和慢速平移严格达到 200 mm 分别为 {find('Translate')['B200mm']}/10、{find('SlowTranslate')['B200mm']}/10。45° 往返达到原目标且回正为 {rot['A45deg']}/10 → {rot['B45deg']}/10，范围 {rg(rot,'rot')}°。
- [原驱动与新驱动](../firm10V6/verified/profile-summary.csv)有收益也有风险。对照时仍要观察倾斜落杯、突跳后的误差与快速手抖。原始表 forceLimitN 是执行器施力上限，实测接触力未知。按每次持有段采样耗时 P95 再取中位为 {cost[0][0]:.1f} → {cost[1][0]:.1f} μs，整帧分配中位的中位为 {cost[0][1]:.0f} → {cost[1][1]:.0f} 字节，包含编辑器和测试开销。
- 首因复核包括[动态事件](../firm10V6/triage.csv)、[前后各 36 个输入位置](../firm10V6/verified/first-samples.csv)及[配置与执行器核对](../firm10V6/trace-profiles.csv)。日志不足时不补帧。同字节、同配置且无法唯一定位试次的窗口保留全部匹配名。首因以事件日志为准，固定样本导出用于查看刺激附近的姿态。

## 抬起、静持和移动的独立复算

[按原验收脚本重算的 100 对](paired-measurements.csv) 是前述试验的子集。A、B 均保持保护开启。下述时延使用 72 Hz 离散样本中手腕与物体各自首次达到半程的时间差，不代表头显端到端延迟。

- 两种抬升条件中，绑定当刻目标与实际位置差均不超过 0.00003 mm。两组首次达到 50 mm 的半程延迟中位均为 13.889 ms，最长 27.778 ms。两组各 20 次完整抬升均未丢物，也均没有严格达到 100 mm。
- 两组每次静持均连续经历 500 个 20 ms 物理步，输入时间跨 10 秒。以第 154 帧为基准，静持段杯底中心最大位移 0.00033 → 0.00009 mm。只模拟了静态输入，不能推断对自然手抖的容错。
- 常速平移半程延迟中位 13.889 → 0 ms，慢速 0 → 6.945 ms，最长均为 13.889 ms。转腕时杯底中心横向位移峰值 77.822 → 77.777 mm，角度误差峰值均为 1.251°。转腕半程时间差有 0 和 −13.889 ms 两种。以 B 第一次为例，第 190 帧原输入 22.499994°，杯体 22.500199°。严格比较将两者分到相邻帧，不能解释为预测提前。未修改判据。
- [首因记录](../firm10V6/trace-profiles.csv)中 300 个会话的左侧首事件均有前后各 36 个新样本。40 次首次超限和 260 次正常释放单列，不能把首个超限直接判为实际脱落。另有 80 条右侧事件记录，不计作新增试次。

## 落杯风险和首个异常帧

[60 条落杯记录](landing6.csv) · [首次重叠前后各 0.5 秒](landing6-first.csv) · [物理步时序复核](matching-cadence6.csv) · [复核脚本](cadence6.py)

反向转腕张手峰值 {pair(find('ReverseOpen'),'maxmaxDepth')} mm，另有 6° 释放 {pair(find('TiltedRelease'),'maxmaxDepth')} mm。二者均变差。反向第 5 对输入哈希相同，第 158 帧均已主动解绑。A 的首个桌面重叠在第 170 帧，深 0.1605 mm，第 173 帧达到 0.2229 mm。B 从第 173 帧的 0.0232 mm 增至第 178 帧的 1.0768 mm。该峰值发生在自由落杯期间，不能归为持有时就丢失。

合成输入 72 Hz，固定物理步 50 Hz。以解绑帧为末端比较连续 36 个输入间隔内的物理步增量，三组各 10 对的同号试次都存在时序差异。跨试次找到 6 个同节奏组合，仅作诊断，不替换原配对。6° 落杯 4 个同节奏组合均从约 0.180 增至 0.399 mm，有重复引用的试次。反转只有一个同节奏组合，无法分离该峰值中的刚度与时序影响。先保留原驱动，进一步验证同相位的释放速度与桌面接触。

Unity 原驱动截图中，[反向张手第 156 帧](../visualV6/daily/PicoGrip/ReverseOpen-1/hands-156.png)左拇指在杯外壁前，其余指被遮挡。[第 184 帧](../visualV6/daily/PicoGrip/ReverseOpen-1/hands-184.png)左手已张开，杯体明显倾斜，杯口与拇指在画面重合。二维图不能量出皮肤侵入深度。手物接触和动作自然性仍待现场确认。

## 负例和边界

1. [短窗口挑战](../band6Pair/verified/firm.csv)中，完整输入约 4.44 mm 的弱支撑持续 41.67 ms。0 和 30 ms 各组各 3/3 早失权，50 和 65 ms 各组各 3/3 正常释放，保留原始[两项失败](../band6Pair/tests.xml)。0 ms 时两组的实际刚度均为 1200。不能据此推断部分关节缺失也可恢复。[24 个试次的 30 份事件窗口](../band6Pair/trace-profiles.csv)按会话去重。首次复核发现 50 和 65 ms 的执行器记录可完全相同，已在 [核对脚本](trace.py) 中同时按执行器摘要、实际窗口和启用状态校验会话数。相同试次仍无法区分时保留候选名。
2. [失追、失焦及物理负例](../firm3Trial/verified/profile-summary.csv)中，缺小指、拇指、腕和整手各 3 次，两组各有 12/12 在计划松手前失权。另一手保持独立。全局失焦时两手按规则中止，严重物理冲击产生真实脱落。未把意外失权计作稳定抓握。局部观测仍为[旁路](../Release1918/Shadow/episodes.csv)。
3. [72 Hz 与 50 Hz 单变量比较](../probe10Motion/observations.csv)中，同样的 72 Hz 合成输入在 50 Hz 物理步有 6/10 次消费峰值，3/10 次严格达到 45°，改成 72 Hz 后两者均为 10/10。但[正向转腕时开手的三次筛查](../landing3Time/observations.csv)重叠峰值从 0.395 增至 2.210 mm，6° 倾斜释放从 0.200 增至 1.534 mm。新包保留工程原物理步设置。诊断只在测试内临时切换，结束恢复。
4. [并发转腕及双持](../armOpen10Motion/observations.csv)单独验证上一轮指形拟合修复。正反方向各 10 对，开始张手后的前 3 个样本内手腕继续带动杯体。右瓶回桌峰值从 0.8593 降至 0.0018 mm，反向转腕落杯仍有 1.8205 mm 峰值。已查看[双持回桌](../motion3Repeat/daily/PicoGrip/BottleReturn-1/hands-248.png)，远侧手指被遮挡。不能据截图认定皮肤无穿模。
5. 首批 [motion3Screen](../motion3Screen/tests.xml) 6/7 出现输出冲突。文件防覆盖生效，按实验名称分目录后[重跑](../motion3Repeat/tests.xml) 7/7。旧版汇总中右瓶部分字段引用左手，已[纠正并保留原件](../firm3Trial/数据更正.md)。以上全部为软件实验。

## 交付标识

- 版本 1.0.6 (7)，com.neuralife.dailyhands.adl5，DailyTaskLab，Unity 2022.3.62f3c1，ARM64 IL2CPP，APK SHA-256 为 {info['sha256']}。与 1.0.5 及原包签名相同，但不能保证同包名允许降级。[构建输入](../Pack/Candidate6/source.json) · [Unity 日志](../Pack/Candidate6/unity.log) · [旧版结果和回退](../Release1918/交付与复核.md)。
- 本机 qa/neuralife-a-isolated-1229 @ {rev}。81248cb5 提供练习刚度开关，fe3d8d85 标识版本。[远端状态](github.json)仅核查，未推送。Windows WinA3、主分支与历史证据保留。
- [编辑器专项](../editV6/tests.xml) 170/170、[默认与严格模式场景](../visualV6/tests.xml) 31/31、[练习配对](../firm10V6/tests.xml) 15/15，另列两项短窗口失败。默认与严格批的 72 次运行有 63 次 0 ms、6 次 50 ms 和 3 次 65 ms，全程未启用新驱动。在[有记录的持有区段](../visualV6/per-case-cost.csv)，采样 P95 为 8.297 ms，独立物理步执行器 P95 为 58.6 μs，编辑器整帧 GC 中位为 78858 字节。自动断言数不能替代实际位移、运动体验或真人成功率。实机、真人和完整 Windows 统一回归仍未完成。
"""
for link in re.findall(r'\]\(([^)]+)\)',body):
 assert (here/link).is_file(),link
with (here/'驱动与复测.md').open('x',encoding='utf8') as f:f.write(body)
print(len(body),len(strict),len(scenes),len(traces),rev)
