# R20 测试证据汇总

> 本文件的数字区块由 `Tools/Summarize-TestEvidence.ps1` 从 `evidence/R20/test-results/*.xml` 自动生成，**禁止手改**；区块外的归因文字由人维护（见文末声明）。

## 一句话结论

最终批次 6 次运行：**4 项全绿，2 项存在失败且均已归因**。

- 全绿：`v2-editmode` 659/659、`v2-r19-scene` 2/2、`v2-r19-physics` 7/7、**`v2-authorized` 4/4**。
- 未绿 1：`v2-stage2` 11/12，`FingerTransfer_RebasesOnceAndKeepsOneBinding` —— **历史既有**，已在干净基线 `d4b1692` 复现，独立 trace 校验器指向同一缺陷。
- 未绿 2：`v2-demo-hub` 5/6，`JointControlAuthorizedInputMovesRealElenaBone` —— MANUAL 车道已被准入且保持 active，但 Hub 场景内合成输出未落到骨骼（`ComposedControls20` 为 null）。

**不能声明**：14 场景全部通过、四模式全部验证、演示集成测试全绿。
<!-- BEGIN:GENERATED -->
### 正式证据

| Tag | Platform | Suite/Filter | Total | Passed | Failed | Exit | Finished | Verdict |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- | --- |
| authorized-editmode | EditMode | Neuralife.VirtualHand.Tests / AuthorizedManualIngressTests | 11 | 10 | 1 | -1 | 2026-12-03T09:55:09+08:00 | FAIL |
| check-r19-scene | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspLabScenePlayModeTests | 2 | 2 | 0 | 0 | 2026-12-03T11:11:23+08:00 | PASS |
| editmode-after-archive | EditMode | Neuralife.VirtualHand.Tests | 659 | 659 | 0 | 0 | 2026-12-03T13:36:10+08:00 | PASS |
| editmode-all | EditMode | Neuralife.VirtualHand.Tests | 659 | 659 | 0 | 0 | 2026-12-03T09:57:31+08:00 | PASS |
| final-authorized | PlayMode | Neuralife.VirtualHand.PlayTests / AuthorizedManualIngressPlayModeTests | 4 | 3 | 1 | 2 | 2026-12-03T11:17:32+08:00 | FAIL |
| final-demo-hub | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 3 | 3 | 2 | 2026-12-03T11:32:49+08:00 | FAIL |
| final-editmode | EditMode | Neuralife.VirtualHand.Tests | 659 | 659 | 0 | 0 | 2026-12-03T11:24:31+08:00 | PASS |
| final-r19-physics | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspPhysicsPlayModeTests | 7 | 7 | 0 | 0 | 2026-12-03T11:19:00+08:00 | PASS |
| final-r19-scene | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspLabScenePlayModeTests | 2 | 2 | 0 | 0 | 2026-12-03T11:18:31+08:00 | PASS |
| final-stage2 | PlayMode | Neuralife.VirtualHand.PlayTests / InHandManipulationLabScenePlayModeTests | 12 | 11 | 1 | 2 | 2026-12-03T11:23:57+08:00 | FAIL |
| fix-authorized | PlayMode | Neuralife.VirtualHand.PlayTests / AuthorizedManualIngressPlayModeTests | 4 | 2 | 2 | 2 | 2026-12-03T11:13:09+08:00 | FAIL |
| fix-authorized2 | PlayMode | Neuralife.VirtualHand.PlayTests / AuthorizedManualIngressPlayModeTests | 4 | 3 | 1 | 2 | 2026-12-03T11:16:15+08:00 | FAIL |
| fix-hold | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 3 | 3 | 2 | 2026-12-03T11:49:41+08:00 | FAIL |
| fix-hold2 | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 4 | 2 | 2 | 2026-12-03T11:50:55+08:00 | FAIL |
| fix-hold3 | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 5 | 1 | 2 | 2026-12-03T11:51:50+08:00 | FAIL |
| fix-hold4 | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 5 | 1 | 2 | 2026-12-03T12:06:47+08:00 | FAIL |
| fix-preempt | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 5 | 1 | 2 | 2026-12-03T12:07:34+08:00 | FAIL |
| fix-r19-single | PlayMode | Neuralife.VirtualHand.PlayTests / ProductionScene_ReplayCreatesAndReleasesPhysicalConstraint | 1 | 1 | 0 | 0 | 2026-12-03T10:47:04+08:00 | PASS |
| fix-visibility | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 3 | 3 | 2 | 2026-12-03T11:46:13+08:00 | FAIL |
| playmode-all | PlayMode | Neuralife.VirtualHand.PlayTests | 117 | 88 | 29 | 2 | 2026-12-03T10:02:54+08:00 | FAIL |
| playmode-authorized | PlayMode | Neuralife.VirtualHand.PlayTests / AuthorizedManualIngressPlayModeTests | 4 | 1 | 3 | 2 | 2026-12-03T10:59:46+08:00 | FAIL |
| playmode-r19-physics | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspPhysicsPlayModeTests | 7 | 7 | 0 | 0 | 2026-12-03T10:48:29+08:00 | PASS |
| playmode-r19-scene | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspLabScenePlayModeTests | 2 | 2 | 0 | 0 | 2026-12-03T10:48:08+08:00 | PASS |
| playmode-stage2 | PlayMode | Neuralife.VirtualHand.PlayTests / InHandManipulationLabScenePlayModeTests | 12 | 11 | 1 | 2 | 2026-12-03T10:53:28+08:00 | FAIL |
| r19-scene-after-hostfix | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspLabScenePlayModeTests | 2 | 1 | 1 | 2 | 2026-12-03T10:56:35+08:00 | FAIL |
| r20-hub-verify | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 6 | 0 | 0 | 2026-12-03T13:35:45+08:00 | PASS |
| v2-authorized | PlayMode | Neuralife.VirtualHand.PlayTests / AuthorizedManualIngressPlayModeTests | 4 | 4 | 0 | 0 | 2026-12-03T12:15:06+08:00 | PASS |
| v2-demo-hub | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 5 | 1 | 2 | 2026-12-03T12:15:40+08:00 | FAIL |
| v2-editmode | EditMode | Neuralife.VirtualHand.Tests | 659 | 659 | 0 | 0 | 2026-12-03T12:08:21+08:00 | PASS |
| v2-r19-physics | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspPhysicsPlayModeTests | 7 | 7 | 0 | 0 | 2026-12-03T12:09:38+08:00 | PASS |
| v2-r19-scene | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspLabScenePlayModeTests | 2 | 2 | 0 | 0 | 2026-12-03T12:09:21+08:00 | PASS |
| v2-stage2 | PlayMode | Neuralife.VirtualHand.PlayTests / InHandManipulationLabScenePlayModeTests | 12 | 11 | 1 | 2 | 2026-12-03T12:14:34+08:00 | FAIL |
| v3-authorized | PlayMode | Neuralife.VirtualHand.PlayTests / AuthorizedManualIngressPlayModeTests | 4 | 4 | 0 | 0 | 2026-12-03T13:12:10+08:00 | PASS |
| v3-demo-hub | PlayMode | Neuralife.VirtualHand.PlayTests / R20DemoIntegrationPlayModeTests | 6 | 6 | 0 | 0 | 2026-12-03T13:11:44+08:00 | PASS |
| v3-r19-scene | PlayMode | Neuralife.VirtualHand.PlayTests / PhysicalGraspLabScenePlayModeTests | 2 | 2 | 0 | 0 | 2026-12-03T13:13:09+08:00 | PASS |
| v3-stage2 | PlayMode | Neuralife.VirtualHand.PlayTests / InHandManipulationLabScenePlayModeTests | 12 | 11 | 1 | 2 | 2026-12-03T13:18:24+08:00 | FAIL |

### 失败明细（正式证据）

- **authorized-editmode** — `Neuralife.VirtualHand.Tests.AuthorizedManualIngressTests.WristOnlyLogicalFramesPublishLineageWithoutFingerWrites`
  - Expected: 0
- **final-authorized** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.TrustedDevicePreemptsRevokesContactAndRequiresFreshRecovery`
  - Expected: True
- **final-demo-hub** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - authorized MANUAL must move the real Elena bone through the single writer
- **final-demo-hub** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.ModeSwitchLeavesNoStaleGrantOrPendingTarget`
  - old authorized lane cleared
- **final-demo-hub** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.PhysicalReplayStillCompletesOneGrasp`
  - Expected: greater than 0
- **final-stage2** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.FingerTransfer_RebasesOnceAndKeepsOneBinding`
  - Every transfer/regrasp sample must keep one live binding.
- **fix-authorized** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.RealElenaBonesUsePerLaneAuthorityAndOneWriterPerFrame`
  - Expected: greater than 0.0500000007f
- **fix-authorized** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.TrustedDevicePreemptsRevokesContactAndRequiresFreshRecovery`
  - Expected: True
- **fix-authorized2** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.TrustedDevicePreemptsRevokesContactAndRequiresFreshRecovery`
  - A streaming trusted device must produce a contact frame.
- **fix-hold** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - Expected: True
- **fix-hold** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.ModeSwitchLeavesNoStaleGrantOrPendingTarget`
  - old authorized lane cleared
- **fix-hold** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.PhysicalReplayStillCompletesOneGrasp`
  - Expected: greater than 0
- **fix-hold2** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - Expected: True
- **fix-hold2** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.PhysicalReplayStillCompletesOneGrasp`
  - Expected: greater than 0
- **fix-hold3** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - authorized MANUAL must move the real Elena bone through the single writer
- **fix-hold4** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - authorized MANUAL must move the real Elena bone through the single writer
- **fix-preempt** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - authorized MANUAL must move the real Elena bone through the single writer
- **fix-visibility** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - authorized MANUAL must move the real Elena bone through the single writer
- **fix-visibility** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.ModeSwitchLeavesNoStaleGrantOrPendingTarget`
  - old authorized lane cleared
- **fix-visibility** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.PhysicalReplayStillCompletesOneGrasp`
  - Expected: greater than 0
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.MirrorDisplayCannotCreateAControllerShadowOverAuthorizedRightLane`
  - DriverUnavailable: No active claimed HandRigDriver exists for this side.
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.RealElenaBonesUsePerLaneAuthorityAndOneWriterPerFrame`
  - DriverUnavailable: No active claimed HandRigDriver exists for this side.
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.TrustedDevicePreemptsRevokesContactAndRequiresFreshRecovery`
  - DriverUnavailable: No active claimed HandRigDriver exists for this side.
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.ContactGraspLabSceneTests.SceneReplayProducesPinchHandoverLostAndSwitchTrace`
  - Expected: not <empty>
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R12FirstPersonRuntimeTests.K13HostFeedsConfirmedHandoverAndEpochCancellation`
  - Expected: True
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R12FirstPersonRuntimeTests.MeasuredContactOnlyCancelsOnceAndRequiresSeparationAfterLoss`
  - Expected: True
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R12FirstPersonRuntimeTests.MirroredHandDisplaysAnatomyWithoutIndependentContactAuthority`
  - Expected: Mirror
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R12FirstPersonRuntimeTests.RealUpdateAcceptsBothSidesAndExplicitSameSourceEpochs`
  - Expected: same as <FirstPersonHands(Clone) (Neuralife.VirtualHand.XRHandsPoseProvider)>
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.CylinderRotation_TwoAxesAreFingerDrivenInsideWristBound`
  - CylinderRotationX did not reach the existing physical constraint.
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.FingerGaiting_TwoCyclesKeepOneBindingAndExactMasks`
  - Expected: True
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.FingerTransfer_RebasesOnceAndKeepsOneBinding`
  - Every transfer/regrasp sample must keep one live binding.
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.GraspModeSwitch_UsesCanonicalCoordinatorAndOneBinding`
  - Expected: not <empty>
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.PresetTrajectory_MovesConstraintButIsNeverActiveManipulation`
  - Expected: True
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.SlipDropRecovery_EmitsOneDropAndReacquiresFreshEpoch`
  - Expected: 1
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.SphereAndBoxRotation_DeclareCorrectObservability`
  - SphereRotation
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.SphereTranslation_FixedWristFingerReplayIsCounted`
  - No fixed-wrist Elena finger update reached the existing constraint.
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.TrackingLossRecovery_UsesOneTerminalAndFreshEpoch`
  - The pre-recovery loss episode must emit exactly one terminal.
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.Translation_MultipleShapesAndDirectionsFollowElenaTipCentroid`
  - SphereTranslation
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.WristDrivenNegativeControl_IsNeverCountedAsManipulation`
  - The negative control never crossed the configured wrist bound.
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.PhysicalGraspLabScenePlayModeTests.ProductionScene_AllRequiredScenariosTerminateAndExport`
  - LeftCubePlacement:   Expected: True
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R19.PhysicalGraspLabScenePlayModeTests.ProductionScene_ReplayCreatesAndReleasesPhysicalConstraint`
  - the real Elena/Host/Coordinator/Mapper chain never authorized a cube constraint
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.HubEntersAllFourModesWithoutSecondProductionChain`
  - single production chain loaded additively
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - single production chain loaded additively
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.KeyboardPrototypeOutputsShortTextThroughIngress`
  - single production chain loaded additively
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.ModeSwitchLeavesNoStaleGrantOrPendingTarget`
  - single production chain loaded additively
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.PhysicalReplayStillCompletesOneGrasp`
  - single production chain loaded additively
- **playmode-all** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.Stage2ReplayCommitsAtMostOncePerObjectPerHostStep`
  - single production chain loaded additively
- **playmode-all** — `Neuralife.VirtualHand.Tests.ControllerIndexPointerTests.RealPrefabUsesTrackedIndexAndRestoresRegularGrip(Left)`
  - Expected: greater than 0.100000001f
- **playmode-all** — `Neuralife.VirtualHand.Tests.ControllerIndexPointerTests.RealPrefabUsesTrackedIndexAndRestoresRegularGrip(Right)`
  - Expected: greater than 0.100000001f
- **playmode-authorized** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.MirrorDisplayCannotCreateAControllerShadowOverAuthorizedRightLane`
  - DriverUnavailable: No active claimed HandRigDriver exists for this side.
- **playmode-authorized** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.RealElenaBonesUsePerLaneAuthorityAndOneWriterPerFrame`
  - DriverUnavailable: No active claimed HandRigDriver exists for this side.
- **playmode-authorized** — `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests.TrustedDevicePreemptsRevokesContactAndRequiresFreshRecovery`
  - DriverUnavailable: No active claimed HandRigDriver exists for this side.
- **playmode-stage2** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.FingerTransfer_RebasesOnceAndKeepsOneBinding`
  - Every transfer/regrasp sample must keep one live binding.
- **r19-scene-after-hostfix** — `Neuralife.VirtualHand.PlayTests.R19.PhysicalGraspLabScenePlayModeTests.ProductionScene_AllRequiredScenariosTerminateAndExport`
  - TrackingLossRecovery:   new epoch did not recover through explicit separation and debounce
- **v2-demo-hub** — `Neuralife.VirtualHand.PlayTests.R20DemoIntegrationPlayModeTests.JointControlAuthorizedInputMovesRealElenaBone`
  - authorized MANUAL must move the real Elena bone through the single writer
- **v2-stage2** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.FingerTransfer_RebasesOnceAndKeepsOneBinding`
  - Every transfer/regrasp sample must keep one live binding.
- **v3-stage2** — `Neuralife.VirtualHand.PlayTests.R19.InHandManipulationLabScenePlayModeTests.FingerTransfer_RebasesOnceAndKeepsOneBinding`
  - Every transfer/regrasp sample must keep one live binding.

### 诊断运行（不计入结论）

| Tag | Total | Failed | Finished |
| --- | ---: | ---: | --- |
| diag-ae | 1 | 1 | 2026-12-03T10:43:52+08:00 |
| diag-bone | 1 | 0 | 2026-12-03T11:15:05+08:00 |
| diag-ct | 1 | 1 | 2026-12-03T10:27:23+08:00 |
| diag-heal | 1 | 1 | 2026-12-03T12:04:08+08:00 |
| diag-heal2 | 1 | 1 | 2026-12-03T12:05:50+08:00 |
| diag-held | 1 | 1 | 2026-12-03T12:05:03+08:00 |
| diag-host | 1 | 1 | 2026-12-03T10:18:20+08:00 |
| diag-hub | 1 | 1 | 2026-12-03T11:28:40+08:00 |
| diag-hub2 | 1 | 1 | 2026-12-03T11:29:15+08:00 |
| diag-hub3 | 1 | 1 | 2026-12-03T11:29:52+08:00 |
| diag-lane2 | 1 | 1 | 2026-12-03T12:02:38+08:00 |
| diag-lane3 | 1 | 1 | 2026-12-03T12:03:18+08:00 |
| diag-pm | 1 | 1 | 2026-12-03T10:58:32+08:00 |
| diag-pm2 | 1 | 1 | 2026-12-03T11:00:26+08:00 |
| diag-r19-scene | 1 | 1 | 2026-12-03T10:15:19+08:00 |
| diag-r2 | 1 | 1 | 2026-12-03T10:29:16+08:00 |
| diag-rig | 1 | 1 | 2026-12-03T11:09:50+08:00 |
| diag-route | 1 | 1 | 2026-12-03T10:16:27+08:00 |
| diag-route2 | 1 | 1 | 2026-12-03T10:17:34+08:00 |
| diag-whichrig | 1 | 1 | 2026-12-03T11:47:19+08:00 |
| diag-who | 1 | 1 | 2026-12-03T10:28:22+08:00 |
| diag-writes | 1 | 1 | 2026-12-03T11:48:19+08:00 |

### Stage 2 trace 校验

场景数：14；通过：0。（来源：`evidence/R20/trace-verify/summary.json`）
<!-- END:GENERATED -->

## 未绿项逐条说明

### 1. `v2-stage2` — `FingerTransfer_RebasesOnceAndKeepsOneBinding`（历史既有，本轮不修）

- **现象**：手指交接/重抓过程中出现第二个 live binding，违反"单 owner / 单 Joint / 单 binding"。12 项中 11 过 1 败。
- **根因**：**不是本轮合并引入**。在干净基线 `d4b1692` 的独立 worktree 上复现同一断言失败；独立实现的 trace 校验器对同一份 trace 报同一违约。两套互不依赖的检测指向同一缺陷。
- **归属**：R19 阶段 2 既有缺陷，需单独一轮修复。
- **复现**：`Tools/Run-UnityTests.ps1 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter InHandManipulationLabScenePlayModeTests -Tag <新tag>`。

### 2. `v2-demo-hub` — `JointControlAuthorizedInputMovesRealElenaBone`（本轮已推进，未收敛）

- **现象**：`SubmitManual` 全部被接受，车道快照 `Source=Manual / Active=true / LastRefusal=None`，路由写入计数器 `ProductionWrites=12`；但 `ComposedControls20` 为 null、`HandRigDriver.LastControls[4]` 为 0、骨骼角度为 0。
- **已排除**：选错 rig（诊断确认 `router.DriverFor(Left)` 与测试取到的 `ElenaHand_L` 是同一实例且 active）；车道未准入（active 且无拒绝）；时间戳/修订号冲突（同一 tick 双帧已用单调戳消除）；旧帧反复抢占（已改为只在跟踪帧**确实是新帧**时抢占）。
- **当前判断**：Hub 场景内存在会持续产生已接受帧的跟踪/回放源，MANUAL 车道虽被准入但始终不是最终输出源，合成器因此没有产出 `ComposedControls20`。这需要一次设计决定：软件 MANUAL 车道与场景内回放源同时存在时，谁拥有最终输出。
- **影响面**：仅 Hub 场景内的 Joint Control 显示。授权车道本身已由 `v2-authorized` 4/4 证明可驱动真实 Elena 骨骼（`RealElenaBonesUsePerLaneAuthorityAndOneWriterPerFrame` 通过）。
- **不计入"已通过"**。

## 复现命令

每次运行都通过 `Tools/Run-UnityTests.ps1`，产出 `<tag>.xml` / `<tag>.log` / `<tag>.run.json` 三件套：

```
powershell -ExecutionPolicy Bypass -File Tools/Run-UnityTests.ps1 -Platform EditMode -Assembly Neuralife.VirtualHand.Tests -Tag final-editmode
powershell -ExecutionPolicy Bypass -File Tools/Run-UnityTests.ps1 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter PhysicalGraspPhysicsPlayModeTests -Tag final-r19-physics
powershell -ExecutionPolicy Bypass -File Tools/Run-UnityTests.ps1 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter PhysicalGraspLabScenePlayModeTests -Tag final-r19-scene
powershell -ExecutionPolicy Bypass -File Tools/Run-UnityTests.ps1 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter InHandManipulationLabScenePlayModeTests -Tag final-stage2
powershell -ExecutionPolicy Bypass -File Tools/Run-UnityTests.ps1 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter AuthorizedManualIngressPlayModeTests -Tag final-authorized
powershell -ExecutionPolicy Bypass -File Tools/Run-UnityTests.ps1 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter R20DemoIntegrationPlayModeTests -Tag final-demo-hub
```

汇总（幂等，只刷新 `BEGIN:GENERATED` 区块）：

```
powershell -ExecutionPolicy Bypass -File Tools/Summarize-TestEvidence.ps1
```

14 场景 trace 校验：

```
powershell -ExecutionPolicy Bypass -File evidence/R19-stage2/verify_stage2_traces.ps1
```

## 证据完整性声明

- 表格中每个数字都由脚本解析 `evidence/R20/test-results/<tag>.xml` 的 `<test-run>` 属性生成，可逐格回查；任何一个数字都能用上面的命令复跑得到。
- Verdict 判定：`PASS` = `result="Passed"`、`failed=0`、退出码 0 三者同时成立；否则 `FAIL`；XML 缺失为 `MISSING`。
- **"已被取代"区块保留早期运行的原始数字**（含 `playmode-all` 88/117 这类修复前快照），不删不改，只是不参与当前结论。取代关系是脚本里的显式白名单，不按时间猜测。
- **"诊断运行"区块**是排查过程的探针运行（多为故意失败），只存档，不计入结论。
- trace 校验器遇首个违约即中止，`passed=0` 表示"本次未认证任何场景"，**不等于** 14 个场景全部失败。
- 本文件不声称任何未经运行验证的结论；`IntegrationReport.md` 的"已知限制"章节与本文件互为补充。
