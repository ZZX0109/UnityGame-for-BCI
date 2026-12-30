from pathlib import Path
import csv,hashlib,json,re,subprocess,statistics
import xml.etree.ElementTree as ET
out=Path(__file__).resolve().parent
root=out.parent
sha='314a5228f5d49800c4d45804742926dae41627b5'
def rows(path):
 with (root/path).open(encoding='utf-8-sig') as f:return list(csv.DictReader(f))
def digest(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def truth(test,why):
 if not test:raise ValueError(why)
source=root.parent/'A-Sim-1229'
pack=root/'Pack/Candidate5'
def git(*args):return subprocess.check_output(['git','-C',source,*args]).decode().strip()
manifest=json.loads((pack/'manifest.json').read_text(encoding='utf-8-sig'))
previous=json.loads((root/'Pack/Candidate2/manifest.json').read_text(encoding='utf-8-sig'))
truth(not (source/'Temp/UnityLockfile').exists() and git('status','-uno','--short')=='','active editor or source drift')
truth(git('branch','--show-current')==manifest['build_branch']=='qa/neuralife-a-isolated-1229','branch')
truth(git('rev-parse','HEAD')==manifest['source_revision']==sha,'revision')
truth(manifest['sha256']==digest(pack/'Neuralife-ADL5.apk'),'apk')
truth(manifest['same_signer_as_original'] and manifest['certificate_sha256']==previous['certificate_sha256'],'signer')
truth(manifest['version']=='1.0.5' and manifest['versionCode']==6 and manifest['package']=='com.neuralife.dailyhands.adl5','package')
truth(manifest['scenes']==previous['scenes'] and manifest['engine']==previous['engine'],'scene')
truth(digest(root/'Pack/Candidate2/Neuralife-ADL5.apk')==previous['sha256'],'previous APK')
for batch,total,fail in [('editOpen5',162,0),('visualOpen5',28,0),('release10Open5',5,0),('pairs10Open5',10,0),('bandOpen5',4,2)]:
 d=root/batch
 truth((d/'base.txt').read_text(encoding='utf-8-sig').strip()==sha and not (d/'tracked.patch').read_bytes(),batch)
 xml=ET.parse(d/'tests.xml').getroot()
 truth(tuple(int(xml.get(k)) for k in ('total','passed','failed','skipped'))==(total,total-fail,fail,0),batch)
 if fail:truth({t.get('name') for t in xml.iter('test-case') if t.get('result')=='Failed'}=={'BandControl','BandShort'},batch)
pair='Trials/audit-pairs10Open5/'
tests=rows(pair+'逐次.csv')
old=rows('Trials/audit-pairs10/逐次.csv')
arms=rows(pair+'汇总.csv')
timing=rows('release10Open5/timing.csv')
first=rows('release10Open5/first-windows.csv')
swap=rows('release10Open5/axis.csv')
weak=rows('bandOpen5/weak.csv')
motion=rows('pairs10Open5/motion.csv')
events=rows('visualOpen5/triage.csv')
faults=rows('Release1918/Shadow/episodes.csv')
def keys(group):return {(r['用例'],r['轮次'],r['防护']):r['合成输入SHA256'] for r in group}
truth(len(tests)==len(old)==len(keys(old))==200 and keys(tests)==keys(old),'paired inputs')
truth(len(arms)==20 and len(faults)==12 and len(motion)==30,'counts')
truth(len(first)==438 and len(swap)==50,'motion windows')
truth(len(weak)==12 and all(x['持有期间弱帧计分次数']=='0' and x['重新吸回']=='False' and x['误报成功']=='False' for x in weak),'unexpected recovery')
for ms in ('0','30','50','65'):
 g=[x for x in weak if x['容错ms']==ms]
 truth(len(g)==3 and all(x['正常释放']==('True' if ms in ('50','65') else 'False') for x in g),ms)
def group(c,g):return next(x for x in arms if x['用例']==c and x['防护']==g)
def mm(v):return f"{float(v):.4f}"
strict=[]
for case in ['ImmediateLift','Lift','Stationary','Translate','SlowTranslate','Rotate','Release','TableRelease','Spike','Sustained']:
 a=group(case,'关');b=group(case,'开')
 trial=[x for x in tests if x['用例']==case and x['防护']=='开']
 truth(len(trial)==10 and b['获得物权']=='10' and b['持有且意图可判']=='10' and b['意图未知']=='0' and b['误吸附']=='0' and b['任务误计分']=='0',case)
 val=[float(x['实测未舍入']) for x in trial]
 dim=trial[0]['单位']
 metric=f"{mm(min(val))}–{mm(max(val))} {dim}（{b['达到完整实测目标']}/10）"
 if case in ('Spike','Sustained','Release','TableRelease'):metric='—'
 lag=f"{b['松手中位ms']} / {b['松手最慢ms']}" if b['松手中位ms'] else '—'
 strict.append(f"| {b['动作']} | {a['提前失去']} → {b['提前失去']} | {a['同伴提前失去']} → {b['同伴提前失去']} | {metric} | {b['正常主动松开']}/10 | {lag} |")
rotation=[r for r in motion if r['trial'].startswith('Rotate-')]
missed=sum(r['physics226']=='False' for r in rotation)
sag=[float(r['finalLagMm']) for r in motion if not r['trial'].startswith('Rotate-')]
rise=group('Rotate','开')
a,b=timing
crosstable=[]
for r in rows('release10Open5/summary.csv'):
 name={'SwitchFinger':'换指后放手','TableRelease':'放回桌面张手','Release':'悬空松手','Rotate':'转腕回正再松手','TiltedRelease':'保留 6° 倾斜再松手'}[r['case']]
 def show(key):return f"{float(r['AMax_'+key]):.5f} → {float(r['BMax_'+key]):.5f}"
 crosstable.append(f"| {name} | {show('rigidMm')} | {show('renderMm')} | {show('lagMs')} |")
message=f"""# ADL 5 1.0.5 · PICO 抓取复核

**PICO 未复测。** 本轮修复了软件回放中张手带动杯底倾斜的问题。[头显检查](attached.txt)没有已授权设备。实际运行的应用、三类现场掉落的原因和真人成功率仍未知。

**打开方式**　已获授权并确认运行下列包后，打开 Neuralife ADL 5，注视“倒牛奶”约 1.3 秒，确认“实时”，左手握杯 1，右手握奶瓶 2。本次没有在头显安装、启动或覆盖应用。

[候选 APK](../Pack/Candidate5/Neuralife-ADL5.apk) · [清单](../Pack/Candidate5/manifest.json) · [实机待测总表](../Pack/Device/实机待测说明.md) · [松手专项待测](松手实机待测.csv) · [最早异常帧](../release10Open5/first-windows.csv)

## 同一构建只对比手指拟合修复

倒奶任务中，手腕锚点获准后，若指间距扩大且四指总弯曲角下降，软件暂时跳过指形拟合产生的额外位姿变化，并重建其参考。触发要求同一会话中相邻的新输入相隔大于 0 且小于 45 ms，张开速度至少 72 mm/s，总伸展速度至少 72°/s。仍由原接触、支撑、物权与物理执行器决定松手。未调整抓入、滑移限制、弹簧、重力、碰撞或桌面高度。

[五项各十对](../release10Open5/paired.csv)是 Unity 模拟。两组均启用抓握保护、相同练习窗口与连续碰撞。A 仅在编辑器中恢复原指形拟合，B 启用本次改动。按试次交替 AB 与 BA，逐对核对原始关节字节。换指用 50 ms 练习，其余用 0 ms。每侧均为 50/50 取得物权、主动张手前意外脱手 0/50、正常解绑 50/50，无重新吸回或误报倒奶成功。解绑中位时延 55.556 → 41.667 ms，其中 37 对提前一个 72 Hz 样本，13 对相同。重复合成动作不代表独立人群。

| 同动作，各 10 对 | 刚体与桌面最大重叠 mm | 插值画面最大重叠 mm | 最慢解绑 ms |
|---|---:|---:|---:|
{chr(10).join(crosstable)}

- 第 3 对换指，A 在第 71 帧已有 1.489° 偏转，B 为 0.015°。A 在第 171 帧重叠 2.780 mm，B 同帧为 0。第 4 对桌面放手，A 在第 247 帧仍有绑定时已穿入 0.371 mm，第 249 帧达 1.054 mm。B 同帧为 0.00163 mm。按相同输入帧保存首偏和 A 峰值前后各 36 帧，两侧的物理步相位分别记录。
- [独立几何复算](../release10Open5/wall-base.csv)按 16 个侧壁盒及半径 44.5 mm 的杯底外包圆检查。B 组侧壁最低仍离桌 3.787 mm，末帧底缘与桌平面的绝对偏差不超过 0.00135 mm。换指 B 组全程最大值出现在绑定前，**只看解绑后**的重叠峰值为 2.77953 → 0.0000522 mm。桌面张手仅解绑后为 0.93555 → 0.00270 mm。主动倾斜留有约 0.200 mm 瞬时穿入，六度对照未全部消除。
- [方向及分段核对](../release10Open5/axis.csv)中，换指 10 次均在第 71–82 帧检测到指形变化，真正放手阶段另有 3 帧触发，绑定代号在此期间保持。6° 对照在张手期间的有符号杯体转角为 5.995–6.003°，倾斜落杯仍有 0.200 mm 峰值。原桌面与换指专项的 0.1 mm 检查未外推到倾斜动作。张手和转腕同时发生、反方向旋转、右手奶瓶及掌内微调仍需独立验证。
- [编辑器耗时](../release10Open5/timing.csv)按第 50 帧起的持有段计算。采样 P95 由 {a['sampleUs95']} 降至 {b['sampleUs95']} μs，独立物理步执行器 P95 为 {a['executorUs95']} → {b['executorUs95']} μs，整帧 GC 分配中位 {a['frameBytes50']} → {b['frameBytes50']} 字节。包含录制和测试开销，不能据此估算头显帧率或因果收益。
- 已查看 Unity 回放截图中的[换指](../visualOpen5/daily/PicoGrip/SwitchFinger-1/hands-90.png)、[转腕](../visualOpen5/daily/PicoGrip/TiltedRelease-1/hands-111.png)和[桌面松手后](../visualOpen5/daily/PicoGrip/TableRelease-1/hands-276.png)。杯壁遮住远侧手指，松手后拇指仍贴近杯面，图像无法证明五指均无穿模。上述深度只测杯桌。

## 三类症状和负例

[每动作三次](../Trials/audit-visualOpen5/复测.md)之后，主回放另做[100 对同输入 AB/BA](../Trials/audit-pairs10Open5/复测.md)，A 关闭整套保护，B 打开，两侧练习窗口均为 0 ms。100 对原始输入摘要还逐一核对了上一版。两组对比开关的含义不同，不累计样本。下表每行 10 对，B 均为 10/10 取得物权、意图已知、无重吸和误计分，失追另列。

| 合成动作 | 提前失去左杯 A → B | 连带失去右瓶 A → B | B 刚体严格目标 | B 正常释放 | B 松手中位 / 最慢 ms |
|---|---:|---:|---|---:|---:|
{chr(10).join(strict)}

1. 连续异常时左杯按规则安全中止，保留这 10 次提前失权。孤立锚点超限与真实物理脱落分别核查。[配对事件](../pairs10Open5/triage.csv)及[专项首事件](../visualOpen5/triage.csv)记录手侧、物品和前后样本。人为物理冲击造成真实脱落 3/3，焦点丢失时整局中止 3/3。启用保护的 20 次锚点异常前后各有 36 条新输入。关闭保护的 20 次均立即结束，完整保留前 36 条，未补后续帧。未知的真人意图和现场原因均不代填。
2. [位移与物理步](../pairs10Open5/motion.csv)按未取整的 100 mm、200 mm、45° 和 10 s 复核。两个抬升动作末段目标与杯底相差 {min(sag):.4f}–{max(sag):.4f} mm，与 0.085 kg 杯在 1200 N/m 下的理论静态下沉 0.6949 mm 相近。转腕峰值第 226 帧有 {missed}/10 次在物理步前被第 227 帧替换。另两次虽提交峰值但实测略低于 45°。最高角度实测达标 {rise['达到完整实测目标']}/10，保留未达标记录。原程序的 90 mm、190 mm、40° 断言未调整。
3. [失追旁路](Shadow/episodes.csv)保留缺小指、拇指、腕及整手各 3 次。12/12 已取得左杯又在计划张手前失权，含失追的意外脱手率为 12/12，右手在缺失前后保持原绑定。小指 3 次有腕与原支撑指数据，但缺少实际皮肤接触测量，完整输入的会话代次已变化。[时间预算](Shadow/summary.csv)显示从最后有效样本到恢复需 55.56 ms。只旁路核对，无跨会话续持，未降低 26 关节要求。
4. [弱支撑专项](../bandOpen5/weak.csv)是完整输入下约 4.44 mm 间隙、持续 41.67 ms。0 和 30 ms 分别 3/3 提前失权，50 和 65 ms 各 3/3 持续到主动松手。12 次均无弱帧计分、恢复后重吸或误报成功。[NUnit 2/4](../bandOpen5/tests.xml)保留两项短窗口失败，不能把弱支撑等同于缺关节。
5. 自动化结果为[专项编辑器 162/162](../editOpen5/tests.xml)、[场景与物理 28/28](../visualOpen5/tests.xml)、[松手 5/5](../release10Open5/tests.xml)、[主回放 10/10](../pairs10Open5/tests.xml)。这些数字限于运行过的专项，并非全工程通过。单独保留[原始故障](../fix3/first.md)、[原版交付](../交付与验收.md)和 [Training 审查](../Training/说明.md)。

## 版本、回退和实机待测

- Neuralife ADL 5，com.neuralife.dailyhands.adl5，1.0.5 (6)，DailyTaskLab，Unity {manifest['engine']}，ARM64 IL2CPP。APK SHA-256 为 {manifest['sha256']}，与历史包签名证书一致。[构建输入](../Pack/Candidate5/source.json)和[日志](../Pack/Candidate5/unity.log)均已留存。
- 本机 qa/neuralife-a-isolated-1229 @ {sha}。fa4e13f2 处理张手，314a5228 增加场景对照并设置版本。隔离分支和 [GitHub 优化分支](github.json) 的 5e68521a 有分叉，现场版本未确认。未推送、未替换 Windows WinA3。保留 [1.0.4](../Pack/Candidate2/Neuralife-ADL5.apk) 和 [1.0.3](../Pack/original-1.0.3-7aa0d3a96cd4.apk)，不自动卸载或降级。
- ADL 5 冷启动诊断参数为 dailyTask=2、dailyMetrics=true、dailyGripTrace=true，禁用 dailyReplay。常规使用 dailyGripGuard=true、dailyPracticeMs=0。只在单独练习时试 50 ms。dailyGripGuard=false 关闭整套保护。仅恢复旧拟合的对照开关限编辑器使用。需从对应提交复建时，按[构建与回退](../Pack/构建与回退.md)使用新输出名并显式设 -Version 1.0.5 -Code 6。
- 若前台是 Training，按该应用自己的诊断流程取证。ADL 5 的[新增松手表](松手实机待测.csv)按 1.0.4 对 1.0.5 分组，要求对应开关、设备、任务、姿态、手侧与物品一致。先各筛查 3 次，复现后再按 AB/BA 各测 10 对。没有可比版本时保留空白。现场三类故障和真人操作验收均为 BLOCKED，记录及录像仅保存在本机授权目录。
"""
for link in re.findall(r'\]\(([^)]+)\)',message):
 truth((out/link).is_file(),link)
with (out/'交付与复核.md').open('x',encoding='utf8') as f:f.write(message)
print('Verified report',len(message),manifest['sha256'])