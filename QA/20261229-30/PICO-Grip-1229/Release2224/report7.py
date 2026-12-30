"""Build an evidence-based handoff only once all the batch records have been verified."""
from pathlib import Path
import json,csv,statistics as st,datetime,hashlib,math,collections,subprocess
import xml.etree.ElementTree as ET
v=Path(__file__).resolve().parent
p=v.parent
expected='73044048e3976b84aa1a705de87b3e332cec9cb8'
def csvread(name,f):
 with (p/name/(f+'.csv')).open(encoding='utf-8-sig',newline='')as stream:return list(csv.DictReader(stream))
def hashfile(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def file(f):return json.loads(f.read_text(encoding='utf-8-sig'))
old=[]
for i in (5,6,7):
 folder=p/'Pack'/('Candidate'+str(i));info=file(folder/'manifest.json')
 assert hashfile(folder/'Neuralife-ADL5.apk')==info['sha256']and info['signature']['v2']=='true'
 assert info['package']=='com.neuralife.dailyhands.adl5'
 old.append(info['certificate_sha256'])
assert len(set(old))==1 and info['source_revision']==expected and info['versionCode']==8 and info['version']=='1.0.7'
assert any('DailyTaskLab' in x for x in info['scenes'])
assert (p.parent/'A-Week-1229/WinA3/base.txt').read_text(encoding='utf-8-sig').strip().startswith('106fce62')
g='guard7Ten';r='r7Ten';u='p7Ten';baseline='guard7Retry';band='band7Pair'
counts={}
for name,total in [(baseline,22),('p7Stage',5),('r7Stage',7),('editV7',179),(u,5),(r,7),(g,22),('visualV7',31),(band,4)]:
 folder=p/name
 assert not (folder/'tracked.patch').read_bytes()and (folder/'base.txt').read_text(encoding='utf-8-sig').strip()==expected
 report=ET.parse(folder/'tests.xml').getroot()
 assert report.get('total')==str(total) and report.get('skipped')=='0'
 problems=sorted(x.get('name')for x in report.iter('test-case')if x.get('result')!='Passed')
 assert problems==(['BandControl','BandShort']if name==band else []),(name,problems)
 if name in ('editV7',band):continue
 a=csvread(name,'check')
 assert all(x['result']=='ok'and x['sha']==expected for x in a)
 assert len(a)=={'visualV7':72}.get(name,2*total*(10 if name in (u,r,g)else 3))
 assert not any(x[k]=='True'for x in a for k in ('wrongScore','rebound','peerLost','weakScored','newLeftScoreWhileRevoked'))
 if name!='visualV7':assert all(x['sameConsumption']=='True'for x in a)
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
def geo(side,key,d=0,phase='hold'):return pair([x for x in csvread(u,'geometry7-summary')if x['case']=='ALL' and x['side']==side and x['phase']==phase and x['display']=='True'],key,d)
dose=[x for x in csvread(r,'frame-deltas')if x['case'] in ('ReverseOpen','RollOpen')]
assert len(dose)==20 and all(x['sameDecisions']=='True'and float(x['preMaxMm'])==0 for x in csvread(r,'frame-deltas'))
jump=max(float(x['AJumpMm'])for x in dose);deg=max(float(x['AJumpDeg'])for x in dose)
assert max(float(x['BJumpMm'])for x in dose)==0
assert all(float(x['BSpeedChange'])==float(x['BSpinChange'])==0 for x in dose)
assert len([x for x in csvread(r,'timing') if x['originalPrecontactGate']=='False'])==3
sg=[x for x in metrics if x['case']=='Stationary']
mid=st.median(float(x['lastHalfMedianSag'])for x in sg)
def average(name):return [x for x in metrics if x['case']==name]
gate=['# ADL 5 1.0.7 (8) · 杯瓶持握与松手复核','',f"""**PICO 未复测。** 本机 Unity 2022.3.62f3c1、合成裸手输入 72 Hz、物理步 50 Hz。实际应用、真人掉落首因、设备性能和体验验收均待测。新增两项仅用于单独对照。正常过程没有新的脱手优势，落杯仍有反例。

**打开方式**　核实头显前台确为 Neuralife ADL 5 和下列版本后，在裸手模式选择“倒牛奶”，确认“实时”，左手握杯 1，右手拿奶瓶 2。若为 [Training](../Training/说明.md) 则单独走“诊断”，不套用此包和窗口。

[独立 APK](../Pack/Candidate7/Neuralife-ADL5.apk) · [清单](../Pack/Candidate7/manifest.json) · [解绑帧对照](../r7Ten/解绑对照.html) · [松手实机待测表](松手实机待测.csv) · [掌面实机待测表](掌面实机待测.csv)

- 包名 com.neuralife.dailyhands.adl5，场景 DailyTaskLab，分支 qa/neuralife-a-isolated-1229，提交 {expected}。SHA-256 为 {info['sha256']}。签名 v2 和前两版证书一致。已保留 [1.0.6 (7)](../Pack/Candidate6/manifest.json)、[1.0.5 (6)](../Pack/Candidate5/manifest.json) 和原包。Windows WinA3 仍为 106fce62。未安装、未推送，未触发任何实体控制。
- 按 [设备表](../Pack/Device/实机待测说明.md) 隔离来源。仅在已授权诊断会话设置 dailyTask=2、dailyMetrics=true、dailyGripTrace=true、dailyGripGuard=true。正式评测 dailyPracticeMs=0。勿传 dailyReplay。采集 daily-live、grip-live、同名执行器证据和主观张手时间。无法辨别意图时记未知。
- 两张练习表各自先做三次筛查。可复现后每项 10 对，AB / BA 交替，均用 50 ms，dailyFirmVessels=false。A 关闭两项。B 仅打开对应的布尔参数 dailyPreserveReleasePose 或 dailyProtectVesselPalm。两项均只在倒奶且保护开启、窗口为 30 / 50 / 65 ms 时生效。关闭对应开关即可回退，不需要更改物理参数。保留完整关节、主动释放、原抓取和滑移限制。

## 回归结论

[EditMode 专项](../editV7/tests.xml) 179/179，[原配置 PlayMode 专项](../visualV7/tests.xml) 31/31。原输入、版本号、实际开关、逐步命令与事件会话分别校验。此前 [11/16](../guard7Options/tests.xml) 的失追与失焦断言把撤权输入当成了新样本，保留失败。改为核对失效槽、授权 revision 和失焦终止时刻，未放宽产品判定。以下是专项测试，不包含全工程或头显验收。

| 分项 | 三次筛查 | 十次交替配对 | 单次变化 |
|---|---|---|---|
| 解绑 | [7/7](../r7Stage/tests.xml) | [7/7，70 对](../r7Ten/release-pairs.csv) | 只切换正常松手保位 |
| 掌面 | [5/5](../p7Stage/tests.xml) | [5/5，50 对](../p7Ten/geometry7-pairs.csv) | 只切换容器掌面显示避让 |
| 联合安全 | [22/22](../guard7Retry/tests.xml) | [22/22，220 对](../guard7Ten/check.csv) | 两项同开对照同关，窗口相同 |

三组十次配对按批次分开，同号两侧输入摘要、故障注入、动态槽和物理步、执行器消费一致。多组复用脚本，不能相加推断真人成功率。以下为联合安全组，数字为 A → B，严格项以未舍入值统计，保留原工程判据。

| 场景 | 主动释放正常 / 每组 10 次 | 刚体实测范围 | 严格达标 / 每组 10 次 |
|---|---|---|---|
| 立即抬杯 | {fmt('ImmediateLift')} | {rng(sec('ImmediateLift'),'lift')} mm | 100 mm　{shots('ImmediateLift','strict100')} |
| 常规抬杯 | {fmt('Lift')} | {rng(sec('Lift'),'lift')} mm | 100 mm　{shots('Lift','strict100')} |
| 静持 | {fmt('Stationary')} | {rng(sec('Stationary'),'stableDuration',9)} 秒 | 500 步　{shots('Stationary','fullSteps')}，原始时钟 ≥10 秒　{shots('Stationary','strict10')} |
| 慢移 | {fmt('SlowTranslate')} | {rng(sec('SlowTranslate'),'shift')} mm | 200 mm　{shots('SlowTranslate','strict200')} |
| 平移 | {fmt('Translate')} | {rng(sec('Translate'),'shift')} mm | 200 mm　{shots('Translate','strict200')} |
| 转腕返回 | {fmt('Rotate')} | {rng(sec('Rotate'),'turn',6)}°，返回偏差 {rng(sec('Rotate'),'back',5)}° | 45° 且返回 ≤5°　{shots('Rotate','strict45')} |

- [运动目标与刚体](../guard7Ten/motion7.csv) 及 [逐帧数据](../guard7Ten/movement-frames.csv)。静持共 720 个输入间隔，原始固定步为 0.019999999553 秒，工程判据 9.999 秒另报。静持后半程中位高度误差 {mid:.6f} mm，与 85 g 空杯、9.81 m/s²、1200 N/m 所得静态挠度 0.694875 mm 接近。该误差没有通过补高度或取消重力掩盖。观察到的亚毫米偏差不能解释头显意外掉落。
- 合成输入两组各 220/220 建立绑定。各 150 次正常到达张手，意外提前失权 0。另各有 40 次失追或局部缺失、10 次失焦、10 次持续候选超限及 10 次真实物理脱落。计入这些有意注入的异常，张手前失权各 70/220，单列原因，不能据此计算设备掉落率。原任务误成功、重新吸回、独立物品异常连带失权均为 0。主动开度首次变化到解绑中位 / 最慢为 {lag('motionMs')} ms，含指令零幅边界为 {lag('boundaryMs')} ms。人的真实张手时刻未知。
"""]

gate.append(f"""## 首因与失追

1. [每只手的事件](../guard7Ten/event-windows.csv) 对齐动态序号、输入槽、revision 和执行器记录号。第 90 槽单次 SlipExceeded 拒收异常候选，未误作脱落，持续异常在 91 撤销本手。强碰撞的 SlipDropped 以执行器事件为准，采样提示可能晚一帧。系统失焦从 before-clear 保留 SessionLost，最后一次有效 revision 是 89，之后没有补造 0.5 秒窗口。非终止场景按首次异常前后各 0.5 秒取样，未覆盖的样本保留缺口。[较早关闭保护的对照](../pairs10/triage.csv) 单列。
2. [缺关节逐槽核对](../guard7Ten/partial-slots.csv) 和 [整段](../guard7Ten/partial-events.csv) 中，输入 90–92 缺小指、拇指、腕或整手均撤销左手物权，80/80。第 93 槽数据恢复，旧绑定没有复用。右手可继续计全局物理步，左手在缺失时无新的授权计分版本。只有缺小指的 20 次仍有腕和原确认指对位置，但无新鲜皮肤测量，源 epoch 已变。末次可信输入至恢复为 55.56 ms，只有 65 ms 覆盖这段输入时间。旁路基于有效指尖相对原杯的径向变化和朝向，不生成补点、接触或授权。持续锚点错误时指尖径向漂移也可接近零，单凭指尖不能判定握持。
3. [短窗口反例](../band7Pair/tests.xml) 保留 2/4。完整关节下的弱接触约 41.67 ms，0 和 30 ms 在两组各 3/3 提前失权，50 和 65 ms 各 3/3 正常释放。[原窗口对照](../band7Pair/verified/firm.csv) 切换的是既有刚度试验，新两项均关。分组按日志中的实际配置，0 ms 不启用练习。不能把完整关节的弱接触恢复当作遮挡恢复。

## 解绑、手指和碰撞

**保位选项暂不默认开启。** [四阶段记录](../r7Ten/retire-validated.ndjson) 仅在原绑定六轴自由、无投影、原运动学锚点、插值刚体、物主主动松开时先清驱动再按原连接销毁。取消、手部重置、全局清理和物理脱落保留原安全路径。未改重力、碰撞、力上限或物权判据。转腕中张手的刚体瞬变峰值由 {jump:.6f} mm、{deg:.6f}° 降到 0，瞬时速度、角速度未被重写。[运行路径记录](../r7Ten/release-trace.csv) 与 [逐试次分解](../r7Ten/release.csv) 分开保留。

| 解绑后对桌重叠 | A 峰值 → B 峰值，mm | 中位，mm | B 更深 / 10 |
|---|---|---|---|""")
for x in csvread(r,'impact-summary'):
 gate.append(f"| {x['case']} | {float(x['AmaxpeakMm']):.6f} → {float(x['BmaxpeakMm']):.6f} | {float(x['AmedianpeakMm']):.6f} → {float(x['BmedianpeakMm']):.6f} | {x['deeper']} |")
gate.append(f"""
[首帧对照](../r7Ten/frame-deltas.csv) 中，反向第 9 对在第 158 帧首次分叉，A 跳变约 0.483 mm，B 保持原位。两组第 167 帧出现首个非零冲量，172 帧首次重叠。物理步 124 的 B 峰值约 2.180 mm。反向第 2、5、8 对的 B 组在第一次冲量当步即重叠，原先“冲量早于重叠”的观测不再成立。[逐步碰撞](../r7Ten/impact-by-step.csv) · [保留反例](../r7Ten/timing.csv)。编辑器额外观察器的解绑前六轴最大力单精度求和溢出，原始 retire.ndjson 保留，校验副本把总和标为 null、sumOverflow=true。驱动归零后的值有效。实际施力上限单独读取执行器，Power 为 40 N / 6 N·m，Pinch 为 22 N / 3.3 N·m。

**掌面选项只影响显示。** [网格分段](../p7Ten/geometry7-summary.csv) 对照 16 个壁碰撞盒。左杯和右瓶仅统计有采样的手侧，右手仅 BottleReturn。非末节包含近节手指，不能等同于掌心。没有证明连续网格和全部物体零穿透。

| 持有期显示 | 左杯 A → B | 右瓶 A → B |
|---|---|---|
| 有壁内顶点的帧数 | {geo('Left','wallFrames')} | {geo('Right','wallFrames')} |
| 末节进入壁内帧数 | {geo('Left','distalFrames')} | {geo('Right','distalFrames')} |
| 食指距离中位数的中位数，mm | {geo('Left','indexMedianOfMediansMm',3)} | {geo('Right','indexMedianOfMediansMm',3)} |
| 拇指距离中位数的中位数，mm | {geo('Left','thumbMedianOfMediansMm',3)} | {geo('Right','thumbMedianOfMediansMm',3)} |

从 Unity 背侧图可见，转腕时手指弯向杯背，右手握瓶时手指偏直。掌面避让后指尖距离增大，存在悬空间隙风险。单帧不能证实自然性。[左杯](../p7Stage/daily/ProbeV7Palm/PicoGrip/Rotate-1/back-226.png) · [右瓶原图](../p7Stage/daily/ProbeV7Palm/Reference/PicoGrip/BottleReturn-1/bottle-111.png) · [右瓶避让](../p7Stage/daily/ProbeV7Palm/PicoGrip/BottleReturn-1/bottle-111.png) · [张手中](../r7Stage/daily/ProbeRetire/PicoGrip/RollOpen-1/hands-156.png)。

## 性能与遗留项

去掉最初 50 槽，逐次只计新 revision 和新物理步。每次 P95 再取中位。执行器耗时只覆盖 PhysicsStep 回调，不含整个 PhysX 求解。

| 批次 | 接触采样 μs | 执行器 μs | 编辑器整帧 GC 中位字节 |
|---|---|---|---|""")
for name,label in ((g,'联合'),(r,'解绑'),(u,'掌面，含额外网格测量')):
 gate.append(f"| [{label}](../{name}/perf.csv) | {perf(name,'sampleUsP95Median')} | {perf(name,'executorUsP95Median')} | {perf(name,'editorMedianMedian')} |")
gate.append(f"""
[联合逐次耗时](../guard7Ten/timings.csv) 中主线程采样与执行器分配峰值分别为 {perf(g,'sampleBytesMaxMax',0)} 和 {perf(g,'executorBytesMaxMax',0)} 字节。编辑器整帧仍有分配，不外推至头显。下一轮保留两个开关默认关闭，优先查杯底换边冲量与接触求解，补测食指贴合、持续遮挡和桌面正式杯。全量统一版本、交接及真人验证仍待完成。""")
text='\n'.join(gate)+'\n'
import re
for link in re.findall(r'\]\(([^)]+)\)',text):assert (v/link).is_file(),link
with (v/'交付与复核.md').open('x',encoding='utf8')as f:f.write(text)
print(info['sha256'],counts)
