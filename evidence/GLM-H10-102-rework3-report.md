# GLM-H10-102 rework 3 测试报告

**审查来源**: kimi-k3 独立审查（v10）——rotate gate 只验证 GraspTransition 的 shape 而非 source，伪造 `new GraspTransition{Type=GraspAcquired,...}` 即可标记 held 而无需真实授权接触。
**基线**: c12d5b7；worktree `glm-h10-102`（agent/glm-h10-102）
**运行时间**: 2026-12-02（Unity 2022.3.62f3c1 batchmode, EditMode, exit 0）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.GLMH10102Tests`）：**12/12 通过**（exit 0，一次通过）
- XML SHA-256：`77faf38f25c2b26df19a7eb3182be4d3cb693f76836b00efa74959b9554fc657`

## r3 修复内容

权威流绑定（authority binding）——rotate gate 从"验证 transition 的 shape"升级为"验证 transition 的 source"：

1. `BindAuthoritySource(Func<GraspTransition[]>)`：绑定 Host 权威转换流（真实 published 队列的读取器）。
2. `PumpAuthority()`（无参）：消费权威流，将 Host 实际发布的 GraspAcquired 的 objectId 武装进 `_consumedAuthorityIds`；未绑定调用抛 `InvalidOperationException`。
3. `BeginRotate` 绑定后只接受 `_consumedAuthorityIds` 中已武装的 objectId；伪造的 struct（哪怕 shape 完全正确）一律拒绝。
4. 一次性消耗：成功的 BeginRotate 从武装集中移除该 id——同一次发布无法武装两次开始。
5. 未绑定（隔离 synthetic 模式）保留 legacy 显式 transition 路径，兼容既有调用方。

## 新增测试（3 个）

| 测试 | 断言 |
|---|---|
| `Rework3_BoundAuthority_FabricatedTransitionRefused` | 绑定后未 Pump 之前伪造的 GraspAcquired 被拒绝；Pump 真实发布后同一 objectId 被放行 |
| `Rework3_ArmedAuthority_IsOneShot` | 武装 → Begin 成功 → End → 同一武装再 Begin 被拒绝；新发布重新武装后放行 |
| `Rework3_UnboundLegacyPath_Preserved` | 未绑定时 legacy 显式 transition 路径不受影响 |

## 全量用例（12）

BeginRotate_OncePerObject / CylinderRotation_AccumulatesSigned / FlipPast90Degrees_ThenRestore / Tilt_ClampedToPi / NotHeld_Refused / NonFinite_Throws / R2_BeginRotate_WithoutConfirmedTransition_IsRefused / R2_AngularError_CylinderComputed_SphereUnobservable / R2_RotateCarriesActualPalmRelativeRotation / Rework3_BoundAuthority_FabricatedTransitionRefused / Rework3_ArmedAuthority_IsOneShot / Rework3_UnboundLegacyPath_Preserved

## 边界说明

- 测试中 `List<GraspTransition>` 是 Host 发布队列的替身（测试侧注入，仅模拟观测）；生产侧绑定的是 Host 的真实权威流。
- 无 .Time/.Input；无依赖安装；无 push/merge；单 commit 交付。
