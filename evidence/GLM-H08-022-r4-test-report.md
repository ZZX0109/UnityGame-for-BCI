# GLM-H08-022 r4 — 证据门接入 Host 调用链 + 身份完备性

## 本轮范围（REWORK r4，hb-20261202-1613）

复审四项缺陷逐条修复：

1. **无生产调用方 → 已接线**：`FrameContactAdapter` 新增可选
   `ContactEpisodeEvidenceLogger` 构造重载。启用后 adapter 成为
   `RecordJointEvidence` 与 `EvaluateEligibility` 的**唯一运行时调用链**：
   - 每个被消费的规范帧，先经 `RecordJointEvidence` 把 26 关节
     HasPose/Valid 写入证据（epoch = FrameSegment，seq = FrameSequence，
     与 adapter 自身准入幂等门共用同一身份格），**先于**任何样本到达
     状态机；
   - 每个有效样本在步进前经 `EvaluateEligibility` 探测——非 Eligible
     的样本计入 `EvidenceGatedSamples` 审计计数器、**零状态机变异**
     直接跳过；无效样本（撤销路径）永不被门拦，Cancel 保持存活；
   - `Drain()` 排出的事件（Down/Up/Cancel）全部经 `Record` 进入账本。
   缺参构造保持既有行为不变（`_evidence == null` 全路径旁路）。

2. **缺证据放行 → 已堵**：声明了必需关节但该通道**从未**有帧证据时，
   `EvaluateEligibility` 返回 TrackingLost——没有审计数据不能视作通过。

3. **相同 epoch/seq 覆盖 → 已拒**：`RecordJointEvidence` 在陈旧帧拒绝
   之外新增 `DUPLICATE_FRAME` 类型化拒绝——恒等 (epoch, seq) 的不同
   帧不得改写已审计证据（否则可隐藏 missing 关节）。

4. **CloseEpisode 零重建 → 已保**：闭合账本行时透传
   `DownFrameEpoch`/`DownFrameSequence`，闭合记录保留 Down 帧身份，
   回放 trace 不再归零。

## 测试（25/25 EditMode exit 0）

原 20 项全过，新增 5 项 R4 测试：

| 测试 | 验证 |
| --- | --- |
| R4_ClosedEpisode_PreservesDownFrameIdentity | 闭合后 epoch=5/fseq=77 保留在记录与 trace |
| R4_DuplicateFrameIdentity_CannotOverwriteEvidence | 恒等帧拒绝 + 证据保留 + 资格仍被门控 |
| R4_RequiredJointsNeverAudited_RefuseEligibility | 声明未审计 ⇒ TrackingLost |
| R4_AdapterChain_MissingRequiredJoint_GatesEpisode | 端到端：缺关节帧 0 事件、1 个被门样本；恢复后恰好 1 个 Down |
| R4_AdapterChain_FullEpisode_BindsAndPreservesFrameIdentity | 全链：Down 绑定 (1,2)，Up 闭合保留身份，0 门控 |

回归：`FrameContactAdapterTests` + `FrameContactDifferentialTraceTests`
25/25 exit 0——接线未改变无 logger 时的既有行为。

```
Unity 2022.3.62f3c1 batchmode EditMode
  -testFilter Neuralife.VirtualHand.Tests.GLMH08022Tests
  -testResults evidence/targeted-r4.xml -logFile evidence/targeted-r4.log
```

- targeted-r4.xml SHA-256：
  `10bb7727a141396e57b9a61071f1ccf5ab71c210464794ad83961b8d5d6316a7`
- regression-r4.xml SHA-256：
  `4f6dff3669ad9d97c6ba1cd0717e251716a3330dbdf1d88c2552110fd2514d71`
- 两份日志已脱敏（residual Ait: 0）

## 边界

- 全部合成/回放软件仿真；无参与者、无临床结论、无真机输出
- 证据账本仍 append-only；类型化拒绝（非字符串异常）不变
- 不触碰冻结的 H18 公共载荷与既有状态机语义
