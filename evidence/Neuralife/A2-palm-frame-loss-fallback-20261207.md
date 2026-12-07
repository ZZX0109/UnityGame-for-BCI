# Neuralife A2 跟进：掌面参考系丢失时保留回退值

日期：2026-12-07
状态：隔离算法候选，未运行测试，未验收。

## 精确版本

| 项目 | 版本 |
| --- | --- |
| 生产基线 | ZZX0109/UnityGame-for-BCI @ a0fb6473cadd44de2255b57c502783893540dea2 |
| 候选父提交 | 1581e69ee71584769b8ba265bf5a6dabf378cba1 |
| 本次代码提交 | f7c54262638cf5ca717a7e1c74842b138ecbcc6f |
| 分支 | codex/neuralife-a2-geometry-flexion-20261207 |

## 行为

上一个候选提交补充了 Palm、Wrist 和掌骨点缺失时的参考系估计。若仍无法构造非退化掌面法向量，旧候选会退回无符号夹角；该值不能区分屈曲与展开方向。

本提交让位置屈曲只在掌面参考系有效时写入。参考系不可用时，屈曲、展开和对掌都保留 FillIndependentControls 收到的 fallbackPose；未提供 fallbackPose 时，输出保留其初始化中性值。这样避免用方向不明的变化覆盖现有控制状态。该接口本身不验证 fallbackPose 的来源；调用方需传入上一帧已接受值，后续还需补明确的拒绝/降级诊断。

新增 Editor 合成负例覆盖左右镜像：对食指 MCP 注入 8° 侧向扰动，同时将 Palm 和 Wrist 标记为无效，断言 20 个候选通道均与输入 fallbackPose 完全相同。测试已写入但未执行。

| 文件 | 修改 |
| --- | --- |
| Assets/VirtualHand/Scripts/Runtime/Tracking/HandJointRetargeter.cs | 移除掌面参考系不可用时的无符号屈曲估计；保留回退值。 |
| Assets/VirtualHand/Tests/Editor/HandJointRetargeterChannelTests.cs | 加入左右镜像的掌面参考系失效负例。 |

文件 SHA-256：

| 文件 | SHA-256 |
| --- | --- |
| HandJointRetargeter.cs | 72A8D72481ACB2B5EEBC445402693E4619C41E3C58657E9FEFA997220EF26C72 |
| HandJointRetargeterChannelTests.cs | 7F3A173718C4E836E087BCBB3273D8E8E9E0D7116DFEC06E97A83849EA91A413 |

## 验证与限制

- git diff --cached --check 和提交的 git show --check：通过。
- 管理调度状态仍为 SAFE_STOP；未运行 EditMode、PlayMode、构建或实际 Elena 场景。
- 新负例是未执行的合成 Pose 测试，不是设备丢帧数据或人体测量。
- 本策略通过保留 fallbackPose 降低错误写入，但在掌面参考系不可用期间不能跟随新的有效手指弯曲；API 也没有返回单独的降级状态。后续需要统一输入链提供可观察的有效性/拒绝原因，并通过实际双手场景校准。
- 本候选不构成 A2 验收；旧 FillControls 和公共 Host/Router/Driver 均未修改。
