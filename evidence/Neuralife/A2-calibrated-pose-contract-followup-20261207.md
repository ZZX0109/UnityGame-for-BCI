# Neuralife A2 跟进：校准 20 通道写入契约

日期：2026-12-07  
状态：代码已提交并推送；定向 Unity 测试待运行；不构成 A2 验收。

## 精确版本

| 项目 | SHA |
| --- | --- |
| 生产基线 | `a0fb6473cadd44de2255b57c502783893540dea2` |
| 本次变更父提交 | `a1714603897b84c4baeae5966168aa0257b95317` |
| 本次实现提交 | `6255291d034b0c804e7ef1400c652ca9c9d7f43a` |
| 工作分支 | `codex/neuralife-a2-geometry-flexion-20261207` |

## 变更

此前 `SetCalibratedPose` 只检查数组长度；非法手侧会被当作右手，NaN、Infinity 或超出归一化范围的控制值会写进目标数组。本次在 `XRHandsPoseProvider` 增加 `TrySetCalibratedPose` 和 `CalibratedPoseWriteStatus`：

- 明确拒绝无效手侧、非 20 长度数组、非有限值以及不在 `[0,1]` 的通道；状态枚举分别返回具体原因。
- 只有整组输入通过校验才复制到目标，拒绝时保留此前有效目标。
- 保留旧 `SetCalibratedPose` 作为兼容包装器；需要拒绝原因的调用方应使用 `TrySetCalibratedPose`。
- Provider 的重定向输出统一经过新入口；输出不合约时该侧 payload/control 有效标记失效。查询接口也拒绝非法手侧，避免非法枚举别名到右手缓存。

涉及文件：

| 文件 | 变更 |
| --- | --- |
| `Assets/VirtualHand/Scripts/Runtime/Tracking/XRHandsPoseProvider.cs` | 增加带原因的原子校验写入 API，并将双侧重定向写入接入该校验。 |
| `Assets/VirtualHand/Tests/JointLayoutBridgeTests.cs` | 增加非法侧/长度、NaN、超范围和拒绝后目标不变的定向用例。 |

源文件 SHA-256（工作树原始字节）：

| 文件 | SHA-256 |
| --- | --- |
| `XRHandsPoseProvider.cs` | `63AFBFB5E7758A8B7D8236CE48F24C7B14DE55249CF9EADBC966C9742493271E` |
| `JointLayoutBridgeTests.cs` | `918138811E8BABFAC57ACAF7A1CFCF5236C8FE36E0018D38FF2A8B019EA1CA90` |

## 检查与限制

- `git diff --check` 与提交后的 `git show --check`：通过。
- 新增 Unity EditMode 测试：**未运行**。当前管理调度仍为 `SAFE_STOP`，没有启动 Unity 测试或其他运行时任务；因此本提交没有对应的 EditMode XML。
- 本次没有修改 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter` 或 `HandRigDriver`，也没有增加骨骼写入路径。
- 这项改动只保证 20 通道目标写入合约；它不证明 Elena 实际骨骼响应、通道轴向/角度校准、真实光学输入或真人运动效果。独立关节重定向仍是 opt-in 候选，需恢复运行门禁后执行定向测试及实际 Elena 场景验证。
