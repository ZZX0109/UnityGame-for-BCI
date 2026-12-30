"""Build an evidence-based handoff only once all the batch records have been verified."""
from pathlib import Path
import json,csv,statistics as st,datetime,hashlib,math,collections,subprocess
import xml.etree.ElementTree as ET
v=Path(__file__).resolve().parent
p=v.parent
expected='df67beeeb68dedf63f0adcae677686088d35defc'
def csvread(name,f):
 with (p/name/(f+'.csv')).open(encoding='utf-8-sig',newline='')as stream:return list(csv.DictReader(stream))
def hashfile(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def file(f):return json.loads(f.read_text(encoding='utf-8-sig'))
old=[]
for i in (5,6,7,8):
 folder=p/'Pack'/('Candidate'+str(i));info=file(folder/'manifest.json')
 assert hashfile(folder/'Neuralife-ADL5.apk')==info['sha256']and info['signature']['v2']=='true'
 assert info['package']=='com.neuralife.dailyhands.adl5'
 old.append(info['certificate_sha256'])
assert len(set(old))==1 and info['source_revision']==expected and info['versionCode']==9 and info['version']=='1.0.8'
assert any('DailyTaskLab' in x for x in info['scenes'])
assert (p.parent/'A-Week-1229/WinA3/base.txt').read_text(encoding='utf-8-sig').strip().startswith('106fce62')
g='guard8Prod10';r='retire8Prod3';u='edge8Prod10';baseline='guard8Prod3';band='band8Pair'
counts={}
for name,total in [(baseline,22),('edge8Prod3',5),(r,7),('editV8Sync',179),(u,5),(g,22),('visualV8',31),(band,4)]:
 folder=p/name
 assert not (folder/'tracked.patch').read_bytes()and (folder/'base.txt').read_text(encoding='utf-8-sig').strip()==expected
 report=ET.parse(folder/'tests.xml').getroot()
 assert report.get('total')==str(total) and report.get('skipped')=='0'
 problems=sorted(x.get('name')for x in report.iter('test-case')if x.get('result')!='Passed')
 assert problems==(['BandControl','BandShort']if name==band else []),(name,problems)
 if name in ('editV8Sync',band):continue
 a=csvread(name,'check')
 assert all(x['result']=='ok'and x['sha']==expected for x in a)
 assert len(a)=={'visualV8':72}.get(name,2*total*(10 if name in (u,g)else 3))
 assert not any(x[k]=='True'for x in a for k in ('wrongScore','rebound','peerLost','weakScored','newLeftScoreWhileRevoked'))
 if name!='visualV8':assert all(x['sameConsumption']=='True'for x in a)
 assert len(csvread(name,'session-join'))==len(a)
 counts[name]=len(a)
 assert all(float(x['jump'])==0 for x in csvread(name,'release-trace')if x['release']=='True')
 assert {x['session']for x in csvread(name,'event-windows')}.__len__()==len(a)
negative=csvread(band+'/verified','firm')
assert len(negative)==24
for ms in (0,30,50,65):
 hits=[x for x in negative if x['case']=='Band'+str(ms)]
 assert len(hits)==6 and all(str(x['early'])==str(ms<50) for x in hits),(ms,hits[:1])
summary=csvread(g,'summary');allrows=csvread(g,'check');metrics=csvread(g,'motion7');tags=csvread(g,'event-windows')
accepted=[x for x in allrows if x['normal']=='True'];assert len(accepted)==300
assert all(x['established'] and int(x['established'])>0 for x in allrows)
assert all(x['early']=='False'for x in accepted)
assert all(x['case'] in ('Little','Wrist','Thumb','Whole','Focus','Sustained','Impact')for x in allrows if x['early']=='True')
partial=csvread(g,'partial-events')
assert len(partial)==80 and sum(x['within65']=='True'for x in partial)==20 and not any(x['within50']=='True'for x in partial)
def rng(x,field,d=3):
 z=[float(r[field])for r in x];return f'{min(z):.{d}f}–{max(z):.{d}f}'
def pair(x,field,d=3):
 z=sorted(x,key=lambda s:s['arm']);assert len(z)==2
 return ' → '.join(f'{float(r[field]):.{d}f}'for r in z)
def sec(k):return [x for x in allrows if x['case']==k]
def shots(c,field):return pair([x for x in summary if x['case']==c],field,0)
def perf(name,k,d=1):return pair(csvread(name,'perf'),k,d)
def lag(k):
 z=[float(x[k])for x in accepted];return f'{st.median(z):.2f} / {max(z):.2f}'
def fmt(k):return ' → '.join(str(sum(x['normal']=='True'for x in sec(k)if x['arm']==a))for a in 'AB')
def geo(side,key,d=0,phase='hold'):return pair([x for x in csvread(u,'geometry8-summary')if x['case']=='ALL' and x['side']==side and x['phase']==phase and x['display']=='True'],key,d)

rp=csvread(r,'release-pairs');finites=csvread(r,'finite');assert len(finites)==168 and len(rp)==21
assert all(float(s['Bt'])==0 and s['sameDecisions']=='True' for s in rp)
jump=max(float(s['At'])for s in rp)
sg=[x for x in metrics if x['case']=='Stationary']
mid=st.median(float(x['lastHalfMedianSag'])for x in sg)
cap=csvread(u,'cap-pairs');joins=csvread(u,'session-join');deltas=csvread(u,'executor-delta')
assert len(cap)==60 and len(deltas)==50 and len(joins)==100
assert all(x['sameDecisions']=='True'and x['wallOrTableA']==x['wallOrTableB']=='0'for x in cap)
assert all(x['distalMask']==('18' if x['arm']=='B'else '0') for x in joins)
def peak(k):return max(float(x[k])for x in cap)
def sumAll(k,side):return sum(int(x[k])for x in cap if x['side']==side)
def edge(k,side):return ' → '.join(str(sumAll(k+t+'Over4',side)) for t in 'AB')
roll=csvread('roll8Ten','roll-pairs');assert len(roll)==30 and all(x['identicalUntilImpulse']==x['releaseAligned']=='True' for x in roll)
assert sum(float(x['delta'])>0 for x in roll)==13
assert len(set(x['session']for x in tags))==440
left=[x for x in tags if x['hand']=='0']
assert len(left)==440
for arm in 'AB':
 grp=[x for x in allrows if x['arm']==arm]
 assert sum(x['early']=='True'for x in grp)==70
 assert len(grp)==220 and sum(x['normal']=='True'for x in grp)==150
 assert all((x['palm']=='True')==(arm=='B')==(x['release']=='True') for x in grp)
 assert all(x['ms']==('65' if x['case']=='Band65'else '50') for x in grp)
assert sum(x['first']=='SlipExceeded'for x in left)==40 and sum(x['first']=='SlipDropped'for x in left)==20
assert sum(x['first']=='SessionLost' for x in left)==20
def full(x):return float(x['preTime'])+1e-9>=.5 and float(x['postTime'])+1e-9>=.5
scope=collections.Counter(x['case']for x in left if not full(x))
assert len(left)==440 and len(accepted)==300
repeatRows=csvread('Contact2324','edge-repeats')
sensitivity=csvread('Contact2324','guard-repeats')
near=[x for x in repeatRows if x['study']=='edge-repeat']
flip=next(x for x in repeatRows if x['study']=='edge-compare' and x['case']=='ReverseOpen' and x['n']=='6')
assert len(near)==30 and len(sensitivity)==132
assert all(x['firstState']=='' and x['sameEnd']=='True' for x in near+sensitivity)
def span(xs,key):return max(float(x[key]) for x in xs)
def repeated(arm):
 samples=[x for x in sensitivity if x['arm']==arm]
 return f"{sum(x['firstBody']!=''for x in samples)}/{len(samples)}，峰值 {span(samples,'postMaxMm'):.6f} mm"
gate=['# ADL 5 1.0.8 (9) · 杯瓶指尖贴合与松手复核','',f"""**PICO 未复测。** 本机 Unity 2022.3.62f3c1、裸手合成输入 72 Hz、物理步 50 Hz。两指显示贴合变好。身体动作和整机稳定性仍待真人及设备验证。没有证据证明三类实机意外掉落已消失。保留现有默认配置。

**打开方式**　核实头显前台确为 Neuralife ADL 5 和下列版本后，在裸手模式选择“倒牛奶”，确认“实时”，左手握杯 1，右手拿奶瓶 2。若为 [Training](../Training/说明.md) 则单独走“诊断”，不套用此包和窗口。

[独立 APK](../Pack/Candidate8/Neuralife-ADL5.apk) · [清单](../Pack/Candidate8/manifest.json) · [同输入截图和逐帧对照](指尖对照.html) · [松手实机待测表](松手实机待测.csv) · [掌面实机待测表](掌面实机待测.csv)

- 包名 com.neuralife.dailyhands.adl5，场景 DailyTaskLab，分支 qa/neuralife-a-isolated-1229，提交 {expected}。SHA-256 为 {info['sha256']}。签名 v2 与前三版证书一致。已保留 [1.0.7 (8)](../Pack/Candidate7/manifest.json)、 [1.0.6 (7)](../Pack/Candidate6/manifest.json)、[1.0.5 (6)](../Pack/Candidate5/manifest.json) 和原包。Windows WinA3 仍为 106fce62。未安装、未推送，未触发任何实体控制。
- 按 [设备表](../Pack/Device/实机待测说明.md) 隔离来源。仅在已授权诊断会话设置 dailyTask=2、dailyMetrics=true、dailyGripTrace=true、dailyGripGuard=true。正式评测 dailyPracticeMs=0。勿传 dailyReplay。采集 daily-live、grip-live、同名执行器证据和主观张手时间。无法辨别意图时记未知。
- 两张练习表各自先做三次筛查。可复现后每项 10 对，AB / BA 交替，均用 50 ms，dailyFirmVessels=false。A 关闭两项。B 仅打开对应的布尔参数 dailyPreserveReleasePose 或 dailyProtectVesselPalm。两项均只在倒奶且保护开启、窗口为 30 / 50 / 65 ms 时生效。关闭对应开关即可回退，不需要更改物理参数。保留完整关节、主动释放、原抓取和滑移限制。



## 专项验证

[EditMode](../editV8Sync/tests.xml) 179/179，[原配置 PlayMode](../visualV8/tests.xml) 31/31。首轮 [172/179](../editV8/tests.xml) 已保留。场景中刚改变缩放的碰撞体边界未同步，测试先同步变换并独立核对桌面高度，再用原判据检查。以下两组使用同一干净提交。输入与故障注入、物理步消费、绑定和计分按试次核对。各批次复用动作，禁止相加推断真人成功率。

| 分项 | 三次筛查 | 十次交替配对 | A 与 B 唯一组合差异 |
|---|---|---|---|
| 显示 | [5/5](../edge8Prod3/tests.xml) | [5/5，50 对](../edge8Prod10/cap-pairs.csv) | 旧掌面避让与新掌面避让，均关保位 |
| 联合安全 | [22/22](../guard8Prod3/tests.xml) | [22/22，220 对](../guard8Prod10/check.csv) | A 均关，B 同时开保位与新掌面避让 |
| 松手观察器 | [7/7，21 对](../retire8Prod3/release-pairs.csv) | 本版只复核三次，[上一版 70 对](../r7Ten/release-pairs.csv) 另列 | 单独开关保位 |

联合安全组练习窗口 50 ms，Band65 两臂均用 65 ms。未启用刚度试验。以下数字为 A → B，严格项按未舍入值判断。

| 场景 | 主动释放正常 / 每组 10 次 | 刚体实测范围 | 严格达标 / 每组 10 次 |
|---|---|---|---|
| 立即抬杯 | {fmt('ImmediateLift')} | {rng(sec('ImmediateLift'),'lift')} mm | 100 mm　{shots('ImmediateLift','strict100')} |
| 常规抬杯 | {fmt('Lift')} | {rng(sec('Lift'),'lift')} mm | 100 mm　{shots('Lift','strict100')} |
| 静持 | {fmt('Stationary')} | {rng(sec('Stationary'),'stableDuration',9)} 秒 | 500 步　{shots('Stationary','fullSteps')}，原始时钟 ≥10 秒　{shots('Stationary','strict10')} |
| 慢移 | {fmt('SlowTranslate')} | {rng(sec('SlowTranslate'),'shift')} mm | 200 mm　{shots('SlowTranslate','strict200')} |
| 平移 | {fmt('Translate')} | {rng(sec('Translate'),'shift')} mm | 200 mm　{shots('Translate','strict200')} |
| 转腕返回 | {fmt('Rotate')} | {rng(sec('Rotate'),'turn',6)}°，返回偏差 {rng(sec('Rotate'),'back',5)}° | 45° 且返回 ≤5°　{shots('Rotate','strict45')} |

- [运动目标与刚体](../guard8Prod10/motion7.csv) 及 [逐帧数据](../guard8Prod10/movement-frames.csv)。静持共 720 个输入间隔，原始固定步为 0.019999999553 秒，工程判据 9.999 秒另报。静持后半程中位高度误差 {mid:.6f} mm，与 85 g 空杯、9.81 m/s²、1200 N/m 所得静态挠度 0.694875 mm 接近。该误差没有通过补高度或取消重力掩盖。观察到的亚毫米偏差不能解释头显意外掉落。
- 合成输入两组各 220/220 建立绑定。各 150 次正常到达张手，意外提前失权 0。另各有 40 次失追或局部缺失、10 次失焦、10 次持续候选超限及 10 次真实物理脱落。计入这些有意注入的异常，张手前失权各 70/220，单列原因，不能据此计算设备掉落率。原任务误成功、重新吸回、独立物品异常连带失权均为 0。主动开度首次变化到解绑中位 / 最慢为 {lag('motionMs')} ms，含指令零幅边界为 {lag('boundaryMs')} ms。人的真实张手时刻未知。
"""]

gate.append(f"""## 首因与失追

1. [每只手的事件](../guard8Prod10/event-windows.csv) 对齐动态序号、输入槽、revision 和执行器记录号。第 90 槽单次 SlipExceeded 拒收异常候选，未误作脱落，持续异常在 91 撤销本手。强碰撞的 SlipDropped 以执行器事件为准，采样提示可能晚一帧。系统失焦从 before-clear 保留 SessionLost，最后一次有效 revision 是 89，之后没有补造 0.5 秒窗口。按左侧首事件前后各 0.5 秒核对，覆盖 {sum(full(x) for x in left)}/440，缺口按用例为 {dict(scope)}。正常松手后主动结束录制的轨迹也按实计，未补帧。[较早关闭保护的对照](../pairs10/triage.csv) 单列。
2. [缺关节逐槽核对](../guard8Prod10/partial-slots.csv) 和 [整段](../guard8Prod10/partial-events.csv) 中，输入 90–92 缺小指、拇指、腕或整手均撤销左手物权，80/80。第 93 槽数据恢复，旧绑定没有复用。右手可继续计全局物理步，左手在缺失时无新的授权计分版本。只有缺小指的 20 次仍有腕和原确认指对位置，但无新鲜皮肤测量，源 epoch 已变。末次可信输入至恢复为 55.56 ms，只有 65 ms 覆盖这段输入时间。旁路基于有效指尖相对原杯的径向变化和朝向，不生成补点、接触或授权。持续锚点错误时指尖径向漂移也可接近零，单凭指尖不能判定握持。
3. [短窗口反例](../band8Pair/tests.xml) 保留 2/4。完整关节下的弱接触约 41.67 ms，0 和 30 ms 在两组各 3/3 提前失权，50 和 65 ms 各 3/3 正常释放。[原窗口对照](../band8Pair/verified/firm.csv) 切换的是既有刚度试验，新两项均关。分组按日志中的实际配置，0 ms 不启用练习。不能把完整关节的弱接触恢复当作遮挡恢复。


## 指尖与物理结果分开统计

[五指一起调整的反例](../tip8Stage/geometry8-summary.csv) 虽完成 5/5，无名指仍有穿壁。左侧 2370/2583 持有帧，右侧 639/639，最大约 0.431 mm。保留旧方案的拇指、中指、无名指。新方案只在倒奶练习保护启用时，对圆柱上的食指和小指末节显示端帽使用 62/77 标定比例。没有改弹簧、重力、滑移上限、确认或接触阈值。实际触发见 [每次运行](../edge8Prod10/session-join.csv)。物权成立前的接近阶段也可能出现显示差异。

| 持有期显示 | 左手杯 A → B | 右手奶瓶 A → B |
|---|---|---|
| 采样帧数（每臂） | {sumAll('held','Left')} | {sumAll('held','Right')} |
| 有壁内顶点的帧数 | {geo('Left','wallFrames')} | {geo('Right','wallFrames')} |
| 食指 ≥4 mm 帧数 | {edge('index','Left')} | {edge('index','Right')} |
| 小指 ≥4 mm 帧数 | {edge('little','Left')} | {edge('little','Right')} |
| 食指间隙中位数的中位数，mm | {geo('Left','indexMedianOfMediansMm',3)} | {geo('Right','indexMedianOfMediansMm',3)} |
| 小指间隙中位数的中位数，mm | {geo('Left','littleMedianOfMediansMm',3)} | {geo('Right','littleMedianOfMediansMm',3)} |

- [显示网格](../edge8Prod10/geometry8-summary.csv) 按实际蒙皮顶点与 16 个壁碰撞盒计算。食指最大显示间隙 {peak('indexBMax'):.6f} mm。4 mm 只作分布参照，这里测到圆柱包络的距离，无法代替原始物理间隙。背面截图可见持瓶和张手时手指偏直。尚未覆盖连续三角面、全部视角、全部手型或真实遮挡。右侧数据仅含 BottleReturn。
- [逐帧对照](../edge8Prod10/cap-times.csv) 显示，解绑前刚体位置最大差 {peak('maxPreBody'):.6f} mm，原皮肤间隙最大差 {peak('maxPreRaw'):.6f} mm。解绑及之后分别为 {peak('maxPostBody'):.6f} 和 {peak('maxPostRaw'):.6f} mm。[执行器对照](../edge8Prod10/executor-delta.csv) 共 {sum(int(x['records'])for x in deltas)} 对记录，{sum(int(x['differentReleased'])for x in deltas)} 对在 Released 有差异。持有与解除决策相同。显示组松手后左杯对桌重叠峰值 {max(float(x['A'])for x in csvread(u,'impact-pairs')):.6f} → {max(float(x['B'])for x in csvread(u,'impact-pairs')):.6f} mm。未确认该差异的物理首因。
- [解绑前后 0.5 秒](edge-release-window.csv) 中，反向第 6 对两边目标相同，第 {flip['firstBody']} 槽解除时出现 {float(flip['atEndMm']):.8f} mm 位置差，速度从第 {flip['firstSpeed']} 槽不同，第 {flip['maxAt']} 槽位置差增至 {float(flip['postMaxMm']):.6f} mm。本对重叠峰值为 {float(flip['peakA']):.6f} → {float(flip['peakB']):.6f} mm。不能把这一个样本当成改进。
- [重复同一显示配置](edge-repeats.csv) 对齐筛查与十次组的前 3 个相位。三次组额外截图，场景初始时钟与总运行顺序也会变化。30 次中有 {sum(x['firstBody']!=''for x in near)} 次轨迹变化，持有期位置最大差 {span(near,'preBodyMaxMm'):.6f} mm，松手后达 {span(near,'postMaxMm'):.6f} mm，对桌峰值相差最多 {span(near,'peakDelta'):.6f} mm。[同配置联合复核](guard-repeats.csv) 也对齐前 3 个相位。实测位置或旋转不同的次数及终止后位置差为 A {repeated('A')}，B {repeated('B')}。两组物权与计分序列都相同。仅为同源一致性检查，未增加试次。
- 同一次序下多会话会得到相同执行器摘要，显示组有 {sum(x['ambiguousDigest']=='True'for x in joins)} 个会话无法靠摘要独立配臂。按 Unity 串行前缀、结束行、试次单双顺序、原始结果时间和实际末节掩码关联。每个会话只计一次。[复核程序](join8.py)。
- e1d79083 将观察器六轴上限改为双精度累加，记录有限、无界及无效位。与原三次同源复测，[168 条记录](../retire8Prod3/finite.csv) 中无效值 42 → 0。解绑前上限求和包含未配置轴的 float.MaxValue，不能当作施力。清空后上限为零，实际力与扭矩限制另见执行器。同批解绑位置跳变最大 {jump:.6f} → 0 mm。该开关仍默认关。

## 暂不采用持续阻尼

[编辑器试验](../roll8Ten/roll-pairs.csv) 独立提交 d2ee3d32，三次筛查 [7/7](../roll8Stage/tests.xml)，正向、反向、倾斜三种落杯各 10 对。两臂都保位。B 在已解绑、杯底上一物理步有正向法线冲量后施加 6 s⁻¹ 转动阻力。30 对均在首次冲量后才见轨迹分叉。无直接改动速度和位姿。未编入 APK。

| 松手 | 对桌重叠峰值，mm | 中位，mm | 变差次数 |
|---|---|---|---|""")
for x in csvread('roll8Ten','impact-summary'):
 gate.append(f"| {x['case']} | {float(x['AmaxpeakMm']):.6f} → {float(x['BmaxpeakMm']):.6f} | {float(x['AmedianpeakMm']):.6f} → {float(x['BmedianpeakMm']):.6f} | {x['deeper']}/10 |")
gate.append(f"""
[碰撞分步记录](../roll8Ten/roll-steps.csv) 中 B 总计施力 {sum(int(x['torque']) for x in roll)} 次。13/30 峰值变差。末帧角速度归零 {sum(float(x['spinA'])==0 for x in roll)}/30 → {sum(float(x['spinB'])==0 for x in roll)}/30，B 最大 {max(float(x['spinB'])for x in roll):.6f} rad/s。保留反向第 6 和第 9 对。下一次可试仅在真实冲量后越过接触偏移且向直立回摆时施加一次阻力，检查首次穿透、后继峰值、睡眠和终态。

## 性能与遗留项

去掉最初 50 槽，逐次只计新 revision 和新物理步。每次 P95 再取中位。执行器耗时只覆盖 PhysicsStep 回调，不含整个 PhysX 求解。

| 批次 | 接触采样 μs | 执行器 μs | 编辑器整帧 GC 中位字节 |
|---|---|---|---|""")
for name,label in ((g,'联合'),(r,'解绑'),(u,'掌面，含额外网格测量')):
 gate.append(f"| [{label}](../{name}/perf.csv) | {perf(name,'sampleUsP95Median')} | {perf(name,'executorUsP95Median')} | {perf(name,'editorMedianMedian')} |")
gate.append(f"""
[联合逐次耗时](../guard8Prod10/timings.csv) 中主线程采样与执行器分配峰值分别为 {perf(g,'sampleBytesMaxMax',0)} 和 {perf(g,'executorBytesMaxMax',0)} 字节。编辑器整帧仍有分配，不外推至头显。下一轮保留两个开关默认关闭，补做同条件截图与双开网格、杯底单次冲量、遮挡与桌面正式杯。全量统一版本、交接及真人验证仍待完成。""")
text='\n'.join(gate)+'\n'
import re
for link in re.findall(r'\]\(([^)]+)\)',text):assert (v/link).is_file(),link
with (v/'交付与复核.md').open('x',encoding='utf8')as f:f.write(text)
print(info['sha256'],counts)
