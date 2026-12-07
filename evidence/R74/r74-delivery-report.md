# R74 — 肘极点连续性运行观测

## 基线、工作区与保护范围

- 独立 worktree：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r73-runtime-metrics-20261207`；当前分支 `codex/upper-limb-game03-r74-elbow-continuity`。
- 精确基线：R73 本地提交 `67f9a3ab05f868b7f27d763e72043b10d7eb7481`。R73 历史提交仍保留；此轮只在该提交上创建新候选分支。
- Unity：`2022.3.62f3c1`。基线 Blackboard v3300，SHA-256 `06a725a1929e5fac069353143c4cfbad95284d64f480955e23e64c5a5d929e47`；调度器仍为 `SAFE_STOP`，正式周期已到期。
- 资产 GUID、只读资产 SHA-256、四个变更源码文件的 GUID 与 SHA-256 见 [baseline-manifest.json](baseline-manifest.json)。R73 真实 Game03 body、Elena hand prefab、源街景、R72 task scene 和 R73 独立指标场景均保持原哈希。
- 未触碰 `integration/fullbody-game03`（冻结 HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac`）、人体/手部原始资产、Host、Router、身体控制器或共享运行时。R74 只有独立记录器与其定向测试的改动。
- 没有领取正式任务、推送、合并或提交管理员网关。

## 实现与调用链

记录器仍只订阅现有 `BilateralUpperLimbController.MotionFrameProduced`，在靠后的 `LateUpdate` 从唯一 `FullBodyPoseController` 读取实际肩、肘和人体腕 Transform；可见手腕与手根仍从现有 `ControllerHandPair` 取得。没有新增骨骼写入器或输入路由。

每个有效样本增加：肘到肩腕直线的极点半径、世界方向、身体局部方向、奇异标记，以及相邻有效身体局部方向的点积。仅当极点半径不大于 `1e-6 m` 数值几何 epsilon 时标为近共线并断开方向比较；这不是验收容差。相邻方向点积小于零计作一次**离散方向反向观测**，不是已经验证的解剖肘翻转诊断。无效帧、无定义轴和近共线帧不会与后续有效方向跨段比较。开始新会话时重置历史样本状态。

会话 JSON schema 升为 2，逐样本记录方向、半径与奇异性；左右摘要分别提供样本数、奇异样本数、连续比较数、离散反向数、最小极点半径和最小相邻方向点积。腕部及 FK、段长、overlay hand 指标沿用 R73。

## 定向验证

- [EditMode XML](editmode-tests.xml)：6/6 通过。覆盖极点半径与单位方向、近共线奇异状态、非有限输入/未定义轴，以及既有长度漂移计算。
- [PlayMode XML](playmode-tests.xml)：1/1 通过。加载保存的 Game03 + Elena 手 Prefab 场景，验证每侧唯一 Host/Router 和身体/双侧控制器，分别激活左右现有软件手部 provider 并移动左右目标；检查连续性样本、双侧反向数为零、样本字段有限，并导出实际运行 JSON。
- [实际运行指标](runtime-metrics.json)：102 个有效样本（左右各 51），非法帧 0，丢帧 0；每侧 50 个相邻有效方向比较，观测反向 0、奇异样本 0。最小极点半径：左 `0.05620933 m`，右 `0.05579521 m`；最小相邻点积：左 `0.99754953`，右 `0.99769807`。这是该软件场景小幅目标移动片段的测量值，不构成普遍的无翻转保证或验收阈值。
- EditMode 与 PlayMode XML 是最终改动后的隔离程序集结果。另有一次首轮测试调用未生效的程序集筛选，意外运行全项目 593 个 EditMode 用例：584 通过、9 失败。这 9 项为 `AvatarBlueOutlineRenderTests.BlueStyleRendersSceneOcclusionAndRestoresOriginalMaterial`、`BodyAppearanceTests.SetModeIsIdempotentAndRoundTrips`、`BlueNativeBodyAssetAuditTests.BuilderCreatesIndependentBlueBodyWithNativeHandsAndPreservesSource`、四个 `StreetArtImportTests` 模块用例（Sedan、Hatchback、Van、Residential）、`StreetImportedAssetPlacementTests` 的 modular_fire_escape 用例及 `StreetTurnShoulderTests.ExistingLargestTurningVehicleFootprintHasContinuousRoadCoverageAndCurbClearance`。未把该全项目结果作为本轮验收。原始 XML 保留为 [unfiltered-project-editmode-unintended.xml](unfiltered-project-editmode-unintended.xml)，最终定向重跑 R74 程序集后为 6/6 通过。
- 本轮没有保存运行截图或视频；真实人体/手 Prefab 运行证据是 PlayMode XML 和逐帧 JSON。没有真人或硬件验证。

## 限制与结论

该观测仅覆盖 Unity 软件仿真中的静态躯干和小幅左右目标移动。相邻采样点积低于零会漏掉经过多个样本逐步转向的肘极点变化；指标尚未针对真实手臂、不同体型、坐/站姿、身体旋转、跟踪中断恢复或工作空间边界做独立验证。它不能代表完整解剖控制评价，也不能作为康复或临床证据。

**生产准入：不进入统一生产版本。** R74 是独立局部候选增量；调度器保持 SAFE_STOP，缺少冻结的独立连续性基准与管理员授权的正式验收周期。没有向网关提交审核。
