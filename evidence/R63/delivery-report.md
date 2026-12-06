# R63 交付报告：空间目标禁用失追与显式恢复

## 基线、工作区与权限状态

- 获准基线 SHA：`b1f4e0f9a0764b2c3a9b80f3c772f5d8331c7e37`（R62 证据提交）。
- 实现提交 SHA：`ba7a9a29e7a7bc06437da0e9f02600e549fbc329`。
- 分支：`codex/upper-limb-game03-r63-target-validity-recovery`。
- 独立工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r63-target-validity-recovery-20261207`。
- 修改前基线、资产 GUID/哈希、归属和治理快照：`baseline-manifest.json`。
- Scheduler 是 `SAFE_STOP`，冻结周期没有启动，未提交 `REVIEW_PENDING`、未合并生产分支。

## 修改与调用链

修改 `BilateralUpperLimbController` 的既有空间目标入口和逐帧跟随路径，不增加控制器或骨骼写入器。`TryReachSpatialTarget` 与 `RefreshActiveIkTarget` 现在共用有效性检查，要求目标 Transform 存在、其 GameObject 在层级中启用，且位置和旋转有限。`Update` 检测目标被禁用时调用 `CancelSpatialTargetFollow`：清除该侧末端 IK 目标和跟随标志，将目标设为当前关节姿态、清零速度/加速度并发出 `InputRejected`。运动帧此时报告无末端/空间目标和 `-1` 距离。重新启用目标不会自动恢复旧命令；调用方须在目标有效后再次显式调用 `TryReachSpatialTarget`。

实现及测试差异保存在 `source.diff`。本轮改动文件：

- `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/BilateralUpperLimbController.cs`
- `Assets/VirtualHand/Tests/PlayMode/UpperLimbR63TargetValidityRecoveryPlayModeTests.cs` 及其 `.meta`

## 保存 Prefab 运行证据

R63 PlayMode 用例在 Unity `2022.3.62f3c1` 中实例化并驱动 `Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab` 与 `Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab`，直接检查保存人体骨骼。数据：`target-validity-recovery-runtime.json`。

| 指标 | 实测 | 判据 |
|---|---:|---|
| 初始 / 恢复 IK 状态 | Converged / Converged | 求解器状态 |
| 目标禁用后的左腕保持漂移 | 0 m | 本测试工程断言 < 1 mm |
| 目标禁用后的右腕漂移 | 0 m | 本测试工程断言 < 1 mm |
| 失追后的末端目标 / 空间目标 | false / false | MotionFrame 输出 |
| 禁用期间目标重接 | 拒绝 | `InputRejected` 可追溯 |
| 恢复时腕与新目标间距 | 77.623 mm | 目标变化明显 |
| 恢复首帧腕位移 | 14.005 mm | 小于间距的一半，无位置瞬移 |
| 恢复至现有 IK 容差 | 4 帧 / 0.0667 游戏秒 | 位置残差 7.451 mm、角度残差 1.040° |
| 使用的 IK 容差 | 10 mm / 4° | 当前运行配置，不是临床阈值 |

恢复用时是 Unity 软件模拟游戏时间，不是传感器或临床失追恢复指标。1 mm 保持漂移阈值仅为本测试的工程断言。

## 定向验证

Unity PlayMode XML 均记录 0 失败：

Unity 导入使用 R61 中同一锁定提交的 PICO XR 包缓存副本，位置仅在本工作树忽略的 `Library/PackageCache`；`Packages/manifest.json` 与 `Packages/packages-lock.json` 未修改。

- R63 禁用、冻结、拒绝及显式恢复：`r63-playmode-tests.xml`，1/1。
- R62 动态目标跟随及删除失追回归：`r62-regression-tests.xml`，2/2。
- R59 输入帧、双侧独立性、无效/乱序输入及恢复回归：`r59-regression-tests.xml`，5/5。
- `git diff --check` 通过。

## 资产与治理审计

- 11 项保护 Prefab、模型、Host、Router、Pose Provider、Aligner 的 SHA-256 与 GUID 均与修改前清单一致。
- `.meta` GUID 总数从 737 增至 738，重复数为 0。
- `Game03-Integration` 保护工作区仍为 HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac`、32 项 dirty；本轮未在该目录操作。
- Blackboard、Scheduler、任务映射和活动工作区审计快照哈希未变化；正式周期未启动。

## 限制与结论

本轮没有生成截图/视频；运行证据来自实际保存 Prefab 的 PlayMode 和 XML/JSON。未连接真实追踪硬件，也未进行真实人体或康复效果验证。实际实现范围仅补齐空间目标禁用时的失追取消及显式重接，不代表完整的上肢运动学/动态控制底座已完成；双侧奇异位姿矩阵、VR/ADL 接入及其他 A4–A6 工作仍待后续。

**进入统一生产版本：否。** `SAFE_STOP` 仍有效，因此没有生产合并或审核网关提交。
