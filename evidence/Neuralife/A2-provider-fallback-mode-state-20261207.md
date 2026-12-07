# Neuralife A2 跟进：Provider 的回退状态与映射模式

日期：2026-12-07
状态：隔离候选，未运行测试，未验收。

## 精确版本

| 项目 | 版本 |
| --- | --- |
| 生产基线 | ZZX0109/UnityGame-for-BCI @ a0fb6473cadd44de2255b57c502783893540dea2 |
| 候选父提交 | 0f19a318345dba3930bedc9ac695423ef9003080 |
| 本次代码提交 | 1ace819843a2a934f83e23fb07aa2b43115d87dd |
| 分支 | codex/neuralife-a2-geometry-flexion-20261207 |

## 问题与修正

Provider 的直接 typed-payload 入口在无外部 source 时总把 fallback 设为 null。连续提交的部分有效帧因此会把未测通道重置到零/中性，而不是沿用前一个已接受状态。简单复用旧 20 通道数组也不安全：Legacy 和 Independent 对居中展开通道的语义不同。

现在直接入口只在本侧已有有效控制值时考虑回退；外部 source 入口仍依据该侧是否已有已接受时间戳。两条路径都只在上一控制值由同一 RetargetingMode 生成时复用。发生模式切换时，新模式以自己的初始中性值处理未测通道，避免把 Legacy 数值当作 Independent 值。每侧记录最近成功输出的控制模式；输入拒绝和 source 复位仍使当前输出无效，不会重写 last-controls 缓冲。

Provider 级 Editor 用例覆盖：Independent 模式下完整输入建立非零食指 PIP 后，Wrist/Palm 无效的同模式帧保留全部 20 个值；以及从 Legacy 切换到 Independent 后，部分输入使用 Independent 的中性值，不继承旧模式回退值。

| 文件 | 修改 |
| --- | --- |
| Assets/VirtualHand/Scripts/Runtime/Tracking/XRHandsPoseProvider.cs | 按本侧是否有已接受帧以及模式是否相同，选择 last-controls fallback。 |
| Assets/VirtualHand/Tests/JointLayoutBridgeTests.cs | 增加 typed-payload 状态连续性和模式切换负例。 |

文件 SHA-256：

| 文件 | SHA-256 |
| --- | --- |
| XRHandsPoseProvider.cs | E6E7DB8FE1F45D5CBBE268B56C335882F1E5797B61588A5F96E4990D4D1ABDDC |
| JointLayoutBridgeTests.cs | 59380C6AE844CD4C3BA67707CB225EFD50B3514C43E0BD66E132A8E56819DF09 |

## 检查与限制

- git diff --cached --check 和提交的 git show --check：通过。
- 当前管理调度状态为 SAFE_STOP；未运行 EditMode、PlayMode、构建或实际 Elena 场景。
- 新增用例是未执行的合成关节输入，不是设备/人体数据。
- 直接 typed-payload API 没有帧时间戳；本补丁只能依据“上一次直接提交是否有效”决定是否回退，尚无基于时间的陈旧状态过期。外部 source 路径使用 stream 的已接受时间戳及既有 timeout。
- 本补丁不修改 Host、Router、Driver，也不合并生产分支；A2 仍未验收。
