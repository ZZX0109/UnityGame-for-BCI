# Neuralife A2 跟进：Provider 内保留追踪源帧身份

日期：2026-12-07
状态：隔离候选，未运行 Unity 测试，未验收。

版本修订：经共享文件所有权复核，候选分支以原代码父提交重新整理；最终候选树不修改 H03 共享 seam 或共享 `HandTrackingFrame`。远端分支更新使用精确 lease，避免覆盖他人后续提交。

## 精确版本

| 项目 | 版本 |
| --- | --- |
| 生产基线 | `ZZX0109/UnityGame-for-BCI` @ `a0fb6473cadd44de2255b57c502783893540dea2` |
| 本次代码父提交 | `1030c3d25e2929a211a92e9195f7a2f1ea240988` |
| 本次代码提交 | `837eee3bad4e20a134afbc79e94d649bc1ea622c` |
| 分支 | `codex/neuralife-a2-geometry-flexion-20261207` |

## 变更

A2 的 `XRHandsPoseProvider.cs` 增加 provider 范围的 `ITrackedJointSequenceSource` 可选接口与 `TrackedSourceFrameIdentity` 接受帧旁路快照。快照保留逐手 hand、来源标签、tracking origin、来源 epoch、来源 sequence、timestamp、provenance、有效状态和 Provider 本地 revision。Provider revision 明确独立于来源 sequence；没有来源 sequence 的旧 source 不会被伪造序号补齐。

同一来源 epoch 中，重复、倒退、缺失或负数 sequence 不会被接受。坏帧或超时清理接受状态时仍保留同一 epoch 的序号水位；来源 epoch、来源/追踪原点变化或 source attachment 改变才清理水位。measured 分类只对可信 source attachment、device 来源以及非负 epoch/sequence 的已接受身份开放。

按共享文件所有权登记，本次候选没有修改 `ITrackedJointSource.cs`、`TrackedJointSample.cs`、`HandTrackingFrame.cs`、Host、Router 或 Driver。来源身份由 `XRHandsPoseProvider.TryGetAcceptedSourceFrameIdentity` 旁路读取，不嵌入共享 `HandTrackingFrame`；因此 Router/Host 路由输出尚不能直接导出此来源 sequence，仍需集成所有者批准后统一暴露。

新增的 Unity 测试源码覆盖：左右手独立身份、来源字段与 timestamp 保留、重复和缺失序号拒绝、缺失后旧序号拒绝、epoch 改变后序号重启，以及 measured 身份缺失/异常负例。输入是合成夹具。

## 文件差异与 SHA-256

| 文件 | 变更 | SHA-256 |
| --- | --- | --- |
| `Assets/VirtualHand/Scripts/Runtime/Tracking/XRHandsPoseProvider.cs` | Provider 范围的可选序号接口、接受帧身份快照、水位和 measured 元数据校验 | `5B94DF0ADB2C73634C66782AE60F310A191E92BA0FB67327640450C1BF974C8C` |
| `Assets/VirtualHand/Tests/JointLayoutBridgeTests.cs` | 新增身份、单调性和负例测试源码 | `428506B7E90063C2C873422D99CB969F6BBE57538CACF0D34F221DEC36F5D703` |

## 检查与限制

- 共享文件所有权复核后，候选 tip 保留的差异仅涉及上述 Provider 与测试文件；共享 seam 文件没有差异。
- `git diff --check` 与提交前 `git diff --cached --check`：通过。
- `C:\Users\Ait\Desktop\Neuralife\ops\virtual-hand-dev\state\scheduler.json` 记录状态为 `SAFE_STOP`，周期已于 2026-12-03 结束，loop PID/session 均为空。因此没有运行 EditMode、PlayMode、构建或实际 Elena 场景，本次没有新的 EditMode/PlayMode XML。
- 新增测试尚未执行，不能视为通过；合成输入不是光学追踪或真人测量。
- source 未实现 provider 范围的序号接口时，sequence 保持未知，measured 身份不成立。`HandTrackingFrame` 和 Router/Host 目前不带此旁路身份，尚未完成端到端 source sequence 路由。
- 尚未验证真实 Elena 双手骨骼、实际设备的序号/epoch 语义、失追恢复时间或双侧串扰；A2 仍未验收。
