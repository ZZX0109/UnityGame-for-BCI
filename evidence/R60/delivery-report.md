# Neuralife 上肢运动学 A — R60 交付记录

## 本轮变更

R60 修复 `BilateralUpperLimbController.Start()` 无条件把完整人体重置到 `NaturalSeated` 的问题。现有开关 `applyNaturalSeatedPoseOnStart` 保持名称和序列化兼容；启用时，启动姿态按 `FullBodyPoseController.Seated` 选择 `NaturalSeated` 或 `Standing`。没有新建骨骼写入器、手部 Host、Router 或求解器。

本轮从干净 R59 HEAD `bdf5d85cb548c2a9437ca7f776a3eeffbc621010` 创建独立工作树 `codex/upper-limb-game03-r60-standing-startup`。实现提交：`f074b2d3ab5e9ebb75e8a204927706b8dde3d6c2`。精确源码差异见 `source.diff`。

## 算法和调用链

启动配置已有 `FullBodyPoseController.Seated` → `BilateralUpperLimbController.Start()` 选择对应 idle pose → 既有 `ApplyPose()` 求解两侧 → `BilateralUpperLimbController.Update()` 通过现有 `TryApplyUpperLimbJointAngles()` 驱动人体骨链和现有手部路线。

## 验证结果

Unity `2022.3.62f3c1` 定向测试均通过：

- EditMode `BodyPoseControllerTests`：10/10，`editmode-body-pose-tests.xml`。
- R60 站姿启动与坐站切换 PlayMode：1/1，`playmode-tests.xml`。
- R59 输入帧集成回归：5/5，`R59-regression-playmode-tests.xml`。
- R58 双侧人体集成回归：1/1，`R58-regression-playmode-tests.xml`。

新 PlayMode 用例实例化保存的 `FirstPersonFullBody.prefab` 与 Elena `FirstPersonHands.prefab`。记录结果在 `standing-startup-runtime.json`：站姿被保留；软件左侧输入移动左腕 `0.1382914 m`，右腕漂移 `0 m`；左臂上臂和前臂长度误差均为 `0 m`；坐姿和站姿往返后左右输入仍生效。输入为合成软件帧，不能视为真实传感器或真人运动数据。

R59 基线记录中的 11 项受保护资产 SHA-256 与 GUID 均保持一致。Unity 集成测试会刷新 R58 JSON 时间戳并生成 R59 轨迹；这些测试副产物已还原或移除，只保留本轮 XML 与 R60 运行证据。`git diff --check` 通过。

## 边界与结论

本轮只纠正启动模式选择，并验证现有 `Seated` 属性切换后关节输入仍能运行。它没有实现坐站转换的平滑全身运动、躯干/下肢姿态重定向、VR 场景、目标到达或 ADL 任务。`ApplyPose` 默认仍会立即应用姿态；平滑过渡尚未接到自动运行时循环。本轮未生成独立截图或视频；证据为实际保存 Prefab 的 PlayMode XML 和 JSON 测量。

R60 可作为隔离候选提交代码审阅；**不能进入统一生产版本**。Blackboard 快照显示正式调度器仍为 `SAFE_STOP`，因此没有启动正式周期、合并、推送或提交 `REVIEW_PENDING`。长期目标 A1–A6 仍未完成。
