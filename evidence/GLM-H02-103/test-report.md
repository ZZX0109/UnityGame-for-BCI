# GLM-H02-103 — 四指 DIP 独立屈伸的可配置推断回退

## 交付（v2 spec steps 逐条）

1. **基线确认**：worktree @d8dc86e（含已验收 H01-102 rework 2），
   Elena 双侧控制路径与 R18 20-control 契约原样保留。
2. **稀疏推断**：`Assets/VirtualHand/Scripts/Runtime/Control/DipFlexionFallback.cs`
   - 冻结 4 组 PIP/DIP 对（5/6、9/10、13/14、17/18，取自 HandJointLab
     控制标签）；
   - 输入必须是调用方已准入的 **Measurement** 类层（provenance 校验，
     inference/assistance/prediction 不提升）；
   - 仅对「使能对 + PIP 已测且有限 + DIP 显式缺失」发射
     `DIP = clamp01(PIP × ratio)`，层名带侧别与 epoch
     （`DipFallback/Left/e7`），provenance = Inference，
     SupportedDofs = Flexion，authority = 10（低于测量）；
   - **已测 DIP 永远优先**（`dip_observed_respected`）；PIP 缺失跳过
     （`pip_absent_skipped`）；已测掩码通道非有限 → `InvalidInput`；
   - **默认全禁用**（`CreateDisabled`）；配置长度错误/比率非有限或出界
     → fail-closed `InvalidConfig`（每次调用都重新校验，配置变更不能
     把旧发射值重分类为测量）；
   - 确定性：同输入同输出（层名/值/注记逐字段相等）。
3. **隔离 Unity 验证**：`ComposerToDriver_FallbackValueDrivesRealBone`
   用冻结 Elena prefab 的真实 HandRigDriver——测量层(PIP=1.0, DIP 缺失)
   + 推断层经既有 `JointCommandComposer.Compose(dt:0.02)` 组合，推断层
   赢得通道 6，再经既有 `SetControls` 驱动，实际 index DIP 骨
   localRotation 变化 >2°。生产场景零改动。
4. **恢复语义**：测量 DIP 恢复后推断立即停止且不发新层（`Recovery`
   测试钉死）。

## 测试（11/11 EditMode exit 0）

| 测试 | 覆盖 |
| --- | --- |
| MissingDip_WithEnabledPair_EmitsInferenceLayer | 稀疏发射 + 值 + provenance/DOF/层名 |
| MeasuredDip_IsRespected_NeverOverridden | 已测 DIP 优先 |
| DefaultInstance_IsFullyDisabled | 默认禁用 |
| InvalidRatio_FailsClosed_Typed | NaN/∞/负/超 1 fail-closed |
| WrongConfigLength_FailsClosed | 配置长度校验 |
| NullLayer_AndNonMeasurementProvenance_AreTypedRefusals | 无提升 |
| NonFiniteMaskedChannel_IsTypedInvalidInput | 非有限输入 |
| PipAbsent_SkipsPair_Typed | PIP 缺失跳过 |
| Recovery_MeasuredDipResume_StopsInference | 恢复语义 |
| Determinism_SameInputs_SameResult | 确定性 |
| ComposerToDriver_FallbackValueDrivesRealBone | composer→SetControls→真骨 |

```
Unity 2022.3.62f3c1 batchmode EditMode
  -testFilter Neuralife.VirtualHand.Tests.GLMH02103Tests
  -testResults evidence/targeted.xml -logFile evidence/targeted.log
```

- 退出码 0；11/11 passed / 0 failed
- targeted.xml SHA-256：af84e1130ffb24bf8911e97e566e39996eeb04d87e7a49714718fbaf7651db64
- 日志已脱敏（residual Ait: 0）

## 边界

- 无几何/来源子串/预测输入的资格推断；无权限提升；无接触事件
- 仅任务自有文件（DipFlexionFallback.cs + 测试）；共享源零编辑
- 全部合成/软件 fixture；无设备/患者/临床性能声明

## r2（hb-20261202-2119 复审逐点）

1. **无效身份拒绝**：未知/缺失 side label 与 epoch<=0 现返回类型化
   `InvalidInput` 且**不发层**（此前 epoch=0 / 未知侧仍产出带掩码的
   DIP 推断层）。新增 `R5_UnknownSideAndEpochZero_AreTypedRefusals`。
2. **四对映射冻结**：公共 `Pairs` 数组被外部改写（复审攻击：DIP6→MCP4）
   由 `TryBuildLayer` 对原始副本逐项核对，失配即 fail-closed
   `InvalidConfig`。新增 `R5_MutatedPublicPairsArray_FailsClosed`。
3. **双手 2×4 真实 Elena 骨骼**：`R5_BothHands_2x4_RealElenaBones_NoCrosstalk`
   同时驱动 ElenaHand_R 与 ElenaHand_L 冻结 prefab——每只手 4 根 DIP 骨
   （index/middle/ring/pinky _03）全部 >2° 实际位移，掩码恰为 4 个 DIP
   通道。
4. **串扰验证（控制契约层）**：measurement-only 与
   measurement+inference 两次全新 Compose 逐通道对照，唯一差异必须且
   只能是 4 个 DIP 通道（亚 1e-3 抖动为投影器单步时间整固；骨级 PIP
   对照刻意不用——驱动器掌聚合权重（-3）本就按设计混合全部 curl
   控制量，属 rig 运动学而非适配器串扰）。
5. **证据目录与脱敏**：结果与 Unity XML/日志收在任务专属
   `evidence/GLM-H02-103/`；日志无个人数据（residual Ait: 0）。

**运行**：14/14 passed / 0 failed，exit 0
（unity-results.xml SHA-256
39411ad94e79866b7618bbef827df40cd7ffb7598cec6d6e2a1c7753b1504a6c（脱敏后））。
原 11 例全部保留且绿。

## r3（hb-20261203 复审逐点）

1. **公共表不可变（构造级）**：`Pairs` 改为 `IReadOnlyList<int>` 只读视图
   （`Array.AsReadOnly` 包装私有数组），外部**无法**写入 —— 旧"检测到
   变异后永久拒绝"路径退役（无外部可变副本可检测）。新测试断言公共
   面不是 `int[]`、修改分离副本不影响适配器、冻结表内容恒为
   5/6, 9/10, 13/14, 17/18。
2. **骨级无串扰证明**（替代仅控制槽对照）：先
   `SetControls(measOnly.Controls)` 快照两手各 8 根非目标 MCP/PIP 骨
   （index/middle/ring/pinky 的 `_01` 与 `_02`）的 localRotation，再
   `SetControls(完整组合)`，逐骨断言角度差 <0.01° —— 直接比较实际
   Elena 刚体输出，驱动器自身聚合无法隐藏串扰通道。每只手 4 根目标
   DIP 的实测角度为 40.8384°、34.9256°、33.4718°、19.7049°；16 根
   非目标骨的最大变化为 0°。XML 内保存 24 条 q/-q 统一后的局部旋转轴
   与角度回执，分母为目标 8 根、非目标 16 根。
   `R5_BothHands_2x4_RealElenaBones_NoCrosstalk` 名称与实证一致。

**Codex 独立复跑**：2026-12-03 01:44:02 +08:00，14/14 passed / 0 failed，
exit 0。净化后的 `unity-results.xml` SHA-256：
`46147760bd2e1327cdba373edf974a2a1987c4f2a2200a3d004f2ec2ab57c1f6`。
