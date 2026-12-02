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
