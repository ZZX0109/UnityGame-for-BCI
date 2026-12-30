# B 双轨验收记录 · 2026-12-29

**状态**　B0–B7 已提供实现、对照和离线证据。B8 已完成冻结构建、全量回归、定向复查和分项交接。**托盘和翻骰在独立复测中失败，仍需复核。** 5 项 EditMode 待获准输入。人工体验与硬件验收未执行。本记录只针对 B 分支，不涉及其他工作树的签收。

[Windows 启动](Windows-0e32622a/Neuralife.exe) · [操作卡](B-Manual.md) · [复算与回退](Delivery/B-Reproduce.md) · [原 8 项](ClockReview/eight.csv) · [旧 32 项](Ledger/old32.csv) · [指定 20 项](ClockReview/required.csv) · [第八小时检查](hour8.md)

## 入口与版本

打开 Neuralife.exe → 外骨骼与遥操作 → EX02 机构适配，选专项，载入 `right-L-link-open-+0--0.04`。转动腕部或逐指弯曲，观察机构与人体。EX03 手动仿真后到 EX06 载入并重算，对比无助力和按需。EX04 右手 RH5 和 EX05 七轴独立。仿真中只用桌面控制。详细手测留给本人。

- Unity 2022.3.62f3c1。工程 Dual，分支 [feature/exo-okr-offline](https://github.com/ZZX0109/UnityGame-for-BCI/tree/feature/exo-okr-offline)。GitHub 先快进 40 项至 edfc11696b4022185220b89b3fcb1033dd812a86，再快进 29 项至 [deadee288a16e9e9239496283f6b6d20144ae70f](https://github.com/ZZX0109/UnityGame-for-BCI/commit/deadee288a16e9e9239496283f6b6d20144ae70f)。同步后工作区干净，本地与跟踪分支各自独有提交为 0。[远端记录](gh2-after.txt)。
- [冻结源码](https://github.com/ZZX0109/UnityGame-for-BCI/commit/0e32622ae279fec3f7d349266098918447cbbc93) 在独立副本 DualWin 构建并复测。deadee28 仅更新 CURRENT.md 和 HOURLY_PROGRESS.md。资产、依赖、工程设置和 Tools 无差异。各批次均存 trees.txt、command.txt 和日志。以 [BWindows/trees.txt](BWindows/trees.txt) 和 [文件摘要](Delivery/manifest.csv) 为准。
- [既有实现与前版反例](../Dual/Docs/Integration/ExoOKR/B_ACCEPTANCE.md) · [70 项需求](../Dual/Docs/Integration/ExoOKR/OKR.csv) · [参考资源](../Dual/Docs/Integration/ExoOKR/REFERENCES.md) · [装配资料](../Dual/Docs/Integration/ExoOKR/B_MECHANICAL.md) · [前版复核页](../DualEvidence-1229-0834/Recheck-15cd7159/B-Review.html)。70 项已建立对应关系，不能按 70 项通过计算。

## 验收批次

|条件|通过|失败|跳过|证据和判读|
|---|---:|---:|---:|---|
|上一轮全量 PlayMode，a1d56b28|413|8|9|[原 XML](../DualEvidence-1229-0834/Release-a1d56b28/BFullPlay/results.xml)，[首次异常](../DualEvidence-1229-0834/Release-a1d56b28/Diagnosis/first-failures.csv)|
|本轮全量 PlayMode|425|0|9|[434 项](BFullPlay/results.xml)，较上轮新增 4 项，无删除。5 杯和 9 交接通过，含此前异常的 7 项。与上轮相比无原通过项在全量退化|
|本轮定向 PlayMode|33|2|0|[35 项](BPlay2/results.xml)，DualDeskTests、ArmSceneTests、NativeTransferTests、WrapLandingMap 共 20 项全过，扩展 15 项过 13|
|全量 EditMode|1171|0|6|[1177 项](BFullEdit/results.xml)，另测 [BR2](BR2/results.xml) 1 项通过。其余见[未覆盖清单](Ledger/edit_exceptions.csv)|
|定向 EditMode|51|0|0|[BEdit2](BEdit2/results.xml)，含 DualTests、BPracticeTests 和接触几何|
|离线 Python|92|0|0|[单元日志](Test-0e32622a/dual.log)，[预检 1637 个路径](Test-0e32622a/preflight.log)，[540 组搬运变体](Test-0e32622a/transport.log)|
|Windows|31|0|—|[启动日志](BSmoke/smoke.log)，只检查场景启动。未据此判定人工操作通过|

全量跳过的 9 项 PlayMode 均在同源码的独立批次通过。[BSurvey](BSurvey/results.xml) 1 项，[BSignals](BSignals/results.xml) 4 项，圆柱 4 项。后者的实际放置为 4/4、6/6、6/6、30/30，共 [46/46，0 中断](Ledger/cylinders.csv)。[原跳过原因](Ledger/remaining.csv) 和 [XML 摘要](Ledger/sources.csv) 分列。自动启动检查另存 44 张 PNG 和 6 份 JSON。

## 原 8 项逐项判读

全量按完整测试名回查，12 月 28 日的 32 项失败中 29 项沿用原测试流程在全量通过，3 项改变条件后通过。独立结果另外列出。对比见[完整台账](Ledger/play.csv)和[杯与交接](Ledger/focus.csv)。保留[实验中间结果](research.csv)，包括未采用的额外棱角平移。

|项目|上轮首个可见异常|本轮全量与定向|复核方式|
|---|---|---|---|
|双手钢琴|双指接近并等 8 帧，仅一个起音|都过|沿用 A 的按键回程与空间接触，双手和弦应有两个起音|
|左手圆柱交接|释放后第 10 步 −0.940464 mm，限值 −0.5 mm|都过|测 DeskExchangeCylinderFromLeft，核对 Release 407。全量左右最小距离均 0.00 mm|
|连续移笔|第 299 步出现皮肤相交或快照缺失，最终稳定 0 步|都过|ContinuousPenWalk，区分整手位移、支持指变化与相对握点位移。全量相对位移约 64.56 mm，稳定 8 步|
|端托盘|任务步 452 失撑|全量过，定向失败|CarryByTwoHandles，左、右窄握，右手取消意图 8 步再恢复 12 步，双腕同步抬高前送。定向步 398 首次失撑，距目标 177 mm，步 399 右侧掩码归零。末步 608 距目标 76 mm|
|翻骰|持有后步 224 首拒绝，步 1564 仍在持有|全量过，定向失败|ContinuousDieRoll，右手三指握后抬高，以原按键输入滚动并换指。全量 90.35°、顶面 3、稳定 8 步。定向步 627 近 45° 遭拒，步 654 实际碰撞或快照检查未通过，最终未达标。早期拒绝在成功组也出现|
|73 mm 回零|张开后 70 步误差 13.986 mm，限值 0.15 mm|两批改用自由腕后过|同落点做固定、自由、再固定。原固定腕仍约 13.986 mm，自由腕在落稳开手后转 −24°，误差约 0.000011 mm。七轴限制保持不变|
|WrapEvidence|lab.Detailed 首次断言失败|两批启用获准编辑器网格后过|校验并只读加载外部 G2Geometry.bytes，未入 Assets，也未打入 Windows。缺网格的环境不计作通过|
|倒奶回放|旧输入步 2140 仍未暂停或得分|两批改用成对合成指令后过，旧输入拒绝计分的反例也过|旧 2079 行没有双手意图重叠，原记录洒出约 184.8 mL，超过 30 mL。新录制 1724 行，入杯 290.4 mL，回放约 286 mL，相差约 4.4 mL，洒出 0，双手 1.3 s。分别核对 CapturePourControlReplay 和 CaptureUnsupportedPourMustNotScore|

[原输入摘要](legacy.json) · [新输入摘要](BFullPlay/formal.json) · [三项条件](comparison_basis.json) · [逐步对照](ClockReview/timing.csv) · [托盘定向](ClockReview/BPlay2-CarryTray.csv) · [翻骰定向](ClockReview/BPlay2-Die.csv)。倒奶录制和回放的液量有差异，不能声称逐帧一致。以上时间步均以各自的记录器为准。

## 后续独立研究与修复候选

上述全量和定向是 GitHub 版的结果。复查发现，翻骰前 300 步手指目标相同，但第 163 步右手拇指采样位置已经分歧。手腕和手指在物理步发布后，渲染更新仍可再次推进关节命令。托盘的两次右手闭合则相差 6 个物理步。保留当前主线和各轮失败记录。

|复查|操作与结果|
|---|---|
|[Clock1、2](ClockReview/pair1.csv)|仅在独立工程将手部指令限定到物理步。两次端托盘均到位。翻骰两次停在 79.61°，移笔两次没有满足握带要求。该尝试未采用|
|[Clock3](Clock3/results.xml)|手指滚动增量 10、11、13 毫弧度成功，12 失败。移笔每次 470 微米成功，380、430、530 失败。实验 4 过 4 败，参数敏感。调整的量是手指目标，物体位移、接触与得分仍由场景决定|
|[Clock4](Clock4/results.xml) 与 [Clock5](Clock5/results.xml)|[供 A 核对的三文件补丁](ClockReview/private-desk.patch) 只在平托盘和掌内训练独立的输入路由上启用单次更新。随接触点上移将滚动增量由 9 过渡至 10 毫弧度，驱动移笔的指尖步幅为 470 微米。未改测试与计分。两次独立启动分别 13/13 和 3/3，托盘完成，翻骰 90.31°，移笔约 64.48 mm，均稳定 8 步。[逐项结果](ClockReview/pair2.csv)|

此补丁只在验证副本中运行。补丁的行为范围涉及 A 维护的输入路由。单独构建与后续复核记录见[补丁验证](Desk/Review.md)。GitHub 与本页顶部的原始包保持冻结版本。

## R、T、P 与待接入项

|模块|现有证据|保留限制|
|---|---|---|
|B1 逐关节|20 个手指通道与腕旋转、平移共 22 个扰动都能改变指尖。左右三姿势共 312 行|R 19 个、T 17 个改变代理接触，未把几何变化算作真实反馈|
|B2 外骨骼|左右手装配、绑点、连杆与腱索、SCAD，三组推荐装配各 10692 帧无检测到的干涉|保留原始冲突。材料、实际舒适度、制造公差待测|
|B3 输入接触|可录入、重算、逐帧定位首差和主动松手。原按需滑移 4.189 mm、弱输入提前释放已重现|B 的解析接触和 A 的抓取授权分开|
|B4 助力|无助、固定、按需、计时等同输入配对。新组计时 90/90、无助 60/90，另保留原握距及其反例|研究对照不代表临床效果。未据此切换默认策略|
|B5 信号|复算 60 条历史结果，另测合成断流、缺帧和时序|历史长任务缺到达释放阶段的记录，保留原 0/5，不补造输入|
|B6 遥操作|RH5 掌系对照和七轴可达性，新增固定腕、自由腕同落点验证|原联臂全程可达 1/5，改变进给方向的 5/5 另列|
|B7 故障与机构|36 个旧保护样例，新增 1 正常、10 单故障、45 双故障。独立求解器、虚拟手套、座位与停车夹具、可编辑装配资料和研究对照|实体惯量、压力、断能表现与厂商反馈接口待外部资料或设备|

- **能继续做的软件工作**　托盘和翻骰需在 A 的共享抓取链中复核，保留原有接触、持有、得分和故障限制。B 的解析代理、只读索引、停车夹具和故障副本尚需与 A/C/D 的现场记录接口联调。最小对接是同会话核对时间域、代次、抓次映射与主动释放，在失效的同一步禁止计分。
- **缺少的授权数据**　4 项 DailyTaskTests 缺配对 PICO 记录，1 项 HandContactReplayTests 缺真实手轨迹。取得输入后先核验版本与手侧，独立复算这 5 项。未用合成数据冒充。
- **设备、资料及人工**　真实手套与机构参数、压力、断能行为、七轴真机、头显及佩戴体验均未验收。保留原有失败与反例，不推断临床效果。

[差异文件](Delivery/review-A-latest.csv) · [逐提交历史](Delivery/history.txt) · [本机增量交接包](Delivery/Neuralife-B-Handoff-0e32622a.zip)。交接供逐项核对。没有写入 A、C、D、main。