# R71 交付报告：保存 Game03 骨骼的 FK 与双侧运行闭合

## 基线、归属与提交

- 独立工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r71-kinematic-closure-20261207`
- 分支：`codex/upper-limb-game03-r71-kinematic-closure`
- R71 测试与证据提交：`e071471b59773003250a9bf7ba767df7603ade71`
- 测试提交前的工作树 HEAD：`6c826615bacd310974adb9d02350fd5ceb40f12c`
- 可复用运行时实现：R70 `b678eb45803572d791558203b8dc2f25ca69747a`
- 固定参考：UnityGame R20 `a0fb6473cadd44de2255b57c502783893540dea2`；Game03 干净修复基线 `50a69610f9e31c1f588e11db49360a1c883a38ef`
- 修改前资产 GUID、受保护文件哈希和归属：[baseline manifest](baseline-manifest.json)

本轮新增两个测试文件及其 `.meta`、EditMode/PlayMode XML、逐帧 JSON、Unity 日志和玩家视角截图。没有修改运行时、Game03 保存场景、人体 Prefab、Elena 手部 Prefab、BindPose、蒙皮、Host 或 Router。R71 测试源码差异可从提交 `e071471b59773003250a9bf7ba767df7603ade71` 精确复现。

- [测试源码与 `.meta` 完整补丁](source.diff)

R71 清单记录的 20 个受保护文件 SHA-256 全部匹配。`Game03-Integration` 仍为 HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac`，保留原有 32 个脏路径；本轮对该工作区只读。

## EditMode：保存 Game03 FullBody Prefab 的双侧 FK 闭合

测试 `SavedGame03RigClosesForwardKinematicsAcrossBilateralJointExcitations` 实例化 `Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab`，分别对左右两侧 10 个关节通道施加激励，再读取现有 `FullBodyPoseController` 实际驱动的上臂、肘和腕 Transform。每个样本对照 FK 结果、骨段长度、四元数旋转、对侧非目标关节漂移和有限值。

- [EditMode XML](r71-editmode.xml)：1/1 Passed；20 个请求样本、20 个测量、0 个跳过。
- 最大肩/肘/腕位置误差：`3.21e-7 m`。
- 最大上臂/前臂长度误差：`1.35e-7 m`；最大四元数角度误差 `0°`；对侧手臂位置漂移 `0 m`。
- [测量 JSON](fk-rig-closure-editmode.json)。

## PlayMode：StreetCrossing 场景中的双侧动态运行闭合

测试 `RuntimeBilateralMotionClosesAgainstActualGame03Bones` 加载保存的 `StreetCrossingScene`，通过既有 `StreetCrossingFullBodyBinding`、R70 `BilateralUpperLimbRuntimeInstaller` 和 `BilateralUpperLimbController` 驱动原有 `FullBodyPoseController`。先独立移动左臂、再独立移动右臂、最后双侧同步移动；每帧将运行时 motion frame 与实际上臂、肘、腕 Transform 比较，并检查骨长、姿态稳定、速度/加速度界限、双侧手部路由和第一人称玩家相机画面。

- [PlayMode XML](r71-playmode.xml)：1/1 Passed；初始和最终两次回执都保留。
- 左/右各采集 120 个有效 motion frame，无缺少 FK 参考帧；左右独立腕目标位移分别 `0.524 m` 和 `0.506 m`。
- 单侧驱动期间，对侧腕漂移分别 `0 m` 和 `0.045 mm`。
- 最大肩/肘/腕位置误差 `1.16e-6 m`；最大骨长误差 `9.39e-7 m`；最大旋转误差 `0°`。
- 最大观测速度/加速度分别约 `192°/s`、`720°/s²`，并通过该控制器已配置的速度和加速度上限断言。
- 第一人称玩家相机实际画面：[R71 截图](visuals/upper-limb-fk-rig-closure.png)。
- [逐帧运行 JSON](runtime-closure-playmode.json)。

本轮用到的软件容差来自已存在的 R58 软件 FK/pole 集成容差（1mm）、R58 骨长检查（0.5mm）及四元数数值检查（0.01°）。这些是软件工程回归基准，不是临床阈值。运行输入由软件测试控制器产生；结果不代表真实人体动作或康复效果。

## 调用链、失败边界与结论

调用链为：保存的 `StreetCrossingScene` → Game03 的 `StreetCrossingFullBodyBinding` → 唯一的 `FullBodyPoseController` 与 R70 通用运行时 → 单一 `UpperLimbHandPoseProvider` → 现有 `HandInputRouter`，并由同一控制器按实际骨骼 Transform 回读姿态。R71 没有增加第二套 Host、Router 或骨骼写入器。

当前目录中 R71 初始与最终 EditMode/PlayMode XML 均为 Passed，没有失败测试回执。主要未完成项仍是 A6 的可交互目标到达、抓取准备、ADL/VR 任务场景，完整坐/站转换与全矩阵运行验证，以及真实 HID/PICO/OpenXR/EEG/EMG/动捕输入适配。此轮闭合结果不能代替这些验收。

R71 基线 Blackboard v3266 将方向标为 `CURRENT_DEVELOPMENT_FOCUS`，调度器为 `SAFE_STOP`；H06-103、104、110、111 状态为 `ACCEPTED`。本轮未写管理状态、未启动正式周期、未合并生产分支、未提交 `REVIEW_PENDING`。

**结论：R71 是保存 Game03 骨骼上的 FK 与运行时闭合验证增量，不代表完整上肢底座已完成，也不能进入统一生产版本。**
