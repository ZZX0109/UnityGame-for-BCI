# 康复手套联动与手功能评估模块 — 工作令总结报告

工作令日期：2026-12-14。执行窗口：2026-12-14 16:40 — 2026-12-15（r1–r15，
共 15 个本地 commit，b1d62699 → 964f08bd）。分支
`agent/glm-glove-rehab-20261214`（基于 7cb7420e）。全程 0 push / 0 merge /
0 装依赖；EditMode 测试从 5 增至 **107/107**。

## 一、交付物清单（Assets/VirtualHand/Experiments/RehabGlove/，21 个 .cs）

| 层 | 文件 | 职责 |
|---|---|---|
| 契约/接缝 | GloveFrame, IGloveDataSource, GloveAuxSensors | 四 lane provenance 契约；手套/多模态（EEG/EMG/眼）设备接缝 |
| 模拟设备 | SimulatedGloveSource, SimulatedEmgSource | 连续/触发两模式、断线模拟、PRESET lane 激活波 |
| P0 算法 | GloveAlgorithms | EMA 滤波、个体化 ROM 标定、20 通道映射 |
| r3 算法 | GloveKinematics, GloveTimeSync | 逐指限速（运动学约束）、256 窗口延迟统计（时间同步） |
| r5/r6 评估 | GlovePerformanceAnalyzer, GloveParticipation | ROM/速度/稳定性/分指；参与度指数+EMG 共统计接缝 |
| r7 评估 | GloveAssessment | 自主 vs 辅助分类记录；前后对比 CSV |
| r8/r10/r14 任务 | GloveTrainingTasks, GloveBimanualTasks, GloveCupTask | 握松球、单指隔离、捏取、双手对称、水杯区间带+lapse 宽限 |
| 挂载层 | GloveRehabRuntime, GloveTrainingController, GloveAssessmentController, GloveIntentAssist | 引擎引擎↔runtime↔场景三向桥接；意图门控 permit→assist 落标 |
| 场景层 | GloveHud + 3 Builder + 3 .unity | GloveLab / HandAssessmentLab / RehabTrainingLab 三场景 |

## 二、六模块 × 四模式 × 八算法

- **模块 1 手套数据接入 P0**：✅（含 HUD、CSV、断线检测；真实 ZRH300 走
  IGloveDataSource 接缝）
- **模块 2 虚实手同步 P0**：✅（滤波/标定/映射/镜像/限速/时间同步）
- **模块 3 视觉反馈 P0**：✅（Elena 第一人称三场景）
- **模块 4 训练任务 P1**：引擎层 5/5 ✅（水杯 3D 道具集成留场景轮）
- **模块 5 手功能评估 P1**：✅ 全链（表现/参与/分类/对比 + AssessmentLab）
- **模块 6 BCI 多模态 P2**：2/3+（接缝+意图门控+TrainingLab 整合 ✅；
  真实 EEG/EMG 适配器等设备）
- **四模式**：自主/被动（lane 分账）、镜像（r2）、意图驱动（r13 门控+r15
  挂载）全部落地
- **八算法**：8/8（融合算法按纪律未做声明性融合，仅接缝）

## 三、数据纪律执行

- 每帧强制 lane（MEASURED/ESTIMATED/ASSISTED/PRESET）；滤波/限速等
  算法输出自动降级为 ESTIMATED；参与度分析 ASSISTED 进出同 lane。
- 会话级 lane 隔离：单会话单 lane 单手，混 lane 抛异常。
- 无患者数据、无疗效声明；模拟数据一律 PRESET；意图门控为软件联锁，
  明确非临床安全系统。

## 四、过程中发现并修复的真实问题

1. 模拟源双手共享时钟 → 第二只手连续模式冻结（r2）。
2. GraspTask 默认释放阈值 0.2 在 EMA α=0.35 管线中不可达（稳态谷底
   ≈0.26）→ releaseBend 可配置（r11）。
3. AddComponent 在 EditMode 不触发 Awake → 挂载层一律懒初始化（r15）。

## 五、剩余项与所需决策

| 剩余项 | 依赖 |
|---|---|
| 真实 ZRH300 适配器 | 厂家 SDK/接口确认（连续角度/触发式/外部控制） |
| 真实 EEG/EMG 适配器 | 设备到手 |
| 水杯 PhysicalGraspLab 道具链 3D 集成 | 场景复用决策 |
| 分支合并主库 | 用户确认合并策略 |

## 六、验证证据

- evidence/GLM-GLOVE-REHAB/：results-r1..r15.json（NUnit XML 生成）、
  run-rN-sanitized.log（净化日志）、PROGRESS.md（逐轮记录）。
- 每轮均编译 0 error CS + EditMode 全绿后提交；黑板 MSG-GLM-GLOVE-REHAB
  -R1..R15 全部 APPLIED（v4308→v4322）。
