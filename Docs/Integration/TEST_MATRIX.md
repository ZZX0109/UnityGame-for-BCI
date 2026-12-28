# 测试矩阵和可复核记录

所有时间为工作站当地时间，2026-12-28。原始 XML、PNG、日志、固定步 CSV 及失败样本位于本机 D:/NeuralifeQA/UnifiedEvidence-1228，未上传。软件练习、确定性回放和真人表现分别统计。

## 执行与证据

|范围|实际结果|证据文件|
|---|---|---|
|A 静态与 Unity 编译|项目内部 44 个程序集定义可排序。重复资产 GUID、孤立 meta、缺 meta、未解析序列化 GUID 均为 0。隐藏 .gitignore 不参与导入。40 个场景和预制件逐组件检查无失效引用。仅覆盖检查时已导入资源和序列化对象。|lint.json、scene3.log、Win3.log|
|B Hub|62 项 Python 通过、Node 导航通过、浏览器 1280 与 390 通过。|hub2.log、ui2.log、Tools/R6/ResearchHub/test_view.js|
|B R6|整合预检、117 项 Python、167 项纯 C# 检查通过。单独验证 Unity。|r6verified6.log、r6verified6.err、Final6/tests.json|
|B R5 / R4|R5 十二模块参考检查、R5.1 123966 断言，R4 Interaction 离线检查通过。|r5d.log、r4.log|
|B 信号和评估|BCIMotorLab、R3A、R3C 合计 806 项通过，另有 4 个子测。C# 137 项。EEGHand 与 EyeTracking 282 项，另有 189 个子测。|bci.log、motor2.log、signals.log|
|B RH5|初次将带参数脚本混作 pytest，12 失败、91 错误。分开使用原始向量，关节自适应 14、搬运 20、序列 33、灵巧操作 32、严格检查 12 通过。这是脚本分组结果。|sensors.log、rh-*.txt、strict.err|
|C EditMode|1138 项中 1137 通过、0 失败、1 跳过。缺独立 R2_INPUTS。增加非空可见帧断言，使用合成关节和对应 596 行模型重放。只验证软件自洽和接触，不证明跟踪精度。|edit9.xml、edit9-contact.csv、edit9-daily-*.png|
|D 首次完整 PlayMode|共 408，284 通过、101 失败、23 跳过。保留初次失败。|play1.xml|
|D 定向复测|轮椅 50 项与生活任务 4 项共 54 通过，瓶盖 1 项通过，托盘连续两轮通过。控制权 4 项单独通过，详细网格三手 1 项通过，回位仍失败。|chairs2.xml、lid3.xml、traypair2.xml、extras.xml、home.log|
|D 分支对照|回到 b7ca171d 的独立副本抽测 10 项，4 通过、6 失败。只对这些失败可确定原基线也存在。|compare.xml|
|D/E 新增提前释放和竞争|5 项全部通过。各自先空抓，真实建立首个物权，向同物体提交另一只手的竞争命令，确认 AlreadyBound、原手和代次不变。检查实际碰撞形状与桌面的假定重叠和分离，再中断预设并给出放手输入，最后重启。|aborts2.xml、aborts2.log|
|E 五项 VR 负例|合成记录进入各任务，左失追、右有效、重开、双侧恢复、无旧物权及虚假得分。另有单垫、双垫、分指释放和碰撞测试。|target4.xml、edit8.xml|
|F Windows|首版自动跳转缺陷见 Win1-smoke.log。Win3 从菜单出发，30 个入口逐个加载并返回菜单，31 场景、0 个运行错误。相机图不含 IMGUI，纯界面页底色图不作为视觉通过证据。|Win3.log、Win3-smoke.log、Win3-images/01.png、07.png|
|G Android|五项 ADL，ARM64 OpenXR。已核验包标识、启动 Activity、依赖库及压缩包完整性。真人和真机未测。|NeuralifeADL.log、NeuralifeADL.apk|

轮椅数量以原始 PlayMode 的 chairs2.xml 逐项核对为准。IndoorTests 35、TableCupTests 12、OrbitTests 2、DriverFitTests 1，另有 AdlPresetChecks 4。原表中 49 是分项笔误。此处保留历史结果，E50 的独立运行见 [E50 验证记录](../Wheelchair/E50/Validation.md)。

## 五项日常任务

下列每行取修复后的定向软件正例。盖笔帽和托盘各包含一次连续重复。深度为被采到的最小皮肤有符号距离负值的最大值，滑移为有效物权快照峰值，单位 mm。意外脱手代理计数为前一拍有物权、本拍无物权且原手仍发出抓握意图。直接换手、视觉穿模及误选物体需另行分析。秒数和 FPS 是批处理执行墙钟值及循环采样率，不能用于 PICO 帧率或真人时长。每项另做一次空抓负例，5 次均未出现误抓。正例没有完整的目标意图标签，不能推算真人误抓数。

|正例|成功 / 失败 / 总数|最大深度|滑移|持握意图下丢失|耗时 s|批处理 FPS|结果|
|---|---|---|---|---|---|---|---|
|CapPen|1 / 0 / 1|0.499|1.434|0|15.92|327.8|曾达标 · 当前深度 37.2 mm  双手已松开，当前仍套合|
|CapPen|1 / 0 / 1|0.498|1.437|0|15.77|386.0|曾达标 · 当前深度 37.6 mm  双手已松开，当前仍套合|
|PourMilk|1 / 0 / 1|0.135|1.579|0|36.52|24.6|入杯 253 / 200–300 mL　洒出 0 mL　上限 30 mL　双手 2.7s　完成|
|CutPotato|1 / 0 / 1|0.787|1.368|0|65.84|121.8|3 / 3　完成|
|UnscrewLid|1 / 0 / 1|1.182|1.393|0|390.41|57.1|3.00 / 3 圈  46.2 mm  完成|
|CarryTray|1 / 0 / 1|0.135|0.372|0|50.48|220.2|46 mm  完成|
|CarryTray|1 / 0 / 1|0.135|0.342|0|49.31|226.4|46 mm  完成|

首轮有 6 个生活任务用例失败。trayfinal.xml 在第二轮抬起第 116 步失去支撑，调整接近位置及上升时间后 traypair2 两轮完成。切片、拧盖和托盘预设手指路径有调整，不能视为完全相同的原始输入。手动抓握和 PICO 真人五项均待测。碰撞探针没有在运行中移动道具或修改碰撞过滤，不能证明任意动作均无穿模。

## R6.1 原生搬运

rail1.xml 的 13 项全部通过。固定步 1/240 s，264 步。包含 30、60、90、120 Hz，积压、停止、取消、失焦与重开，重物极滑拒抓。下表为 μ=0.18 的三对试次。双侧接触取两侧力均超过 0.002 N，稳定窗口取第 118 至 149 步。该窗口内均无桌面支撑，也未提前掉落。单位 mm。

|输入与补偿|物理步|双侧接触步|窗口接触步|窗口桌面支撑步|释放步|滑移|接触垫滑移|深度|末端误差|
|---|---|---|---|---|---|---|---|---|---|
|131008-off|264|199|32|0|218|1.407|0.892|1.239|0.923|
|131008-on|264|204|32|0|223|1.420|0.470|1.239|0.798|
|131013-off|264|196|32|0|218|1.871|1.092|0.443|2.351|
|131013-on|264|202|32|0|223|1.587|0.828|0.443|2.362|
|131039-off|264|193|32|0|218|1.401|0.925|0.652|2.394|
|131039-on|264|193|32|0|218|1.425|0.745|0.652|5.253|

131039 的端点误差从 2.394 增至 5.253 mm，须保留关补偿基线。CSV 在 rail1 目录。

## 掌内操作逐步复核

mesh.xml、mesh-raw/*.steps.csv。表中物权、约束、支撑丢失和空中解绑均为标记步数，包含预设主动释放和预期失追，不能单凭某个标记认定非主动掉落。换指列为掩码改变步数。相邻有效连续步直接取 continuous 标记。球体有三角面距离，其余为网格顶点距离，不能据此排除所有三角形穿插。忽略桌面列为检测到物体与桌面忽略碰撞的步数，代表这些预设不能验证真实桌面约束。

|专项|物理步|物权|约束|最小顶点间隙 mm|最小面间隙 mm|最大单步位移 mm|失撑|空中解绑|换指|连续|桌面重叠峰值 mm|忽略桌面|
|---|---|---|---|---|---|---|---|---|---|---|---|---|
|BoxRotation|496|0|0|0.241|—|0.0|0|0|0|0|0.0|496|
|CylinderRotationX|541|0|0|0.272|—|0.0|0|0|0|0|0.0|541|
|CylinderRotationY|1149|630|630|0.113|—|1.034|1|1|1|628|0.0|0|
|CylinderTranslation|828|361|361|0.271|—|0.049|1|1|1|359|0.0|828|
|FingerGaiting|497|0|0|0.272|—|0.0|0|0|0|0|0.0|497|
|FingerTransferRegrasp|542|0|0|0.272|—|0.0|0|0|0|0|0.0|542|
|GraspModeSwitch|580|0|0|0.272|0.270|0.0|0|0|0|0|0.0|580|
|PresetTrajectoryNegativeControl|504|71|71|0.270|0.270|0.61|1|1|1|69|0.0|504|
|SlipDropRecovery|975|100|100|-0.794|-0.794|0.23|2|2|2|96|0.0|975|
|SphereRotation|1009|580|580|0.043|0.043|0.25|1|1|3|578|0.0|1009|
|SphereTranslation|784|360|360|0.266|0.266|0.25|1|1|1|358|0.0|784|
|SphereTranslationOutward|876|404|404|0.268|0.268|0.25|1|1|1|402|0.0|876|
|TrackingLossRecovery|1068|104|104|0.270|0.270|0.23|2|2|2|100|0.0|1068|
|WristDrivenNegativeControl|559|87|87|0.254|0.254|1.57|1|1|1|85|0.0|559|

SlipDropRecovery 在 slip_limit_failure 阶段第 450 步测得约 0.794 mm 穿透，当时已经解绑。X 轴圆柱、换指重抓、方块翻转与指间步进的零物权记录需与场景行为分别排查。调查完成仅说明输出有效。

## 圆柱练习专项

cylinderPractice.xml、cylinderPractice/matrix.csv。6 次练习，分别统计实际抬起与最终放置。未覆盖原 30 次无辅助矩阵。

|侧别|直径 mm|步数|核心 p95 ms|抬起|结果|
|---|---|---|---|---|---|
|Left|80|803|5.00630|True|Placed|
|Right|80|769|4.52910|True|Placed|
|Left|60|1327|3.61790|True|Placed|
|Right|60|1397|3.78080|True|Placed|
|Left|40|1439|3.76110|True|Placed|
|Right|40|1394|3.79160|True|Placed|

## 剩余差异

按完整用例名逐条匹配首轮 408 项，使用后续同名定向结果替换后为 358 通过、42 失败、8 跳过。此处为跨次汇总，未宣称全量重跑。RH5 WrapEvidence 使用本地详细网格，三项授权回归在隔离运行时恢复，尚未排除全套执行的状态污染。新增 5 项中断测试和独立原生搬运数据不重复加进分母。

|套件|未通过项数|具体用例|
|---|---|---|
|ArmPhysics|3|CancelDuringLift、LeftCup、RightCup|
|CODEXH12005ScenePlayModeTests|2|TwoHandsPlayConcurrentPianoChordFromSpatialContacts、TwoHandsTypeDifferentLettersWithConcurrentSpatialContacts|
|CarrySceneTests|1|IndependentLoadPosePauseLandingAndReturn|
|DeskTests|2|LeftCup、RightCup|
|HoiAdlInputTests|7|ExcessiveTiltCannotScore、FormalPourTraceOnly、HigherStreamStillHitsHand、HoldingHandOverMouthBlocksPour、JugBottomAgainstKnucklesStopsBeforeFlow、PourCrossingOtherHand、SimultaneousCupAndJug|
|HoiBilateralControlTests|10|BilateralCycles、CarryByTwoHandles、ContinuousDieRoll、ContinuousPenWalk、ControlledVolumeCycles、InsertCapByBothWrists、PenLiveSupportAtFirstBand、ReleaseAfterInsertion、SeatBeforeRelease、TwistInHandAndLift|
|HoiControlMovieTests|1|CapturePourControlReplay|
|HoiDeskPlayTests|2|CupInputOnlyAdl、EmptyCloseSwitchResetAndOpen|
|InHandManipulationLabScenePlayModeTests|5|CylinderRotation_TwoAxesAreFingerDrivenInsideWristBound、FingerGaiting_TwoCyclesKeepOneBindingAndExactMasks、FingerTransfer_RebasesOnceAndKeepsOneBinding、GraspModeSwitch_UsesCanonicalCoordinatorAndOneBinding、SphereAndBoxRotation_DeclareCorrectObservability|
|PhysicalGraspLabScenePlayModeTests|9|DeskExchangeBallFromLeft、DeskExchangeBallFromRight、DeskExchangeBoxFromLeft、DeskExchangeBoxFromRight、DeskExchangeCylinderFromRight、DeskExchangeEarlierBoxOpening、DeskExchangeLowIndexApproach、DeskExchangeNearIndexLimit、ProductionScene_AllRequiredScenariosTerminateAndExport|

仍跳过的 PlayMode 条件包括 PackageFailureIsAtomicAndRetryable、SdkElena、CylinderFixedFingerInput、CylinderMatrix、CylinderOriginalNineInputs、SurveyReachablePads、HeldOutRunsUsePredictionFilesAlone、R2ClipInterop。未提供的真实历史数据、原始独立输入集、专用标定与其他配置矩阵未用合成成功替代。

## 复核路径

在新的验证工作树中运行，避免自动导出改写历史示例。Unity 以 -batchmode -projectPath 加对应工程目录，测试用 -runTests -testPlatform EditMode 或 PlayMode，并设置独立的 -testResults、-logFile。场景审核使用 -executeMethod UnifiedBuild.CheckScenes -quit。

- PlayMode 定向筛选 NativeTransferTests、AdlPresetChecks、MeshContinuitySurvey、CylinderPracticeProbe。网格测试指定新的 NL_R3_SURVEY 目录。练习使用 NL06_MATRIX=probe 和空的 NL06_EVIDENCE 目录。双手回放的 NEURALIFE_CONTACT_REPLAY、NEURALIFE_LONG_CONTACT_REPLAY、NEURALIFE_CONTACT_REPORT 使用经批准的本机路径，NEURALIFE_CONTACT_ASSERT_CLEAR=1。预先确认来源和指尖可见行数。
- 工程根运行 python -B Tools/R6/check.py --unified --all --report ../R6-local。旧独立分支仍使用其原检查命令。Tools/R6/ResearchHub 下依次运行 python -B hub.py、python -B hub.py --check、node test_view.js、python -B ui_check.py。UI 检查使用 Playwright 和 CHROMIUM_PATH。
- 分开执行 python -m pytest Tools/BCIMotorLab Tests/R3A Tests/R3C 及 python -m pytest Tools/EEGHand Tools/EyeTracking。Tools/InspireG2 的脚本需要各自的位置参数与对应证据文件，不能把它们一起当作无参 pytest。
- R6 的独立真实数据、F07 在线资源、额外 PyBullet 重算和 Blender 再导出未包含在本轮 --all 成绩内。

## 追加验证 · Windows 任务入口与 R6 结果复核

- 原 Win3 的场景启动检查无法发现菜单仅在 Editor 编译和 Trajectories 缺失。Win5 独立进程记录位于 Win5.log、Win5-smoke.log、Win5-images。31 个场景索引均出现并回到 0，0 个运行错误，44 张相机帧。启动参数为 -screen-fullscreen 0 -screen-width 1280 -screen-height 800 -neuralifeSmoke 加一个尚不存在的绝对目录。
- 走 HandTaskShelf.Choose 和 Apply 依次进入倒奶、切土豆、拧盖、盖笔帽、托盘、圆柱练习、手动桌面、钢琴、双臂、下肢和掌内移球。五项生活任务进入时核验模式、预设空闲及手动接触系统。倒奶调用原 Play 至 Completed 且 Scored，1022/1022 步，253 mL 入杯，0 mL 洒出。其余动作本次仅检查进入。无真人输入，未验 IMGUI 按钮遮挡。
- edit9.xml 来自 c238ddb7 的脚本，后续仅补构建复制、独立运行检查及 Python 检查。PlayMode 汇总仍来自前述原始及定向 XML，不表示 Win5 重新跑了全量 PlayMode。
- 纠错。R6final/tests.json 与 Final4/tests.json 的 evidence.test_source 各失败 1 项，实际各 116/117。旧汇总未检查 failed 字段。将已安装的 XR Management 实际定义并入依赖检查，Final5 与 Final6 均为 117/117。Final6 还执行了 Chromium 对 92 个回放变体、导航、手机宽度和 A 模块故障的检查。新工作树先通过 Unity 解析包，再设置 CHROMIUM_PATH 为本机 Chrome 可执行文件绝对路径，执行 python -B Tools/R6/check.py --unified --all --report 加新的仓库外目录。
