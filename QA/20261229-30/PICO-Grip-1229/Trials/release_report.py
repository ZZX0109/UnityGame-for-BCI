from pathlib import Path
import csv,json,math,hashlib,statistics,datetime,xml.etree.ElementTree as et
p=Path('PICO-Grip-1229'); d=p/'Trials/audit-pairs10'
apkdir=p/'Pack/Candidate2'
info=json.loads((apkdir/'manifest.json').read_text(encoding='utf8'))
def read(path):
 with path.open('r',encoding='utf-8-sig',newline='') as f:return list(csv.DictReader(f))
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def tests(batch):
 r=et.parse(p/batch/'tests.xml').getroot()
 return r.attrib['passed']+'/'+r.attrib['total']
q=read(d/'汇总.csv')
z=read(d/'逐次.csv')
pairs=read(d/'配对.csv')
assert len(pairs)==100 and all(t['计划一致']=='True' for t in pairs)
assert all(r['防护不符帧']=='0' and r['总数']=='10' for r in q)
assert sha(apkdir/'Neuralife-ADL5.apk')==info['sha256']
for run in ['pairs10','editRelease','visualRelease']:
 assert (p/run/'base.txt').read_text(encoding='utf-8-sig').strip()==info['source_revision']
 assert not (p/run/'tracked.patch').read_bytes()
a={r['用例']:r for r in q if r['防护']=='关'}
b={r['用例']:r for r in q if r['防护']=='开'}
assert len(a)==len(b)==10
prof=read(p/'pairs10/per-case-cost.csv')
def timing(mode,case,field):return float(next(v for v in prof if v['模式']==mode and v['动作']==case)[field])
def span(key,col,mode='开'):
 vals=[float(r[col]) for r in z if r['用例']==key and r['防护']==mode and r[col]!='']
 if not vals:return '—'
 lo,hi=min(vals),max(vals)
 return ('%.4f'%lo) if abs(hi-lo)<.00005 else ('%.4f–%.4f'%(lo,hi))
def tableRow(key,unit,metric):
 c,before=b[key],a[key]
 geom=span(key,metric)+' '+unit if metric else '—'
 if metric and key!='Stationary':geom+=f"（{c['达到完整实测目标']}/10）"
 return f"| {c['动作']} | {before['提前失去']} → {c['提前失去']} | {before['同伴提前失去']} → {c['同伴提前失去']} | {c['获得物权']}/10 | {geom} | {c['正常主动松开']}/10 |"
table='\n'.join(tableRow(*row) for row in [('ImmediateLift','mm','最大抬高mm'),('Lift','mm','最大抬高mm'),('Stationary','s','物理时间戳原差秒'),('Translate','mm','最大横移mm'),('SlowTranslate','mm','最大横移mm'),('Rotate','°','最大转角度'),('Release','',''),('TableRelease','',''),('Spike','',''),('Sustained','','')])
def delay(k):
 c=b[k]
 return f"{float(c['松手中位ms']):.1f} / {float(c['松手最慢ms']):.1f} ms"
def n(col):return sum(int(r[col]) for r in b.values())
def peak(col):return max(float(r[col]) for r in b.values())
def also(batch):
 t=[json.loads(l) for f in (p/batch/'daily/PicoGrip').glob('*/trace.ndjson') for l in f.read_text().splitlines()]
 return max(v['bodyPenetrationMm'] for v in t)
date=datetime.datetime.now().astimezone().isoformat(timespec='minutes')
md=f"""# Neuralife ADL 5 · PICO 裸手抓取 P0

**PICO 未复测。** 截至 {date}，交付的是已验包的软件候选。头显前台程序、用户掉落首因和真人验收均待确认。

**打开方式**　确认已授权头显使用 [Neuralife ADL 5 候选包](Pack/Candidate2/Neuralife-ADL5.apk) 后，戴上头显，打开应用，注视“倒牛奶”约 1.3 秒，确认显示“实时”，左手握杯 1，右手握奶瓶 2。尚未在头显安装或启动。

[最早异常帧](fix3/first.md) · [100 对软件回放](Trials/audit-pairs10/复测.md) · [实机待测表](Pack/Device/实机待测说明.md) · [APK 清单与签名](Pack/Candidate2/manifest.json) · [回退说明](Pack/构建与回退.md)

## 版本和回退

- 构建包名为 `{info['package']}`，版本 {info['version']} ({info['versionCode']})，DailyTaskLab，Unity 2022.3.62f3c1，Android ARM64 IL2CPP。{'签名证书与原包一致。' if info['same_signer_as_original'] else '签名证书与原包不同，禁止直接覆盖安装。'}两版包名相同，已保留原件，未执行安装、卸载或降级。
- 文件 SHA-256 为 `{info['sha256']}`。本机分支 `{info['build_branch']}`，提交 `{info['source_revision']}`。[输入清单](Pack/Candidate2/source.json) · [打包日志](Pack/Candidate2/unity.log)。
- [原始 APK 1.0.3 (4)](Pack/original-1.0.3-7aa0d3a96cd4.apk) 的 SHA-256 为 `{info['original_apk_sha256']}`。[原始源码](Before/base.txt) 在 3be97272，db0237cb 只增加观测和复现。A 隔离分支与 GitHub 的 5e68521a 分叉，已核对两者修改前 ADL、交互执行器与 Host 相同。未推送、未更改 WinA3 或主分支。
- 冷启动参数为整数 `dailyTask=2`、布尔 `dailyMetrics=true` 和 `dailyGripTrace=true`。实机不打开 `dailyReplay`。诊断文件为 daily-live-*.jsonl、grip-live-*.jsonl 及 *.executor.ndjson，位置见 [Daily] 和 [DailyGrip]。事件前后目标各半秒，开始或结束太近时按已有时间截断。环形记录可能重叠，按序号去重。有缓冲溢出时核对日志 clipped。
- 默认 `dailyGripGuard=true` 与整数 `dailyPracticeMs=0`，严格抓入与支撑距离不变。只有倒奶任务独立练习才用 30、50 或 65 ms，首选试测 50 ms。关闭布尔 `dailyGripGuard` 可同构建回退控制，用上述原包可完整回退。0 ms 只关闭弱支撑延续，不关闭孤立锚点拒绝保护。
- Training 应用包名为 `com.neuralife.barehandfreedomlab.training`。若页面有“上一项、重试、下一项、诊断”，请按 [Training 核对结果](Training/说明.md) 单独取证。沿用原有 65 ms 弱支撑、45 ms 暂停计分及完整帧要求。未修改其产品代码。PCVR 或其他包需另查输入与场景。

## 按任务书核对

| 项目 | 证据与结论 |
|---|---|
| 应用溯源 | [历史 APK](Pack/历史APK检查.csv) 已核对。[本机设备检查](Pack/adb-check.txt) 未发现头显，实际前台应用 BLOCKED |
| 首因记录 | 有效位、时间、物权、手侧、指面实测标志与法线、刚体、限值及失败前快照已接入。20 mm 缺省间隙不作实测。保存原始执行器记录。[最终版事件](pairs10/triage.csv) 中，20 次开保护突跳前后各保留 36 个新样本。关闭时 20 次均在故障帧结束，后续 0 个样本，未补帧 |
| 刚拿起掉 | 未真正取得物权与途中脱手分开。含[低接触量负例](fit1/unity.log)。即时和等抓稳后再抬使用同一 100 mm 输入。严格实测未全部达标 |
| 静持掉落 | 静持测试保留 10 秒。短时弱支撑仅在已有物权、同代次、同会话且有实测对向支撑时启用。局部缺点先做有效位诊断，未放宽 26 关节要求 |
| 移动与转腕 | 首个孤立的有效候选超限最多等待一帧且不超过 30 ms。重复超限只撤销异常侧，真实滑脱按执行器终态撤权。共用托盘或全局失效时中止。未扩大滑移限值或关重力碰撞 |
| 区分物件 | 只有倒奶练习的杯、瓶允许合格换指。精细捏合、刀柄和托盘保留原任务条件。未把杯瓶参数移植至其他场景，未完成其他物件的真人稳定性验证 |
| 自动化与构建 | [最终编辑器](editRelease/tests.xml) {tests('editRelease')}，[交替回放](pairs10/tests.xml) {tests('pairs10')}，[场景与物理](visualRelease/tests.xml) {tests('visualRelease')}。独立 [弱支撑专项](band2/tests.xml) {tests('band2')}，两个较短窗口的失败保留 |
| 设备验收 | BLOCKED。先按每动作 3 次筛查，再对能复现的主症状同一设备、同一手侧和物品交替 10 对。真人与实机字段留空 |

## 同源离线结果

[三次筛查](Trials/audit-base3-fix3/复测.md) 使用纯诊断基线 db0237cb 与初筛版 0802850c。第 90 帧左杯候选偏差约 122 mm，刚体距原目标仅 0.65 mm，运行限值 80 mm。基线仍有原绑定却调用全局清理。该故障在软件中可复现，不能据此断定用户在头显遇到相同原因。

下表为最终提交的 100 对 AB/BA 回放。A 关闭保护，B 打开保护，两侧练习窗口均为 0。每项 10 对，输入 SHA-256 与写入顺序均核对。前三个数字列分别为提前失去左杯、右手连带丢物、候选握持建立数。物体列括号内按原几何目标计数，和脚本通过数分开。

| 合成动作 | 提前失去 A → B | 右侧连带 A → B | B 建立 | B 刚体实测 | B 正常松手 |
|---|---:|---:|---:|---|---:|
{table}

- 连续突跳是故意制造的异常，目标是异常侧中止和另一侧保持，单列报告。正常释放以首个实际开指样本为起点，悬空中位 / 最慢 {delay('Release')}，放回桌面 {delay('TableRelease')}。合成意图已知。Lift 与 Release 共用动作，不合并为独立人群样本。
- B 组重新吸回 {n('误吸附')} 次，误报倒奶任务成功 {n('任务误计分')} 次。插值画面下杯与桌面重叠峰值为 {peak('穿透'):.4f} mm，持有段 {peak('桌杯持有峰值mm'):.4f} mm。直接按刚体姿态换算的峰值 {also('pairs10'):.4f} mm。测量范围限于杯与桌面，不能据此证明手与物件零穿透。换指后倾斜落杯在最终专项中三次的刚体重叠峰值分别为 0.342、2.776、0.187 mm，未达到零重叠。
- [每项各三次失追对照](Pack/Drop/README.md) 中，小指、拇指、腕和整手各 3 次，左杯 12/12 均提前失权。按合成意图这 12/12 都计为非主动掉杯。右瓶均保持，恢复后无重吸。保留凸网格底面的推测式连续碰撞检测后，插值画面的重叠峰值由 8.6054 mm 降为 0.0023 mm 以内。局部遮挡持续握持未达成。[逐关节旁路](Training/Shadow/说明.md) 中，只有缺小指的 3 次仍具备腕和此前确认的支撑指数据。最后可信输入到恢复约 55.56 ms，36 条中断样本都没有可验证的实时皮肤接触。
- [调整前](band1/weak.csv) 和 [调整后](band2/weak.csv) 的弱支撑试验使用 72 Hz 完整帧，拇指与杯壁实际间隙约 4.44 mm，持续 41.67 ms。0 ms 组提前撤权，误吸回由 3/3 降至 0/3。30 ms 组 3/3 在时限后中止。50 与 65 ms 各 3/3 正常保持至松开，弱支撑帧未参与计分。首轮曾把恢复帧 93 算作弱帧，后续改查实际消耗的 revision 90–92，旧失败留存。此处缺口与关节缺失分开。
- [冲击失败](visual1/tests.xml) 保留了真实脱落被误记松手的场景。[复测](visual2/tests.xml) 区分轻度偏移与实际 SlipDropped。过量冲击是故意注入的极端反例，不作为正常运动。系统失焦调用相同中止处理函数，头显生命周期仍待测。
- [运动平滑对照](Trials/motion-base3/对照.md) 只改变冻结轨迹上的后处理，不是重跑刚体仿真。限幅、平滑和重采样有滞后成本，均未默认启用。

## 性能与画面

[分项耗时](pairs10/per-case-cost.csv) 从第 50 帧起选持有段，突跳用例只比较首次异常之前的样本，物理步按序号去重。抬杯的接触采样中位用时 {timing('A','Lift','sampleUs50')/1000:.2f} → {timing('B','Lift','sampleUs50')/1000:.2f} ms。全部持有样本的采样 P95 为 {timing('A','全体','sampleUs95')/1000:.2f} → {timing('B','全体','sampleUs95')/1000:.2f} ms，执行器物理步 P95 为 {timing('A','全体','executorUs95'):.1f} → {timing('B','全体','executorUs95'):.1f} μs。执行器计时不含 PhysX 求解。整帧 GC 分配中位数 {timing('A','全体','editorFrameBytes50'):.0f} → {timing('B','全体','editorFrameBytes50'):.0f} 字节，包括测试桩与编辑器。线程计数持续为零，未作为独立分配量使用。只剔除绝不相交的手指与杯壁组合，保留原始顶点顺序和精确碰撞查询。以上数据不代表头显帧率。

[双手持物](visualRelease/daily/PicoGrip/Spike-1/hands-111.png) · [突跳提示](visualRelease/daily/PicoGrip/Spike-1/scene-90.png) · [主动张开](visualRelease/daily/PicoGrip/Spike-1/hands-184.png) · [换指练习](visualRelease/daily/PicoGrip/SwitchFinger-1/hands-111.png)。Unity 编辑器的独立观察相机用于检查动作。测试输入是合成手势，无法确认真人关节自然性、手指背面及遮挡后的视觉体验。

## 下次检查

保持唯一小时任务。先查 PICO 是否已连接并获授权，核对版本和真实失效路径。未到位时继续做局部遮挡旁路比较、倾斜落杯碰撞、持续性、画面和运行耗时复核。保留失败、日志与历史包，不覆盖主分支。
"""
out=p/'交付与验收.md'
with out.open('x',encoding='utf8') as f:f.write(md)
print(out)
