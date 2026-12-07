# Neuralife A2 跟进：逐通道有效性与部分失追恢复

日期：2026-12-07  
状态：代码已提交并推送；新增 Unity 定向测试待运行；不构成 A2 验收。

## 精确版本

| 项目 | SHA |
| --- | --- |
| 生产基线 | `a0fb6473cadd44de2255b57c502783893540dea2` |
| 本次变更父提交 | `f6dbcc25e37c633a925df87d9d7b8fab197d4957` |
| 逐通道有效性提交 | `8f3b684a903e4a3da0dbd06d423195a2a6682c4d` |
| 通道恢复提交 | `9502b3e5b7fee17ee1793912fbd6d992a8b2e373` |
| 工作分支 | `codex/neuralife-a2-geometry-flexion-20261207` |

## 变更

- `HandJointRetargeter.FillIndependentControlsWithValidity` 逐通道报告本帧是否能从有效关节位置几何计算该控制值。保留的 fallback 值仍可驱动姿态，但对应有效位为 false。原 `FillIndependentControls` API 委托给同一实现，输出数值逻辑保持一致。
- `XRHandsPoseProvider.TryGetRetargetedChannelValidity` 按左右侧分别返回掩码，只对 `IndependentJointAngles` 模式提供。掩码表示本帧几何可计算性，不代替输入源身份、设备追踪有效性或真人测量来源。
- 独立模式中的通道连续缺失时，provider 前 `maxMissingFrames` 个已接受帧保持最后控制值；之后在同样数量的已接受帧内线性回到中立值。屈曲中立值为 0，展开与拇指对掌中立值为 0.5。恢复有效输入后立即使用新测量值并清除该通道的恢复计数。左右两侧的掩码、计数和释放起点分别保存。
- 新增用例覆盖缺失 IndexDistal 时 PIP/DIP 掩码为无效、缺失值保持后渐退、有效点恢复及左右侧相互独立。

## 文件与 SHA-256

哈希按工作树原始字节计算：

| 文件 | SHA-256 |
| --- | --- |
| `Assets/VirtualHand/Scripts/Runtime/Tracking/HandJointRetargeter.cs` | `4DE84F915DD079652E9215EADE2DA39D2AAD1649AFC40D3762C65903E8AF32ED` |
| `Assets/VirtualHand/Scripts/Runtime/Tracking/XRHandsPoseProvider.cs` | `769DEC4F9E3FB5B5DBAAEB0FF5CB6A4C1EE23F5321788792319DCDE9AF324C30` |
| `Assets/VirtualHand/Tests/Editor/HandJointRetargeterChannelTests.cs` | `33AA0653E9E7D5BAA47E774523526F889D58D651BBE324451A84977D20333D22` |
| `Assets/VirtualHand/Tests/JointLayoutBridgeTests.cs` | `89B8C27443BC376408EBD12B348A30754A137AFC517555172541F445CE4A5BD4` |

## 检查与限制

- `git diff --check`、`git show --check 8f3b684a...`、`git show --check 9502b3e5...`：通过。
- EditMode/PlayMode 测试：**未运行**。管理调度仍为 `SAFE_STOP`，本次没有 Unity 测试 XML或真实 Elena 场景运行结果。
- 恢复窗口按已接受帧数计，不按秒计；无新帧和整手丢失不增加此通道计数，整手生命周期仍由现有 source segment/Router 链处理。实际设备帧率变化会改变释放耗时，后续需用 source timestamp 校准恢复时间。
- 掩码和衰减目前仅适用于独立关节候选模式；旧 legacy 模式的逐通道有效性尚未暴露。合成定向用例不能证明光学设备或真人运动表现。
- 未修改 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter` 或 `HandRigDriver`，没有增加第二条骨骼写入链。
