# Neuralife A2 跟进：逐侧中立姿态重定向校准

日期：2026-12-07
状态：代码候选已提交；定向 EditMode 测试已编写但未运行；不构成 A2 验收。

## 精确版本

| 项目 | 精确版本 |
| --- | --- |
| 生产基线 | `a0fb6473cadd44de2255b57c502783893540dea2` |
| 本次父提交 | `e4adca7293d8ee903e0b85e40708a39f04057949` |
| 本次实现提交 | `3b6f27867fe782049d3ad56da6ffd8068a9bfb6e` |
| 分支 | `codex/neuralife-a2-geometry-flexion-20261207` |

## 功能变化

独立候选此前直接把追踪关节的绝对屈曲角、相邻手指扇形角和拇指对掌角映射到控制值。真实静息姿态本身带有的弯曲或扇形会因此成为持续控制偏置。

`XRHandsPoseProvider` 现在提供逐侧中立姿态采集 API。调用方须先选 `IndependentJointAngles`，再请求某一侧采集；Provider 等待所有 20 个候选通道都可计算，且所有屈曲值低于输入范围的 75%，然后把该帧保存为该侧参考。采集姿态映射为屈曲 0、展开/对掌 0.5。屈曲按参考值至输入满屈曲端点重新归一；中心通道保留当前角度灵敏度，只平移参考偏置。左右侧独立保存，可查询状态、检查已有参考并单独清除。

部分无效帧只变换本帧有效通道；无效通道保留已接受输出并沿用既有恢复渐退。新 source 对象、source 标签或 tracking origin 改变时清除旧参考；若采集正在等待则保留请求，等待新输入完成采集。`LegacyPerFingerCurl` 默认映射未变；没有添加骨骼写入路径或公共 Host/Router/Driver 改动。

| 文件 | 变化 | SHA-256 |
| --- | --- | --- |
| `Assets/VirtualHand/Scripts/Runtime/Tracking/XRHandsPoseProvider.cs` | 增加逐侧采集状态、显式请求/清除 API、输入变化重置和有效通道中立重映射 | `149ED98D9DA7CBB94028C5BA4B6C89E93C31461F1551719B0225F2231B0088F6` |
| `Assets/VirtualHand/Tests/Editor/HandJointRetargeterChannelTests.cs` | 定向用例覆盖不完整帧等待、过度屈曲拒绝、左右参考隔离、参考后屈曲映射、缺失通道保持及清除回退 | `F4941A24070DE541EBF754B095D2C2182A3BAA36EE8C0459A5778341FFEDB4B3` |

## 检查与验证

- `git diff --check`、提交前暂存差异检查、`git show --check`：通过。
- 定向 EditMode 测试：已写入 `Provider_NeutralCaptureWaitsForCompleteOpenPoseAndRebasesPerSide`；**未运行**。正式调度器仍为 `SAFE_STOP`，Blackboard 明确禁止该状态下运行 Unity、EditMode、PlayMode 或构建。
- 本提交没有 EditMode/PlayMode XML、Elena 场景截图或实际运行轨迹。夹具使用软件合成的 `PublicJointSample`，不代表光学设备输入或真人测量。

## 限制

1. 参考值只在当前 Provider 实例内存中保存；实例重建后须重新采集。调用方必须显式提示用户摆出放松、接近伸展的手型，并等待 `Captured` 状态。
2. 采集把输入中立帧映射到现有控制中立值，尚未以真实 Elena 左右 Prefab 验证该目标姿态、各局部旋转轴、拇指对掌轨迹或蒙皮视觉效果。
3. source/input-origin 改变会使参考失效；目前没有设备 ID 到校准记录的持久化契约。
4. `com.unity.xr.hands` 仍未接入当前固定生产基线；本次只完善既有注入帧→重定向→已验证控制 sink 的软件候选路径，不宣称真实光学接入。
