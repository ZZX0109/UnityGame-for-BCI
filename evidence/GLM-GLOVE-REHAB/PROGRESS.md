# 康复手套联动与手功能评估模块 — 路线图（PROGRESS）

工作令：2026-12-14。分支 agent/glm-glove-rehab-20261214（基线 7cb7420e）。
数据纪律：每条采集记录带 provenance lane——MEASURED（真实测量）/ESTIMATED
（算法估算）/ASSISTED（设备辅助）/PRESET（预设模拟）。ZRH300 实际接口
（连续角度/触发式/外部控制）未确认前，唯一实现是 SimulatedGloveSource
（PRESET lane），真实 SDK 走 IGloveDataSource 接缝。

## 模块 1：手套数据接入（P0）

- [x] IGloveDataSource 接缝 + GloveFrame/GloveProvenance 数据契约
- [x] SimulatedGloveSource：左右手五指独立模拟、连续弯曲（正弦曲线）/触发式整套握拳两模式
- [x] 断线检测：ForceDisconnect 模拟掉线，IsConnected 即时反映，消费端停帧保姿
- [x] 实时数据显示 HUD（连接状态/五指曲线条）
- [x] CSV 实验记录导出（带 lane 标签与时间戳）
- [ ] 真实 ZRH300 适配器（等 SDK/接口确认）

## 模块 2：虚实手同步（P0）

- [x] GloveSmoother EMA 滤波（抗抖动，Measured→Estimated lane 转换）
- [x] GloveCalibration 个体化 ROM 标定（逐手逐指 min/max 包络→个人区间重标定）
- [x] GloveToChannels 五指→冻结 20 通道映射（MCP 100%/PIP 85%/DIP 70% curl 梯度，spread 反向）
- [x] GloveRehabRuntime 驱动器（source→filter→calibration→map→HandRigDriver.SetControls）
- [x] 双手镜像运动（健侧驱动患侧，Estimated lane）
- [x] 运动学约束（防反折/穿模——当前依赖 driver 自身上下限）
- [ ] 多传感器融合（手套×PICO 手部追踪×肌电）
- [x] 时间同步分析（真实运动/机器辅助/虚拟显示延迟测量）

## 模块 3：康复视觉反馈（P0）

- [x] GloveRehabRuntime 接入已验收 HandRigDriver.SetControls 第一人称路径
- [x] NeuralifeGloveLab 场景（连接+监测+标定+同步演示）
- [x] 第一人称虚实同步演示配置

## 模块 4：康复训练任务（P1）

- [x] 握球/松球任务
- [x] 单指训练任务
- [ ] 抓握水杯（复用 PhysicalGraspLab 道具链）
- [x] 捏取物体、双手协作

## 模块 5：手功能评估（P1）

- [x] 自主 vs 辅助运动分类记录（lane 对比）
- [x] 运动表现分析：活动范围/速度/稳定性/分指能力
- [x] 主动参与程度分析（结合 EMG 与设备辅助状态）
- [x] 康复前后对比报告
- [x] NeuralifeHandAssessmentLab 场景

## 模块 6：BCI 多模态联动（P2）

- [x] EEG/EMG/眼动输入接缝（仿 IGloveDataSource 模式）
- [ ] 意图驱动模式（BCI 意图→虚拟手视觉反馈→经验证的设备辅助）
- [ ] NeuralifeRehabTrainingLab 场景整合

## 轮次记录

- r1 (2026-12-14)：数据契约+模拟源（两模式+断线）+EMA 滤波+个体化标定+
  20 通道映射+Runtime 驱动器+8 管线测试。下一轮建议：镜像运动+HUD+CSV 导出，
  或直接搭 NeuralifeGloveLab 场景。
- r2 (2026-12-14)：GloveMirror（健侧→患侧镜像，ESTIMATED lane，增益可调）+
  GloveHud（IMGUI 双手连接状态/lane/标定态/五指曲线条）+GloveCsvRecorder
  （长表 CSV，lane+不变文化时间戳）+Runtime 重构（Tick 可测试入口/镜像模式/
  记录开关/HUD 读数 API）+修复模拟源双手共享时钟 bug（第二只手 dt=0 冻结）。
  EditMode 37/37（21 ADL+8 r1+8 r2）。下一轮建议：NeuralifeGloveLab 场景
  （连接+监测+标定+同步演示），或运动学约束/时间同步算法。
- r3 (2026-12-14)：GloveKinematicLimiter（逐指限速 bend/s，首帧自适应零
  唤醒跳变，断线重连 Reset，Measured/Preset→ESTIMATED 重标记）+
  GloveLatencyMonitor（256 样本滚动窗口源→消费延迟统计 mean/std/min/max，
  拒绝不合理时钟对）+Runtime 接线（rateLimitPerSec 开关、LatencyStats 逐手
  暴露）。EditMode 46/46（21 ADL+8 r1+8 r2+9 r3）。下一轮建议：
  NeuralifeGloveLab 场景（P0 模块 3 最后两项），或模块 4 握球/松球任务。
- r4 (2026-12-14)：NeuralifeGloveLabBuilder（Editor MenuItem 场景构建器，沿用
  GraspGeometryLabBuilder 模式：真实 Elena FirstPersonHands prefab→剥离
  live 控制组件→双 HandRigDriver 接 GloveRehabRuntime+GloveHud+第一人称
  相机）+NeuralifeGloveLab.unity 入库+3 场景验收测试（打开只读、不落盘）。
  batchmode -executeMethod 构建一次成功。EditMode 49/49（+3 r4）。
  **P0 三模块全部完成**。下一轮建议：模块 4 握球/松球+单指训练任务，或
  模块 5 运动表现分析算法（活动范围/速度/稳定性/分指）。
- r5 (2026-12-14)：GlovePerformanceAnalyzer（运动表现分析算法 7/8：逐指
  ROM/时间加权均值速度/稳定性=1-速度变异系数/分指能力=指间相关度 1-|r| 均值；
  单会话单 lane 单手纪律——lane/手/时序不匹配即抛异常；ASSISTED lane 原样
  保留支持被动模式分析）+6 测试（构造帧序列验证已知指标值：正弦 Ramp ROM、
  恒速 Ramp 稳定性=1、协同握拳分指≈0 vs 多频正弦分指≥0.6、空会话零值）。
  EditMode 55/55（+6 r5）。算法八项已覆盖六项。下一轮建议：模块 4 握球/
  松球+单指训练任务（场景化），或模块 5 自主 vs 辅助分类记录+前后对比。
- r6 (2026-12-14)：GloveParticipationAnalyzer（主动参与分析算法 8/8：
  participation=activeWork/(active+assisted)，逐 tick assist 标记分账，
  时间加权防稀疏采样稀释；EMG 激活度代理 0..1 仅作描述性共统计不混入指数，
  缺省 -1；P2 融合算法就位前不做融合声明）+5 测试（已知分账验证/时间加权/
  全主动与全辅助边界/EMG 共统计不改变指数/错误路径）。EditMode 60/60
  （+5 r6）。**算法八项全部完成**。下一轮建议：模块 4 握球/松球+单指
  训练任务（场景化），或模块 5 自主 vs 辅助分类记录+前后对比报告。
- r7 (2026-12-14)：GloveSessionClassifier（自主 vs 辅助分类记录：逐 tick
  assist 标记→连续同状态分段，自主做功占比+分段 CSV，静止 tick 不稀释
  占比）+GloveComparisonReport（前后对比：逐指 ROM/速度/稳定性 delta 表+
  分指能力汇总行，不变文化 CSV）。EditMode 66/66（+6 r7）。模块 5 仅剩
  NeuralifeHandAssessmentLab 场景。下一轮建议：模块 4 握球/松球+单指训练
  任务（场景化），或直接搭 AssessmentLab 场景闭环评估链。
- r8 (2026-12-14)：GloveTrainingTasks 训练任务引擎（模块 4 前两项，纯 C#
  状态机无场景依赖）：GloveGraspTask 握球/松球（五指均值弯曲入握区间保持
  →释放区间保持，一次循环一 rep，hold 中断重计）+GloveSingleFingerTask
  单指训练（五指依序，目标指入弯窗且余指低于隔离上限——握拳替代不算，
  hold 后进下一指）+统一 Progress 0..1。6 测试（全 rep/中断重计/握拳
  不算/全指循环/进度单调/错误路径）。EditMode 72/72（+6 r8），一次全绿。
  下一轮建议：NeuralifeHandAssessmentLab 场景（评估链闭环），或训练任务
  场景化（任务引擎接 GloveRehabRuntime 实时帧）。
- r9 (2026-12-15)：GloveAssessmentController（评估链挂载：runtime 管线帧
  →运动表现/参与度/分类记录三分析器同帧共享；assist 开关由操作员协议侧
  控制逐 tick 分账；EMG 代理透传；基线对比 CSV 一键输出）+
  NeuralifeHandAssessmentLabBuilder + 场景入库（Elena 手+runtime+评估
  控制器+HUD+第一人称相机）+5 测试（三分析器同帧累积/assist 分段/基线
  对比自零/null runtime 安全/场景验收）。EditMode 77/77（+5 r9）。
  **模块 5 全部完成**。下一轮建议：模块 4 后三项（抓握水杯/捏取/双手
  协作）或训练任务场景化（GloveLab 内挂 GloveTrainingTasks 实时驱动）。
- r10 (2026-12-15)：GlovePinchTask 捏取（拇指+食指同时入弯窗保持，
  余指自由——真实捏取不约束；N reps）+GloveBimanualTask 双手协作
  （双手均值同入目标窗且差值≤对称容差，交替进帧配对推进 hold，不对称
  工作不出 hold；镜像训练核心）。6 测试。EditMode 83/83（+6 r10）。
  模块 4 完成 4/5（余：抓握水杯场景化，复用 PhysicalGraspLab 道具链）。
  下一轮建议：抓握水杯场景化或训练任务接 GloveLab 实时帧。
- r11 (2026-12-15)：GloveTrainingController 训练任务挂载（四种引擎按
  taskType 挂接/ResetTask 重置；双uman 引擎双手同帧；null runtime 与重复/
  回退时间戳安全）+GloveLabBuilder 挂控制器+NeuralifeGloveLab.unity 重建
  入库+UnitsCompleted 提为公开属性（删两处反射测试桥）+GraspTask 释放阈值
  可配置（releaseBend 默认 0.35——发现并修复真实问题：EMA α=0.35 对
  trigger-fist 震荡的稳态谷底≈0.26，原默认 0.2 释放区在真实管线中不可达）。
  5 测试。EditMode 88/88（+5 r11）。下一轮建议：抓握水杯场景化（模块 4
  最后一项），或模块 6 BCI 多模态接缝设计。
- r12 (2026-12-15)：IAuxSensorSource 多模态接缝（模块 6 第 1 项，仿
  IGloveDataSource：AuxSample 携带强制 lane+0..1 EMG 激活代理；断连/回退
  一律"无新数据"而非伪造零值）+SimulatedEmgSource（PRESET lane 平滑激活
  波，逐手独立相位）+AssessmentController aux 优先级（连接的 aux 源 > 手动
  emgActivation 字段 > 缺省 -1）。5 测试。EditMode 93/93（+5 r12）。
  意图驱动模式的数据通路就绪（激活代理→参与度共统计，不做融合声明）。
  下一轮建议：抓握水杯场景化（模块 4 最后一项），或意图驱动模式设计
  （aux 激活+运动意图确认→设备辅助的门控逻辑）。
- r13 (2026-12-15)：GloveIntentGate 意图驱动门控（模块 6 第 2 项：
  BCI 意图置信度 0..1 + 可选 EMG 佐证 + 运动存在三条件；去抖 Arming
  armSeconds→Engaged；失助去抖 releaseSeconds 防分类器毛刺中断会话；
  NaN/越界/时间回退一律 fail-safe 立即撤权；四态状态机
  Idle/Arming/Engaged/Released）。5 测试（持续意图/去抖重启/毛刺不断
  会话/EMG 佐证门控/全错误路径）。EditMode 98/98（+5 r13），一次全绿。
  门控输出 permit 由调用方在 ASSISTED lane 上落标。软件联锁而非临床
  安全系统。下一轮建议：抓握水杯场景化（模块 4 最后一项），或
  NeuralifeRehabTrainingLab 场景整合（模块 6 第 3 项）。
- r14 (2026-12-15)：GloveCupTask 抓握水杯（模块 4 第 3 项，引擎层）：
  均值弯曲目标区间带 [graspBend, squeezeBend]（带内=持杯，带上=过度
  挤压溢出，带下=滑落）+**LapseSeconds 宽限**（基类新钩子：出带后 hold
  衰减而非瞬间清零——短暂握姿调整不算放下杯子，衰减归零才重置）+
  TrainingController 挂 CupHold 类型。5 测试（带内完成/过度挤压/短宽限
  容忍/持续滑落重置/构造错误）。EditMode 103/103（+5 r14）。**模块 4
  引擎层 5/5 全部完成**（水杯的 PhysicalGraspLab 道具链 3D 集成留场景
  轮）。下一轮建议：NeuralifeRehabTrainingLab 场景整合（模块 6 第 3 项），
  或工作令收尾评估（剩余项均依赖外部 SDK/场景复用决策）。
- r15 (2026-12-15)：GloveIntentAssist 意图驱动挂载层（intentConfidence
  字段为 PRESET 占位等真实 BCI 适配器；EMG 佐证走 r12 aux 源；motion 检测
  自 runtime 管线；permit → assessment.deviceAssisted 即模式 4 的辅助
  落标）+NeuralifeRehabTrainingLabBuilder+场景入库（四挂载层齐全：
  training/assessment/intent/HUD+Elena 第一人称）。**修真实问题：
  AddComponent 在 EditMode 不触发 Awake**——门控懒初始化（EnsureGate，
  调参变更自动重建，同 runtime 懒源模式）。4 测试。EditMode 107/107
  （+4 r15）。**模块 6 第 3 项完成，六模块全部落地**。剩余仅真实 SDK
  适配器（等设备）。建议工作令收尾。
