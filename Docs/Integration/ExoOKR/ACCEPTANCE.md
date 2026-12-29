# 双轨离线验收记录

> 本页保留旧版条件与结果。12 月 29 日 B 专项见[操作卡](B_MANUAL.md)、[验收](B_ACCEPTANCE.md)、[复现与回退](B_REPRODUCE.md)和[装配接口](B_MECHANICAL.md)。

[入口](ENTRY.md) · [命令与依赖](REPRODUCE.md) · [模型与选型](DESIGN.md) · [分工](ROLES.csv) · [70 项追踪](OKR.csv) · [参考及许可](REFERENCES.md)

本表中相对证据路径在工程同级 DualEvidence-1228-1426。旧 play1.xml 在 D:/NeuralifeQA/UnifiedEvidence-1228。所有结果来自软件，包含成功、未完成、受保护停止和证据不足。一个用例在不同批次可有不同结果，不能跨批累加。源码号为 Git 短 SHA。Windows、EditMode 和末次 PlayMode 在隔离副本 9b0f8f51 执行，主开发树在 805db4e3 纳入相同的构建源码。后续 352801c1 为配套离线程序。构建路径、Unity 锁定版本和实际 Git 状态见 [交接](CURRENT.md)。

## S　公共层

|用例|实现、命令与版本|实测结果和证据|
|---|---|---|
|S01|dd37fb1d 对照 352801c1，Tools/R6/check.py --unified --preflight|1488 → 1566 路径、清单与 GUID 通过。github.txt、upstream-hour2.txt、preflight-final.log。专属分支读回见 publish1-verified.txt|
|S02–03|352801c1，Tools.DualTrack --all 及 review|左右三尺寸、20 通道重排、关节限位、坐标标定及装配。Review/wearable 与 envelope 各 18 个可编辑 SCAD。108 组可放大比对，1476 个标称帧与原计算相符。初始扫描 78 个手姿中 18 个捏合被拒。放行仍需尺寸和净空实测|
|S04–05|352801c1，unittest discover 与 history，另见 R07、T06|停止抢占、拒判、错侧、过期标定和禁止来源覆盖在 dual13.log。SDK04 的 R09、R10 原回放 fbc29737 见 history-pair/sdk-pairs.csv。各 18 次决策，受理 14、9，267000、284200 ms 停止。静息 239.0、258.2 秒均无新增指令，每分钟 0。固定腕，4 个模式试次都未完成任务|
|S06|4e1ec846、c539c4c5、20fbe601、805db4e3。BCIMotorLab/run_csharp.py、R4Interaction/check.py 和 Unity 原断言|复握旧释放由 72/128 到 0/128，141 项检查通过。R4 分物体和丢步处理通过 1039449 个断言。motor-fixed.log、interaction-fixed.log。左右杯及取消从 0/5 到 5/5，扩展 18/18，basecups.xml、cupsClean.xml。交接分离单帧不再抹掉已核对的接手支撑，仍须接手方连续三拍，exchange1.xml 11/11、lastPlay.xml 8/8|
|S07–08|68c4a4cb 手动路径、64ec0ade 定向验证及 352801c1 --unity、--repeat、audit|EX01 每侧回放 220 帧。右侧双路 2/2，左侧 R 1/1，左侧 T 拒绝。manualEdit1.xml 4/4、manualPlay1.xml 1/1、ex01-*.log。手动适配器的程序回放 12/12。真实点击和体验未运行。五类物体和异常分层见 P02|

### 共同手物问题

- 44d67c64 使补偿试次保留桌面碰撞。mesh1 中 SphereTranslation 共 882 步，409 步绑定，SlipDropRecovery 992 步，100 步绑定。两者忽略桌面均为 0，后者最小间隙约 1 mm。仍有五项掌内试验失败，meshDesk1.xml 22 过 5 败，meshDesk2.xml 0 过 5 败。绕 X、盒旋转、换指、转握和模式切换仍有零持有，球旋转还有三点支撑失败，未用轨迹替代持有。
- 94 mm 正式杯与旧 50 mm 条件分列。后者只在 7f8c39fa 的隔离诊断副本运行，legacyCup1.xml 4/4、legacyCup2.xml 5/7，仍有倾倒第 1 步失持和影片 0 ml。legacyProps.xml 2/4，插帽、就位通过，释放偏差 49 mm 和托盘失败。相应补丁归档，未移入默认版。双手倒奶、切土豆、拧盖、盖帽与端盘的脚本预设、手动执行和单右手能力分别记录。单末端无法独自完成双手任务。
- 原生 131008、131013、131039 分别开和关各一轮，共 6/6。131039 指垫滑移 0.925 → 0.745 mm，同时总滑移 1.401 → 1.425 mm、落点误差 2.394 → 5.253 mm。新增方块及圆柱各 0.14、0.24 kg，摩擦系数 0.18 全过 8/8，0.04 全部未完成。总 14/22，掉落 0，未改默认。73be0365 汇总 NativeAudit/rail-results.csv，包括首拒、支撑、释放、穿入。68c4a4cb 原圆柱矩阵 cyl30.xml 30/30。PyBullet 单列 corner311/pairs.csv 共 132 轮，极滑三指 132056 在 169/124 步、132134 在 204/190 步漂移，与原平台记录存在差别。

## R　康复助力

|用例|版本和试验|结果、证据和边界|
|---|---|---|
|R01–03|352801c1，--all、review。固定和随动导向，拇指独立、四指、腕托与绑点|Review/envelope/worst.csv 同一判据干涉 568/738 → 22/738。另一个初筛算法 wearable 为 570/738。三种新姿势组合的干涉次数为标称 0/180、偏移 109/180、倾斜 10/180。按机构细分，偏移时采集 57/60、连杆 52/60，倾斜时采集 10/60。16 mm 腱索在三组各 60 次均未见干涉。位置、指尖、夹点和快拆用参数模型估算，无生产批准|
|R04|352801c1，Review/rehab/shoulder.csv，原 coupled 门槛不变|2198 条。高位 9 组 Trim 8、Settle 8、Fast 9、Bounded 3。0.72 与 1.16 的终点误差依次 35.94、39.32、33.73、68.48 mm。82068、82070 只有 Trim、Fast 通过。91000–91299 各 300 轮，None、Fixed、Need、Bounded、Trim、Settle、Fast 完成 60、131、153、234、300、300、300。92317–19 后三策略均通过。未提升默认策略|
|R05|352801c1 独立手指与多轴 loops.csv 72 次，d9be25de，Tools.DualTrack.elbow|Elbow/comparison.csv 122 次，90 次常规、18 次反向与 14 次故障。14/14 锁止。首次采样重复即抑制新增助力，1000 ms 故障时，陈旧反馈在 1030 ms 达 60 ms 龄并锁止，断联监督在 1050 ms 触发。功按模型力矩和角增量分轴计算。桌面代理只有运动学，功为空|
|R06|M02、M03、M05 和 352801c1 compensation.json。另见下方外部检验|同 100 mm 目标，独立伸臂、50 mm 躯干平移组合、旋转组合三种向量残差为零。缺参考不生成完整代偿，也不从 ZRH300 外观推断压力|
|R07|00dca17a，python -B Tools/R6/recorded_pick.py "$ev/external-cc" ../Recheck.json|48 段授权肌电复算的 60 个结果与原档一致。recorded-retest.json。短 X05 6.20 s 无标定 5/5、标定 4/5。8.28 s 长取放及开锁在两种标定下均为 0/5，约缺 1.28 s。各静息组均未完成。未对缺段补零或拼接|

### 公开记录独立复算

- 3d32dc9a 用 e6217cdc 加入的 Tools.DualTrack.andy 复算。AndyReview/trials.csv 中 WE 和 NE1 第一块 12 人共 576 轮，575 个区间有效。7 号 WE 第 5 次 318.032 s 出现移动，原记录缺少状态 2，保留为 event_order。四起点、两目标直径分别要求三个完整重复。95/96 对可用。每人必须覆盖全部八个组合才进入总体中位数。11 人中从首次移动到首次进入目标的时间差 WE 减 NE1 为 +43.21 ms，A 组 5 人 +43.21 ms，B 组 6 人 +33.88 ms。右肩 x、y、z 坐标差依次 −32.75°、+12.21°、−16.49°。没有把指向阶段换算为抬升时间、躯干位移或力矩。Review/rehab/andy.csv 只是兼容性夹具。
- 92e2f0ce 与 e6217cdc 原 motion_height.py 保持训练和评估主体独立，训练 20384 与 55282 帧，各 24 个故障未使不可信控制启用。3d32dc9a 的 motion_audit 对 11 段 × 3 点数 × 3 算法做 99 个原档比对。帧数、最差帧、首次超过 80 mm 的帧和翻转次数差异为零，世界均值最大差 0.00389 mm 以内。三点在 5 人中改善 4 人，四点改善 3 人，六点不变。详见 MotionCompare/metrics.csv、MotionReal/new.json。下表为扩展模型，单元格为世界均值 / 根节点相对均值 / 最差值，单位 mm，括号内为最差帧。

|动作|三点|四点|六点|
|---|---|---|---|
|14_20|157.62 / 125.43 / 599.10 (3489)|87.81 / 87.80 / 228.72 (1256)|66.78 / 66.30 / 189.45 (1125)|
|15_01|87.57 / 80.18 / 169.36 (10)|76.00 / 76.00 / 158.32 (10)|75.46 / 72.02 / 116.75 (518)|
|17_02|120.39 / 99.00 / 224.68 (5080)|105.20 / 105.17 / 244.83 (5385)|78.04 / 77.62 / 191.82 (3350)|

- --real 独立用 13 个核验过的文件。GRAB、UCI 二分类和两段动作 72 个值符合留档。UCI 七分类严格相等失败，线性 macro F1 为 0.816989，留档 0.817223。稳定策略 0.800520，留档 0.800525。统一版、当前版及单线程复跑均有此问题，保留 real0.log、real1.log、real2.log、real-delta.json。需算法角色提供原训练环境和逐窗预测，先对齐标准化和拟合输出。未以容差覆盖原失败。

## T　遥操作

|用例|实现、版本|结果与证据|
|---|---|---|
|T01|352801c1，Review/teleop/capture.csv|左右三尺寸，追踪、角度、编码器、弯曲量合计 144 组。每指误差、缺失率与可观测自由度分开，人体助力输出 0|
|T02|同版 retarget.csv。13 主动和 5 个从动关节|13 姿势 × 3 方法。五指全样本的平均指尖误差，标量 87.34、命名通道 86.85、受限优化 15.43 mm。优化最差仍为 53.76 mm。另存方向、最近接触对、限位与切换差。未取得厂商精度判据|
|T03|armEdit0.xml 6/6、dualEdit0.xml 2/2，352801c1 离线 Wrist 与 Follower|相对位置与旋转、四元数符号、离合冻结、从反馈重新定中心。持续离合释放后任务仍可失败，Review/clutch/T.json 在 5490 ms 未放好|
|T04|f715e7d8 导入 64d84f03，45c0207b 搜索，4fcdfa55 独立核界|armPlay0.xml 20 过 1 败，armPlay1.xml 搜索测试 1/1。原自由腕 5/5、联臂起点 3/5、全程 1/5。192 组搜索未提高，未达 3/5。bound2.csv 复核 1099 帧，四条在 0、364、18、0 帧越界 34.49、51.39、5.49、52.89 mm。e296daf8 的 0° 另设进给全程 5/5，不转记原条件。M08 平面、R5 六轴、DEX 七轴各自计分|
|T05|9017ebf3，newTarget1.xml 18/18 定向组，68c4a4cb 圆柱矩阵|保留 73 mm 包覆落点回位误差 13.986 mm 和掌垫 −6 mm 问题。90、100、120、150 mm 另设落点回位通过。WrapEvidence 受详细几何影响，授权网格单测和代理结果分列，详细网格未分发|
|T06|0352683e，Tools.DualTrack.selection。Selection/selection.csv|576 轮，直接、有限、共享、带方向核对各完成 12、12、36、36，每种 144。错误辅助各 0、12、12、0。核对版在原组和留出组各拦下 6 次。保留默认。补充眼动见下|
|T07|352801c1，Review/stress/latency.csv|54 组含 0、25、100、250、500 ms，丢包 0、1、5、10% 和单项异常，28 锁止。无预测与有界估计分列。零注入无预测的输入受理 240 样本 P50/P95/最大为 2.5/5/5 ms，响应与显示各 120 样本为 0/0/20 和 0/0/0 ms。仅限 simulation_ms 时钟|

3d32dc9a 的 Tools.DualTrack.gaze 用 s1、s2 同一阶段 105416 帧。按排除表、暂停及后两帧、中立位和末帧过滤后 77906 帧可用于几何对照，双眼均有效 70296 帧，未经确认的指令为 0。400 个目标号中 390 有数据，4 个排除，6 个只含暂停或中立段。Seated/targets.csv 保存所有目标及原因。分别取每目标中位数再跨目标取中位数，虚拟臂和显示臂位置差 0.897、0.403 mm，最短角差 0.317°、0.184°，视线到目标夹角 5.58°、4.59°。这批对照不计为 RH5 跟随或真实设备精度。

## P　交付和复验

|用例|被测版本和入口|自动验收|
|---|---|---|
|P01|9b0f8f51，Windows-9b0f8f51/Neuralife.exe。UnifiedBuild.Windows 与 -neuralifeSmoke|winBuild3.log、smoke3.log。31 个场景、11 次原任务、含倒奶结算和 7 个新入口，运行错误 0。44 张相机截图、6 个新面板 JSON 回读，七轴沿用原场景。原生相机不包含所有 IMGUI。实际鼠标、屏幕体验与头显未测|
|P02|352801c1，Tools.DualTrack --all --pack、audit、review 与 --repeat|Review/results.json 共 11 对 22 试次，完成 11，主分母不剔除故障。22 条轨迹分别与 41a66882 相同。反序与清空评分文件后结果一致。原按需 2530 ms 失支撑，原弱输入 4370 ms 提前释放，限速按需完成。断流两路 2480 ms，错侧和 STOP 2250 ms 锁止。提前放开分别 2270、2280 ms。RepeatNeed 1/2 与 CompareBounded 2/2。相同输入另换策略不覆盖旧失败|
|P02 扩充|Review/matrix.csv、challenges/opposed.csv 和 ReviewAudit/strata.csv|每组 315 轮。原握距正常 9/45，空杯 R 左右和 T 右各 3/3。适配握距正常 45/45。两组干扰各 270 次均无误成功，合计 90 次证据不足。握距变体改变了参考控制输入，不作为同输入恢复数。七轴成绩取原生独立试验|
|P03|352801c1，dual13.log 48 过、0 败、0 跳。保护矩阵 Review/challenges/protection.csv|36 次空载与持物故障，停止后新命令 0，持物掉电仍有 2 次掉落。38d5a0f5 的 long/soak.csv 240 轮各 550 步，0 漏步、0 漂移，实耗 29.92 秒，累计模拟 1320 秒，末次跟踪峰值 3428776 字节。不推断设备寿命|
|P04|352801c1，compareui.log、assemblyui.log、ReviewAudit/audit.json|1280 和 390 像素各 11/11 组播放、暂停、导出及回读，三维装配选择与导出通过。R6Handoff/tests.json 121/121、0 跳，另 167 项 C#、92 种页面回放。R6Subset 33 项是其子集。独立原生逐例结果见下|

公共批次见 regression/。R5 十二模块及 M02、M08、M11 单跑通过，初次 cloud_check 在 .NET 10 兼容运行时报 paths mismatch，按 .NET 8 复跑 net8.log 21/21。BCI.log 806 过加 4 子项，EEG.log 282 过加 189 子项。hubtest.log 62 过，node.log、ui.log 通过。各批不可相加。R6 的 not_run 列表只描述该命令，编辑器、真实文件和 PyBullet 的单独结果按本表判定。未执行原 R6 F07 实物布料全包及 Blender 新导出，本轮软物为桌面简化体，机构交付为 SCAD 和独立三维页面。

## 原生验收与回归界限

|批次|通过|失败|跳过|总数|原始证据|
|---|---:|---:|---:|---:|---|
|统一版 dd37fb1d 单轮 PlayMode|284|101|23|408|原 play1.xml|
|第一次 c4eade9f 全量 PlayMode|361|38|23|422|allPlay1.xml|
|第二次 9b0f8f51 全量 PlayMode|385|32|9|426|allPlay2.xml|
|9b0f8f51 全量 EditMode|1140|0|6|1146|edit3.xml|

- 与统一版单轮同名的 408 条中，282 条两次均过，71 条原失败转过，30 条仍失败，14 条跳过转过，9 条仍跳过，2 条通过转失败。新增 18 条全过。与第一轮相比，8 条失败转过、2 条通过转失败、14 条跳过转过，另增 4 条均过。历史跨次登记的 42 个失败里 14 个通过、28 个失败。历史 8 个跳过在补充条件下均通过。第二轮的 9 个跳过也均有独立通过记录。详见 Ledger/rollup.json、play-cases.csv 和 primary-exceptions.csv。
- 新增失败一为 AssessmentPourManual。抬升 22 步后，50 步搬运的第 1 步指令已受理，倾角 0.2°，距目标 295.9 mm，随后失去支撑。见 full2-generated/evidence/HOI/pour-082655/captures/01193-953398-05-lost-front.png。另一项 DeskExchangeCylinderFromLeft 已交接，407 圆柱松手后未落稳，最终 y = −2.6870 m。与同版 exchange1 相比，松手第 0 拍高度 237.344 → 237.414 mm，第 18 拍为 128.518 → 23.281 mm。未修改放置断言或将物体移回桌面。
- 同版固定筛选 primaryD.xml 1 过 2 败。倒奶通过，407 松手后仍未落稳，最终 y 为 −7.4729 m。手指姿态权限实测偏差 0.22381，原断言要求小于 0.05。单测曾通过，全量仍失败。四轮松手原始 0–18 拍列在 Ledger/release-407.csv。统一版 dd37fb1d 同筛选 baselineD.xml 2 过 1 败。手动倒奶和姿态权限通过，圆柱在松手第 10 拍穿入手掌 1.064 mm，超过 0.5 mm 原限值。见 Ledger/isolated-pairs.csv 与 settling.csv。两版的异常阶段不同。未确认同一根因，主批次的两项新增失败仍须排查。

- 64ec0ade 的 r2Bench1.xml 用独立 20 个输入跑通 EditMode 的 MatchedVirtualBench。其余 5 项仍需授权的 PICO 成对实录和长记录，原追踪数据须包含双侧姿态、有效位与独立帧时间。提供后先检查可见性，再指定 NEURALIFE_CONTACT_REPLAY、NEURALIFE_LONG_CONTACT_REPLAY 及新输出目录，定向运行 DailyTaskTests 与 HandContactReplayTests。合成腕部路径不能替代原始实录。
- eegExtra1.xml 4/4，包含 SDK、Ofner PRED 和 R2 片段。网格调查检查执行和跟踪记录，不能证明任务完成。NL06_MATRIX 的 nine、compare、probe、30 分开，详见 NativeAudit/native-summary.json。追加试次不改变主 XML 的跳过数。分支、补丁及原生批次状态存于 native-checks.txt。
- 原生预设倒奶能结算和普通手动杯失败可以并存。64ec0ade 的 wrapAndExchange.xml 同时记录详细几何的结果和两次旧交接失败。recheck3.xml 中 A1_Lid 恢复，手指写入权限测试跨次波动。不得将孤立补测判为全量通过。

## 未放行项和恢复顺序

|归属|缺口和当前边界|恢复后的首项核验|
|---|---|---|
|Unity 交互、质量|原杯与笔帽几何、掌内支撑、双手任务和空间按键仍有失败。旧尺寸诊断无法证明原条件已恢复|在 9b0f8f51 等价的独立源码副本，先按 Ledger/primary-exceptions.csv 的完整名称用 PlayMode -testFilter 跑单项。对照 mesh1 的首个零支撑、桌面净空和姿态权限，不改变原断言。每个改动重跑五个杯及七个交接用例，再全量|
|机械、算法|DEX 既定基座和姿态下四条路径越过分析界。另设 0° 可用于对照。原落点与五号掌垫冲突，未改变原任务|机械与使用方确认允许的安装和进给范围后，在 ArmSceneTests 对同一轨迹重测起点、全程、限速、碰撞和回位。未确认前保留拒绝|
|数据、康复与人因|缺连续有效的长取放与开锁信号、同步腕位和真实独立力矩。AndyData 只有选定的过头指向子集|核准合规的完整会话和标定后先检查 coverage 与静息时间，再跑 recorded_pick.py。不能用短脚本或不同会话补段|
|算法、质量|UCI 多分类逐窗复算偏差，PyBullet 部分跨平台结果不同|恢复原平台、数学库和预测记录，再运行 --real 与 corners，逐主体、窗口、首次异常分开核对。Blender 不在当前可用工具链。原布料专用检验还需单独核对实测归一化和工况，未作为本轮简化体通过依据|
|电子、采购、机械|设备准确型号、供应商通道与故障语义、独立回读、绑带净空、快拆、材料、成本和力学参数未实测|取得正式资料后首先复核 DESIGN.md 的接口和空缺，再做离线协议夹具与图纸评审。实体动作未授权，人体体验和样机验证需独立安排|
|测试者、项目决策人|真实鼠标、XR 新包、舒适度、制造冻结和签字未验收|先在对应交付的 EX01 单项核对版本和停止，再按 ENTRY.md 逐项手测。反馈按人工测试索引记录，旧 PICO 不代表新菜单|

已在独立副本从 dd37fb1d 检出 352801c1，复跑 48 项、生成 CleanPair 并逐帧核对 22 条轨迹，再回到 dd37fb1d。记录见 verify-release.log 与 rollback-final.txt。交付核验清单见 Handoff-SHA256.txt。

P03-01 到 12 对应 Tools/DualTrack/test_dual.py 的十二个同编号测试，另有 test_conditions、test_elbow、test_history、test_selection、test_recorded、test_andy、test_replay 和 test_ledger 的独立反例。未将故障保护通过算作任务通过。需求与岗位参见 [OKR](OKR.csv) 和 [角色](ROLES.csv)。
