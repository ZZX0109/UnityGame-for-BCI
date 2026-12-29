# B 专项软件验收 · 2026-12-29

[操作卡](B_MANUAL.md) · [复算和回退](B_REPRODUCE.md) · [装配草案](B_MECHANICAL.md) · [补充研究预登记](B_PROTOCOL.md) · [70 行需求追踪](OKR.csv) · [前版基线](ACCEPTANCE.md)

## 1　入口与版本

打开 Dual，feature/exo-okr-offline。Unity 2022.3.62f3c1 的 Neuralife → 00. Project Dashboard → 外骨骼与遥操作。选 EX02 专项，载入 right-L-link-open-+0--0.04，转腕并切换人体和机构。若用 Windows，从程序首页的同名入口进。EX01 录入，EX03 手动仿真与配对，EX06 同源复盘，EX07 仅隔离副本。EX04 右手 RH5，EX05 另进原生七轴场景。人工体验留给用户。

E 代表工程同级 DualEvidence-1229-0834。旧包保留。首版 E/Windows-4e26fee6 的源码 4e26fee69ff20cb9425e59a010278cb4c88e0a8e。复核版源码 a1d56b280b87c6ba6e43e793bc3273179d9396ed。最终文档提交与工作区见 CURRENT.md 和 E/Delivery 的清单。没有修改 A、C、D、main、统一版或远端引用。已授权的九项之前已推送至 4f592722。

## 2　哪些是新增

- 沿用 DualPanel、R6/FExo、原接触场景、VirtualElbow、CoupledReach、G2 模型、七轴求解器、独立输入协议、旧 EX 压缩回放和故障保护。R 练习与 T 控制器相互独立，P 无控制写权限。
- feb99e9c 加入逐关节代理，790bd024 新增 BHandRig、BView、BPractice、BCup 和测试，4e26fee6 加入配置跳转与手套假设。a1d56b28 同步 A 的布局保护、核对 EX01 字节后重算、独立故障副本、退让候选与输入保护。桌面杯仅解析接触，未接入 A 的权威抓取或计分。EX07 掉电副本仅移除支撑后计算 50 个 10 ms 重力步，其余停止不外推。
- 40d08d7c、663197b8、5ea0b30e、60140cfb 分别补装配与按需、信号与掌系、事件与 MuJoCo、驻车与查看器。a155d179 七轴独立校核，71bbf4f1 显式映射抓次。312b0477 汇总离线复算。518eb5fb、acb62a2f、d3524929 和 15cd7159 为三组研究、否定结果及改进。f8665c4e 为查看器与全名对照。具体差异见 E/Delivery，逐提交可用 git show 查看。

13:24 只读复核发现 A 本机候选 fc5b9d97d0920cb7b1c1149a89148e6e8a6e4f07 已经由 6e414d1d 接入 B 运行时、43b2da89 接入离线对照。86 个文件与 B 的 Git 对象逐一相同，范围内无额外工作区差异。再次正向校验因已有改动而拒绝，git apply --reverse --check 通过。**当前 A 候选不需要再应用补丁。** 早期 9ab250a3 的差异仅供复原和评审。此核对没有修改 A，也不说明 A 的当前全量结果。跨场景的权威接触、实际独立观测与计分仍需 A 验证。

## 3　对照结果与最小反例

本节的 B0 至 B7 文件夹以 E/BRebuilt 为根，补充研究以 E/Recheck-15cd7159 为根。Unity、旧例、Selection 均以 E 为根。原始信号、人体轨迹、许可几何与 Windows 仅存本机。工具正常退出、任务完成、预期拒绝分别计数。Python 3.12.10，主积分 10 ms，输入 25 ms，单位 m、rad。姿势和配置以文件列为准。

|实验|观察及分母|复核位置|
|---|---|---|
|B0 旧样例|31aeefa0 的 11 对完成 11/22。2bba391b 新增主动续行，完成 13/24，原 22 条判分和事件一致。含故意断流、停止、错侧等，不推算正常完成率|Review/results.csv、Resume/results.csv、Test-f8665c4e/audit|
|B1 通道|右手 seed 17，220 帧，650–1350 ms 分别加 0.15。桌面旧版仅五个近端通道改变模型，旋转无效、平移有效。逐关节路径 20 通道加腕转和平移分别 22/22 改变指尖，R 19、T 17 改变代理接触。左右三姿势、26 类扰动各正反共 312 行|B0/original_probe.csv、B1/channel_map.csv、sensitivity.html、unobservable.md、B1_experiment/probe.csv|
|B2 原例|固定导向干涉 568/738，随动 22/738。标称 0/180，混合偏移 109/180，另倾斜 10/180。静态 2106 例，核心 460、扩展 598 条，重叠 198，合并 860。144 条路径 8600 帧|B0/summary.json、B2b/static.csv、dynamic.csv、paths.csv、effects.csv|
|B2 分因|平均绝对净空差为倾角 5.514 mm、交互 1.050 mm、横移 0.834 mm。右 L 连杆 open，0 mm 与 −0.04 rad，约 −4.814 mm。单纯调高配准后仍不能全部清除。背板 −8 mm、导向 20 mm 仍 6/10692 干涉，L 腱索第 21 帧、13/13 约 −0.229 mm|B2design/summary.csv、B2plate/variants.csv|
|B2 后续|背板与高度取 −6/18、−6.5/19、−7/20 mm，各 10692 帧无四类干涉，最小间隙 0.009、0.379、0.752 mm。仅建议优先实测最后一组，最大绑距 21.949 mm，实际限值未知|B2compact/summary.csv 及 54 份 SCAD，B_MECHANICAL.md|
|B3 原失稳|同输入对不同策略，need 在 2530 ms 滑移 4.189 mm 越过 4 mm，weak 在 4370 ms 提前释放。两处终止时掩码均为 31，未发现先失去的单指。bounded 完成。记录从异常前 500 ms 至终止，不生成异常后观测。单路强度 1 不与配对 0.55 混算|Review/need、weak、bounded 下 R.json，B4b/original_windows.csv|
|B4 握距与计时|原 315 中正常组 9/45，另设握距 315 中正常组 45/45。改了输入。新主组 3 物体 × 3 强度 × 10 扰动，none 60、fixed 78、need 30、need_slew 70、passive 90、need_time 90、持物退让 90，各分母 90。示教不算自主|Review/matrix.csv、Review/challenges/opposed.csv、B4b/trials.csv|
|B4 配对|计时对限速主组新增完成 20、退化 0，共同 70 条慢 6.857 ms。左手软物位置与速度留出新增 10、退化 0，共同 20 条慢 4 ms。S 只影响指尖估算。弱输入计时用时更多，0.55 无助力已完成，保留旧默认。5/10/20 ms 计时首次触发 50/50/60 ms|B4b/groups.csv、paired.csv、timestep.csv|
|B5 记录覆盖|60 条历史结果一致。短任务未校准 5/5、校准 4/5。长取放及开锁原各 0/5 不变。每条 414 拍需覆盖到 6280 ms，原始 5000 ms，最后特征 4950.195 ms，差 1329.805 ms。合格数 0，条件完成率无法估计|B5b/coverage.csv、qualified.csv、summary.json。授权数据未入库|
|B5 断流|14 条完整及截断合成对照。恰少一拍仍可能在新鲜期内完成但不算覆盖充分。motor/1 合成 12 路，停前 2 次撤手，最终 STOP 后 0 命令、0 记分。区分解码、授权、执行和物体，不推断脑电准确率|B5b/synthetic.csv、B5input/stages.csv|
|B6 掌系|13 姿势 × 3 旧算法。优化五项 15.429 mm 含拇指零项，四项 19.286 mm。最差 opposition 小指 53.760 mm。单独拇指位移 99.799 mm 时其余掌系不动。632 次拟合五项候选逐指中位 17.174 降至 8.821 mm，最大仍 71.698 mm。含非收敛工况，掌系来自逐指中立标定|B6/fits.csv、per_digit.csv、thumb_only.csv。没有绝对实测精度|
|B6 七轴|自由腕 5/5，原联臂起点 3/5、全程 1/5。索引 1 至 4 首次越界帧 0、364、18、0，超界 34.49、51.39、5.49、52.89 mm。先拒绝这些路径，0 次逆解。改变进给至 0° 另组 5/5|BPlay1/arm 下 arm-matched.csv 与 alternate-matched.csv，B6-arm.csv|
|B6 求解|直接把阶跃目标当每拍位姿，所有界内路径在第 18 帧触发速度限制。改核原生记录的腕轨迹，单种子、四起点、连续选择均完成原可达 1 条和 0° 5 条，各 677 帧。原可达路径最小 5.900/5.834/5.834 mm，最大跳变 0.0596/0.0568/0.0568 rad。仅校核限位、速度和模型扫掠，未另验加速度或得分|B6plans、B6tracked 下 paths.csv 及 frames.csv。与 Unity 任务结果分开|
|B6 落点和选杯|保留 73 mm 回位偏差 13.986 mm 与第五掌垫冲突。90、100、120、150 mm 为另外输入。双杯保护错助 12 降至 0，完成仍 36/144|BEdit2/results.xml、BPlay1/results.xml、Selection/guard.csv|
|B7 保护|旧 36 条停后无命令或误成功，含两次持物掉电掉落。新 1 条正常、10 单故障、45 双故障。故障均闭锁，停后 0 请求、0 计分。注入 100 ms，单项丢包 350 ms 超时|Review/challenges/protection.csv、B7events/faults.csv|
|B7 联动|150 对固定桌杯和座位夹具。强度 0.35 无助完成 1/150、计时 121/150。撤销、失焦及过期两种模式各一，6/6 在 2250 ms 停止。躯干缺测。不同来源的 epoch 和抓次显式映射|B7seat/reach.csv、parking.csv、240-True.json、600-True.json。未连接车辆和实际游戏|
|B7 独立积分|用 4e26fee6 桌面包的 R6 程序集生成 19 个情景 6840 步。MuJoCo 3.17.0 峰差 4.44e−16 rad、3.72e−13 mm、1.33e−15 J。杯子使用同一指垫掩码和持有输入，台面支撑 15/550 步不同，首差 0 ms，最大 0.981 mm。独立持有未验证|B7source/assembly.sha256、B7mj/summary.json、contact.csv。原 PyBullet BFinal/corners 132 行对照另存|

### 三组补充研究

1. 保留 economy 的失败，弱输入 40 条全提前松开，最早主组 4180 ms、留出 4190 ms。第二组只根据无辅助上拍位移判断，按 observed/paired.csv 核对。计时与观察策略在主组均 90/90，留出均 28/30，边界均 50/50。无新增失撑、反向或阻碍松手。主组总辅助从 146680 降至 97550 ms，留出 48460 降至 32330 ms，边界 91750 降至 62920 ms。held-soft-1.0-4213 和 4216 均在 2550 ms 超 4 mm，峰值 4.069 和 4.052 mm，失败输入和两策略逐帧结果保存在 observed 同名 JSON。此处是五指聚合代理，Unity 的独立 20 关节实现需单独验收。
2. mount/mount_groups.csv 中主组与留出各 144 条。出现禁止干涉的路径从 122 和 49 降至 0。留出 46800 指帧的假触 763 降至 208，漏触 542 降至 385。配准和背板同时变化，不单独归因给背高。实际受力未知。
3. palm/palm.csv 的单位置两动作均无阳性，不能比较。grid/palm.csv 后续 25 个固定位置每动作每策略 2625 指帧。原优化、五项 16 次和 64 次上限的总误判，柱握 181/117/104，捏合 53/38/37。64 次上限时本组未见求解失败。旧优化器未返回状态，不能证明收敛性优于旧算法。每帧同一手姿只求一次。原失败不覆盖。

### R 搬运节奏的独立对照

按 dfe6930f 预登记，60247428 在 Test-60247428/Timing 执行 540 对，即 1080 个合成试次。新轨迹只把水平 96 mm 的平滑搬运时间从 650 ms 延长到 925 ms，抓、放和结束时刻不变。比较时分开输入摘要，保持原判据与默认策略。两个左手软物反例原 2550 ms 五指掩码都为 31，观察策略整段没有施加辅助。换节奏后峰值滑移分别为 2.569、2.571 mm，4200 ms 释放，5110 ms 完成。原失撑的同一输入并未改变。

|条件|无助力，原 → 另设|计时，原 → 另设|观察，原 → 另设|
|---|---|---|---|
|软物已见|18/30 → 20/30|28/30 → 30/30|28/30 → 30/30|
|软物独立种子|39/60 → 40/60|59/60 → 60/60|59/60 → 60/60|
|右手三物体|60/90 → 60/90|90/90 → 90/90|90/90 → 90/90|

两组软物原失撑各 2、1 条，三种策略均降到零。无助力弱输入提前释放仍有 10、20、30 条。没有成转败、新增反向或阻碍打开。共同完成子集的撤离时刻均未变。观察策略各组总辅助时间分别增加 1810、3830、5910 ms，含新增完成试次，不据此替换旧策略。可重放的失败输入与逐帧序列在 Timing 同名 JSON，配对和窗口见 paired.csv、windows.csv。窗口截至实际终止。该试验变更合成运动节奏，未改 Unity 或助力算法。

### 新增值接口

f0769859 以 C 317aa999 和 D 9f674c38 的值字段单独构造 A/C/D 夹具，未改变其他工作树。Test-f0769859/station/station.csv 正常 1/1，13 个异常都在 180 ms 锁止，锁止后 0 新建议、0 计分。采用 D 的早餐任务、601 杯、字符串抓次与 C 的 table 阶段。它与 B7seat 不同，后者是原仿真布局。未完成场景间实时数据联接。

### 批次与回归

Test-60247428/dual.log 最新 89 过 0 败 0 跳，预检 1632 路径。Test-f0769859/dual.log 为 87 过 0 败 0 跳，预检 1632 路径。Test-f8665c4e/dual.log 为 85 过 0 败。preflight.log 收录 1629 个路径，verify.log 对 36 处证据核对。BRebuilt/batches.csv 的 19 批均正常退出。与首跑对照只有 B6 拟合耗时变化。Recheck-15cd7159 五组附加试验复算，除耗时均一致。B-Review.html 在 1280 与 390 宽各 9/9。12 月 28 日 UCI 七类严格对齐仍未关闭。旧的 55d2d21d 全量被更新中断，无 XML。

4e26fee6 首轮 EditMode 定向 25/25，全量 1157 过、0 败、6 跳。此前 790bd024 PlayMode 的指定四组 20/20，扩展合计 23 过、1 败、0 跳。双手钢琴预期 2 个触点仅得 1。两项优先回归 AssessmentPourManual、DeskExchangeCylinderFromLeft 在此定向批次通过。首次冒烟因截图文件夹已存在退出 2，BSmoke2 在新路径 31 场景零错误。早期空状态文件缺失的批次不宣称完成严格状态审计。

E/BFullPlay 首版全量 411 过、10 败、9 跳，旧 32 恢复 24、仍败 8。新增 A1_Lid 在 10718 步第 42 次重握中止，2.54879/3 圈，DeskExchangeBoxFromRight 在 PhysicalGraspLabScenePlayModeTests.cs 第 953 行读到 0 次而要求 1 次。五杯 5/5，九项 DeskExchange 为 8/9，左圆柱恢复而右盒退化。见 B-ledger/old32.csv、focus.csv、remaining.csv。

a1d56b28 复核版证据在 E/Release-a1d56b28。BEdit2 定向 31/31，BPlay2 指定 20/20，扩展 25 过、1 败、0 跳。仍败双手钢琴，原两优先及新两项均定向通过。开盖 12728 步、升高 46.2 mm，保留与前次不一致的记录。BFullEdit 1163 过、0 败、6 跳，BSmoke 31 场景 0 错。使用此包的程序集与定向臂日志再次运行 19 批，paired-recheck.csv 比较 46 张表 109702 行，仅拟合耗时差异。BRebuilt/revision.json 对应 db3014ed。

### 全量复核与首个可见异常

以下 V 为 E/Release-a1d56b28。V/BFullPlay/results.xml 完整 430 项，413 过、8 败、9 跳，退出 2。对比 9b0f8f51 的 allPlay2.xml，原 385 项通过均保持，旧 32 败恢复 24、仍败 8、未覆盖 0，新增失败 0，另加 4 项通过。原 9 跳全保留。与更早的 play1.xml 比，左圆柱仍是新增失败。相对首版 4e26fee6，开盖、右盒和 FingerTransfer_RebasesOnceAndKeepsOneBinding 恢复，左圆柱从过变败。两次全量仅看各自 XML。重复通过不证明消除了波动。

- 五杯按 12 月 28 日 basecups.xml 的五个全名匹配，为 5/5。附件没有列出七个交接全名。按 REGRESSION.csv 里 DeskExchange 原断言期望 1 次交接实际 0 次，匹配球左右、盒左右、提前开盒、低食指接近和食指近限位共七项，7/7 均通过。另加右圆柱通过、左圆柱失败，全九项 8/9，与上次全量相同。见 V/Diagnosis/transfer-count.csv、V/Ledger/focus.csv。旧 exchange1.xml 的九项曾全过。
- 优先项 AssessmentPourManual 定向与全量都过。DeskExchangeCylinderFromLeft 在 V/BPlay2 通过，V/BFullPlay 和 V/BExchange 均失败。三组释放第 0 步高度 237.383、237.767、237.486 mm，第 10 步 195.650、194.069、195.612 mm。全量第 9 步尚未穿掌，第 10 步跌破限值。BExchange 没有记录到穿入，120 步后仍未放稳，y = −1.7656 m。见 V/Diagnosis/release407.csv，需分别检查释放前状态、手掌接触及撤腕时机。
- 首版另两项 A1_Lid、DeskExchangeBoxFromRight 在复核版的定向和全量均过，右盒 BExchange 再过。未改 A 的抓取、持有和得分逻辑。尚不能将波动归因于 B 变更。

下表均用 V/BFullPlay/results.xml 的原条件。用 B_REPRODUCE 中独立副本的 PlayMode 过滤同一完整名称重放。V/Diagnosis/first-failures.csv 含 UTC 起始时间、全名、断言、源码行与单独复测。下列时间是首个可核对的观测或断言，缺少逐步观测时不推断故障起点。HOI 目录位于 V/BFullPlay/archived/evidence/HOI。

|用例|首个可核对的观测与复核位置|
|---|---|
|IndependentLoadPosePauseLandingAndReturn|73 mm，开手 46 步、回零 70 步后腕偏差 13.98626 mm，限值 0.15 mm。CarrySceneTests.cs 第 78 行。WrapLandingMap 只断言位置有限，日志 73 mm 仍失败，90、100、120、150 mm 各自成功。保留第五掌垫冲突。|
|WrapEvidence|载入后 lab.Detailed 为假，尚未进入 12 组扫描。HandSyncPlay.cs 第 388 行。本机获准网格补测另列。|
|TwoHandsPlayConcurrentPianoChordFromSpatialContacts|四次双指接近后再等八帧，第 1693 行预期 2 个起音，实际 1 个。定向亦败。缺两指逐帧接触证据。|
|CarryByTwoHandles|input-CarryTray-041501/events.ndjson 在步 452 报 154 mm 失撑，双侧 mask 仍为 3。步 453 右侧变 0。见 V/Diagnosis/tray610.csv，需要对齐任务与接触采样顺序。|
|ContinuousDieRoll|input-Die-041521 在持有步 224 首报皮肤相交或缺快照，步 1564 仍 Holding，翻转 63.49°，稳定 0 步。|
|ContinuousPenWalk|input-Pen-041555 步 288 开始持有，299 首报皮肤相交或缺快照。1742 步仍 Holding，位移 43.49 mm，稳定 0 步。该拒绝码不能区分相交和缺快照。|
|CapturePourControlReplay|replay-042325-pour-041549/timeline.csv，视频帧 333、物理步 1393 首次持壶。521 帧接收量均为 0，步 2140 终止，未暂停、未计分。该回放与手动倒奶不同。|
|DeskExchangeCylinderFromLeft|407 左交接，释放步 10 最小 −0.940464 mm，限值 −0.5 mm。PhysicalGraspLabScenePlayModeTests.cs 第 1007 行。另次第 1010 行未放稳。|

### 环境补测与剩余依赖

仅核对完整名称与参数匹配的记录。V/Ledger/sources.csv 保留各批 XML 摘要，V/Ledger/old32.csv 是上一版失败的逐条变化，V/Ledger/remaining.csv 同时列全量例外和定向结果。V/Ledger/edit_exceptions.csv 保留编辑器跳过原因。V/BWindows 及各批的三棵源码树与运行时版本一致，测试副本已恢复为干净状态。

|批次|补测结果|边界|
|---|---|---|
|BR2|MatchedVirtualBench 1/1|EditMode 原 6 跳补到 1 项。另 4 项需要同一时钟下的获准双侧 PICO 记录，1 项需要长接触轨迹。|
|BSurvey|SurveyReachablePads 1/1|本机校核。|
|BSignals|R2ClipInterop、PackageFailureIsAtomicAndRetryable、SdkElena、HeldOutRunsUsePredictionFilesAlone 共 4/4|仅使用已生成的输入、历史预测与保留的文件，不证明新信号准确率。|
|BCyl0、BCyl1、BCyl2、BCyl3|每批原脚本各 1/1。原手指输入 4/4、固定输入 6/6、练习 6/6、独立矩阵 30/30 放置。共 46 条不同试次记录，抬起 46、放置 46、中断 0、逆解拒绝 0。|见 V/Ledger/cylinder-summary.csv 和各批 matrix/matrix.csv。单手 40、60、80 mm 分层，首批只用 40、60 mm。不能代替 407 的左右交接。|
|BWrap|本机授权细网格下 WrapEvidence 1/1|这是全量失败的环境对照，主批没有网格，发布包也不附带。|
|BExchange|右盒通过，左圆柱未落稳|保持左圆柱失败。|

PlayMode 全量跳过的 9 项均已在独立条件下通过。全量仍有 8 败、9 跳。EditMode 原 6 项跳过里 5 项缺获准记录。不能从这些复测给合并后的工程、用户手测或头显签收。

## 4　人工体验

见 [B_MANUAL.md](B_MANUAL.md)，必须使用对应源码的包。操作和个人记录留本机，未代替用户完成手测。

## 5　未解决的问题

- 软件可继续验证的部分包括原生手指接触、极端 opposition 和跨引擎台面初始条件。已复算 4213 和 4216 的逐步支撑及滑移。后续应以独立接触读数检验节奏对照。只有 A 能接入实际抓放、原生输入与统一计分。A 需对照未过的共享测试。C 和 D 需提供同一布局与会话映射的实际事件，不能以夹具代替。
- 缺资料的部分包括覆盖至释放的授权记录、原始训练环境与逐窗预测、厂商能力和授权细网格、独立观测及材料参数。最小复核分别是一个完整连续输入、同主体同窗口预测、只读协议与反馈字段确认。没有合格输入不估算完成率。
- 设备相关仅列待验证项。真实惯量、压力、回差、断能支撑、佩戴舒适性和头显表现均需合适的设备与授权。未启动实体控制，未进行人体试验，不作临床或实物放行。
