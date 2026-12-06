# R62 交付报告：动态空间腕目标跟随

## 基线与范围

- 基线 SHA：`2f9a8585dba881ad6f9b32a16aa8123a73a4b264`（R61 最终证据提交）。
- 实现提交：`f9f2b8e8c96f07ca15af9608684fe1cc5da10b0f`。
- 分支：`codex/upper-limb-game03-r62-spatial-target-follow`。
- 工作树：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r62-spatial-target-follow-20261207`。
- 本轮范围：让既有 `BilateralUpperLimbController.TryReachSpatialTarget` 持续跟随已配置目标 Transform 的位置和旋转；未创建第二套控制器、骨骼写入器或路由。

## 修改与调用链

`TryReachSpatialTarget(side)` 校验显式左右侧、目标 Transform 和有限位置/旋转，然后读取所选躯干参考系中的目标姿态。左右侧分别记录跟随状态。既有 `Update` 每帧调用 `RefreshActiveIkTarget`，将实时目标姿态转换到身体坐标系，通过 `UpperLimbKinematics.SolveInverse` 更新关节目标，再沿现有速度/加速度限制和 `FullBodyPoseController.TryApplyUpperLimbJointAngles` 写入已绑定的骨骼。

一次性 `TrySetWristTarget`、关节输入、姿态恢复和运动取消会退出该侧的 Transform 跟随。目标丢失或出现非有限姿态时，控制器清除该侧末端目标、归零运动速度并保持当前姿态，同时发出 `InputRejected`。运动帧对失效空间标记输出无目标状态和 `-1` 距离，避免把 NaN 写进诊断字段。目标旋转现在也参与初次到达和后续重解算。

## 保存人体 Prefab 运行结果

PlayMode 测试实例化 `Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab` 和 `Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab`，在 Unity 2022.3.62f3c1 中实际驱动保存的人体骨骼。运行数据在 `spatial-target-follow-runtime.json` 和 `spatial-target-loss-runtime.json`。

| 指标 | 结果 | 判定依据 |
|---|---:|---|
| 左/右初始腕位置残差 | 0.000921 / 0.000861 m | 现有 IK 位置容差 0.01 m |
| 左/右初始腕旋转残差 | 0.922° / 0.871° | 现有 IK 姿态容差 4° |
| 左目标移动后的腕位移 | 0.052716 m | 明确超过静止误差 |
| 左腕移动后位置/旋转残差 | 0.000950 m / 0.948° | 现有 IK 容差 0.01 m / 4° |
| 左跟随期间右腕漂移 | 0 m | 本用例软件独立性断言 0.001 m |
| 一次性腕目标位置/旋转残差 | 0.001101 m / 0.814° | 现有 IK 容差 0.01 m / 4° |
| 移动诱饵标记后腕与一次性目标的残差 | 0.001101 m | 直接目标保持一次性语义；与标记相距 0.044257 m |
| 左上臂/前臂长度漂移 | 1.49e-8 / 1.34e-7 m | 本用例软件回归断言 0.001 m |
| 目标删除后的腕漂移 | 0 m | 丢失后保持当前姿态，末端目标状态清除 |

这些结果是软件仿真和既有求解器容差下的工程检查，不代表真实人体、传感器精度或临床阈值。用例中的 0.001 m 独立性、长度漂移和保持误差只是工程断言。

## 定向验证

全部运行于 Unity `2022.3.62f3c1`，结果均为失败 0、退出码 0：

- R62 保存 Prefab 动态目标与失追：PlayMode 2/2，`r62-playmode-tests.xml`。
- R59 输入帧集成回归：PlayMode 5/5，`r59-regression-tests.xml`。
- R60 坐姿启动回归：PlayMode 1/1，`r60-regression-tests.xml`。
- `BodyPoseControllerTests`：EditMode 10/10，`editmode-body-pose-tests.xml`。
- `git diff --check` 通过。

首次 Unity 导入因 GitHub 连接超时，无法解析已锁定的 PICO OpenXR Git 依赖。之后仅将 R61 工作树中同一锁定提交的 Unity 本地包缓存复制到 R62 的忽略目录 `Library/PackageCache`；`Packages/manifest.json` 和 `Packages/packages-lock.json` 未修改。最终所有上述测试均已成功执行并保存 XML。

基线列出的 11 份受保护 Prefab、模型和既有 Host/Router/Aligner 文件哈希及 GUID 均保持一致。Unity `.meta` GUID 计数由 736 增至 737，全部唯一。测试生成的 R59 临时轨迹已从本工作树清理。

## 阶段结论与未完成项

R62 补齐了既有 IK 空间目标“仅调用时求解、目标后续移动不再追随”的运行缺口，并验证了左右侧隔离、目标位置和旋转连续更新、一次性目标语义以及失追安全保持。这推进了任务 A 的 A2/A3，但不能代表完整 A3 或生产运行时验收。

尚未完成：更广的左右双侧并发重定向、奇异位姿与异常输入矩阵、VR/ADL 接入、目标视觉交互和截图/视频证据、真实硬件或人体验证；A4–A6 仍需后续工作。当前结果来自保存 Prefab 的软件运行，不宣称康复或临床效果。

**能否进入统一生产版本：否。** 当前 Blackboard/Scheduler 沿用 R61 的 `SAFE_STOP` 状态；本轮只在独立工作树提交实现与证据，没有启动正式周期、合并生产分支或提交 `REVIEW_PENDING`。需要管理员开放后续审核周期，并由 Codex 独立验收。
