# A6 逐帧运动质量轨迹覆盖审查

- 审查日期：2026-12-08
- 生产基线：`a0fb6473cadd44de2255b57c502783893540dea2`
- 候选分支：[`codex/neuralife-a6-frame-trace-20261208`](https://github.com/ZZX0109/UnityGame-for-BCI/tree/codex/neuralife-a6-frame-trace-20261208) @ `864b1f8996e290ec7d01e6421c2ad177d207cdc3`
- 结论：该候选包含较完整的逐帧软件诊断实现，但仍未覆盖 IK/指尖误差与通用关节旋转误差；候选本身没有随附可对应的 PlayMode XML 或运行轨迹，因此不能判为 A6 完成。

候选分支与固定生产 SHA 的 merge-base 是 `a0fb6473cadd44de2255b57c502783893540dea2`。本次只读检查涉及[逐帧轨迹实现](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a6-frame-trace-20261208/Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandMotionTrace.cs)、[EditMode 测试源码](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a6-frame-trace-20261208/Assets/VirtualHand/Tests/AnatomicalHandResponseLabTests.cs)与[PlayMode 测试源码](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a6-frame-trace-20261208/Assets/VirtualHand/Tests/PlayMode/AnatomicalHandResponseLabPlayModeTests.cs)。分支头远端可达，但其代码尚未进入固定生产提交。本审查没有运行测试或 Unity。

## 指标覆盖

| 目标指标 | 候选现状 | 坐标、单位与分母限制 |
| --- | --- | --- |
| 26 关节有效率 | 有。`trackedJointValidityRatio` 对官方 joint ID 1–26 计数。 | 分母固定 26；来源为重定向前 `XRHandsPoseProvider.GetFrame`。关节位置保留 tracking-origin-local 原值，但 `ITrackedJointSource` 没声明长度单位。 |
| 20 通道控制误差 | 有。逐帧比较 `composedControls20` 与 `appliedControls20`。 | 归一化控制量；分母为有限配对通道，最多 20；测量层是 Router composition 到 Driver 输出。 |
| 指尖位置误差 | 缺失。候选明确将 fingertip target/residual 列为 unavailable。 | 无目标/实际指尖配对值、坐标系、单位和可达状态。 |
| 关节旋转误差 | 部分。可记录 wrist 旋转残差，也计算目标/非目标骨骼相对轨迹起点的旋转变化。 | wrist 误差仅限坐标与来源相符的 MANUAL/哈希 Replay 样本，单位度；普通骨骼 delta 不是目标姿态与实际姿态之间的误差。 |
| Synergy 控制误差 | 部分。有 MANUAL_SYNERGY 解码值到 Driver 输出的 RMS 误差，并记 basis rank、系数和 SHA。 | 归一化控制量；分母为有限配对通道，最多 20；只对该诊断实验的授权 MANUAL Synergy lane 有效。 |
| 非目标关节位移 | 部分。逐帧保存骨骼 local/world positions，并统计非目标骨骼 local rotation delta。 | 位置以 Unity units 表示；现有 RMS 汇总是角度变化，不是位置位移统计。 |
| 控制延迟 | 不等价覆盖。Replay 提交迟到与双侧路由迟到有记录。 | 单位秒、使用同一 Unity 进程单调时钟；是 scheduler-to-submit/route，不是传感器 timestamp 到骨骼输出的输入延迟。源与观测时钟未声明共享，因此候选拒绝计算该延迟。 |
| 抖动 | 有代理量。保存控制速率的离散二阶差分。 | 单位 normalized control/s²；至少三帧且需连续同源 epoch；不是频域手震或人体运动抖动测量。 |
| 失追恢复时间 | 有。记录失追窗口结束后到下一帧 fresh typed payload 的观察时长。 | 单位秒；分母是恢复事件；以 realtime clock 计时，受帧轮询间隔限制。 |
| 双侧串扰 | 有条件覆盖。读取对侧映射骨骼的 local rotation delta RMS，或整手路径。 | 单位度；分母为有效映射骨骼。仅在单侧 MANUAL/Replay revision 更新且对侧 source/epoch/revision 保持不变时有效。 |
| IK 成功率/不可达率 | 缺失。候选明确声明没有 IK reachable/unreachable 状态。 | 缺目标计数、拒绝原因、成功/失败分母及实际残差。 |

## 来源与证据边界

候选记录 source/provenance、epoch、revision、source timestamp 和 freshness；原始 source sequence 只有在可选 `ITrackedJointSequenceSource` 提供时才有值，不会把 Router revision 冒充为设备 sequence。原始追踪旋转为 XYZW；骨骼局部旋转误差为角度；控制量为归一化值。追踪位置的源单位未声明，故不得把它们直接当米。

trace bundle 将证据等级标为 `SOFTWARE_ELENA_SCENE`，并声明不是光学设备、人体、患者或临床测量。候选分支有测试源码，但其 `evidence` 目录中未发现可对应本候选的 PlayMode XML 或 motion trace；因此代码声明的覆盖不等于测试已运行，也不证明实际双手骨骼响应。

## 后续必要工作

1. 在稳定的 IK provider/诊断接口可用后，保存十个目标、实际指尖位置、逐目标米制残差、可达/拒绝状态和明确分母。
2. 增加可比较的目标关节姿态与实际局部姿态误差；保留现有 `rotation delta`，不要把它改称姿态误差。
3. 对非目标骨骼位置变化给出显式米制统计，或在轨迹导出器中提供可复算的基线差分规则。
4. 如需报告设备到骨骼的真实输入延迟，必须由来源声明可比较的时钟域或提供同一时钟下的采集时间；Replay schedule lateness 只能单独命名。
5. 取得新的正式开发周期后，运行指定 EditMode/PlayMode 和实际 Elena 双手场景；保存左右单通道、非目标、失追、不可达负例轨迹及 SHA256，再据结果评审候选是否接入统一运行时。


## 相关轨迹质量候选补充

另有独立 H17-133 实际指关节轨迹质量候选处于 REWORK；r4 虽随附 8/8 PlayMode XML，但评分时间窗/平滑度尺度及完整计分状态尚未通过复核。精确 SHA、证据哈希和后续验收要求见 [H17-133 r4 补充复核](A6-H17-133-r4-quality-review-20261208.md)。该候选不关闭 A6 的 IK/指尖残差等缺口。
