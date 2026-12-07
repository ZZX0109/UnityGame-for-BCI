# Neuralife A2 跟进：基于关节位置的逐关节屈曲

日期：2026-12-07  
状态：**算法候选，尚未验证或验收**。本次修改只调整 A2 独立候选的屈曲测量，并更新测试输入。SAFE_STOP 期间没有运行 Unity 测试；本记录不把父提交的 XML 或回放轨迹当成本提交的验证结果。

## 精确版本

| 项目 | 精确版本 |
| --- | --- |
| 生产基线 | `ZZX0109/UnityGame-for-BCI` `a0fb6473cadd44de2255b57c502783893540dea2` |
| A2 候选父提交 | `48cbfc1a76da440c8b58ec41e2a9e7c8106bf73c` |
| 本次实现提交 | `7ff5e37765e86c82943274c265e80c0fcde7bd72` |
| 工作分支 | `codex/neuralife-a2-geometry-flexion-20261207` |

完整的 A1/A2 既有映射、基线回归及早期验证记录见 [A2-retargeting-progress-20261207.md](A2-retargeting-progress-20261207.md)。该报告中的测试结果属于其记录的旧提交，不代表本次跟进代码已通过测试。

## 变更

候选模式现在从每个目标关节的前后关节位置构造两段骨方向，再估算两段之间的弯折角。掌面参考框架可用时，算法按估计屈曲轴计算有符号角、去掉沿屈曲轴的横向分量，并把反向弯折截为零；掌面框架不可用时，退回无符号的几何夹角。默认最大屈曲角仍为 90°，归一化到 0..1。控制通道布局未变：拇指屈曲 0–2，食/中/无名/小指屈曲分别为 4–6、8–10、12–14、16–18；对掌和展开通道仍由原候选逻辑处理。

| 文件 | 修改 |
| --- | --- |
| `Assets/VirtualHand/Scripts/Runtime/Tracking/HandJointRetargeter.cs` | 候选屈曲从绝对关节朝向比较改为相邻关节位置的段角估算；生产 `FillControls` 未改。 |
| `Assets/VirtualHand/Tests/Editor/HandJointRetargeterChannelTests.cs` | 逐通道合成位置弯曲覆盖左右镜像；弯曲刺激后清空所有旋转，确认测量来自位置；添加仅旋转不变形和反方向弯折用例。 |
| `Assets/VirtualHand/Tests/PlayMode/R12FirstPersonRuntimeTests.cs` | Provider/Router 集成夹具改为注入位置弯曲，关节旋转保持单位旋转；双手仍在同一个既有输入链中分别刺激食指和中指。 |

源文件 SHA-256（工作树原始字节）：

| 文件 | SHA-256 |
| --- | --- |
| `HandJointRetargeter.cs` | `9e6180a1e5926bce5aeb7c57c97ca5e54bcc0effb85ea0946120e3ff8e98d014` |
| `HandJointRetargeterChannelTests.cs` | `91ac8ca72e648343b8e6226aca4ea33571941214bc7f311fd047a0c43368eb25` |
| `R12FirstPersonRuntimeTests.cs` | `7489e99e81f44774f5110267e5dcd3284437ee5d9519b58bd15f0779c1364db5` |

没有修改 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter`、`HandRigDriver`，也没有增加第二条骨骼写入链。独立候选保持显式 opt-in；生产默认仍是旧映射。

## 检查与证据状态

- `git show --check 7ff5e37765e86c82943274c265e80c0fcde7bd72`：通过，未发现空白错误。
- EditMode、PlayMode、完整回归：**未运行**（当前 SAFE_STOP）。
- 本提交对应的测试 XML、实际运行轨迹和测试结果 SHA256：**尚无**。父提交已有 XML/NDJSON 不适用于本提交。
- PlayMode 测试仍使用 Unity 合成输入和 Elena Prefab 骨骼；它不是光学设备、真人或真实人体测量证据。

## 限制与后续验收

1. 掌面框架不可用时，无符号夹角无法区分正屈曲与反向过伸；该回退只用于保持几何可用性，仍需以完整追踪和左右手实测确定处理策略。
2. 屈曲轴、正负号、最大角和 Elena 实际骨骼局部轴尚未用真实左右手场景校准；本候选尚未证明指尖残差或非目标关节位移改善。
3. 需要在 SAFE_STOP 解除后运行对应 EditMode、R12 PlayMode 及完整 PlayMode 回归，保存本提交的 XML 和轨迹，再进行实际 Elena 场景及真实追踪验证。
4. 本跟进不构成 A2 验收；Synergy、多指 IK、腕部空间姿态、真实光学接入及运动质量指标仍待完成。
