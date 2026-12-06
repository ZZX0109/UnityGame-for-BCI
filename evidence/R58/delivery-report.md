# R58 — Game03 Upper-Limb Runtime Adapter

## Delivery state

- Worktree: `C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r58-20261207`
- Branch: `codex/upper-limb-game03-r58`
- Clean Game03 baseline: `50a69610f9e31c1f588e11db49360a1c883a38ef`
- Read-only R57 source: `10feb1a62dea89160c8570dbb1bcfacdf23d96d3`
- Implementation commit: `9c3d185b6e0a85324c3d83ae0dfd00681952c5ba`
- Formal scheduler: `SAFE_STOP`; no formal cycle started, remaining cycle budget 0.
- Production disposition: **not ready for unified production**. This is an isolated R58 runtime integration increment; it is not submitted, merged, pushed, or enabled in a production scene.

## What changed

R58 adapts the existing R57 upper-limb kinematics into the clean Game03 full-body runtime. It measures each arm from the bound skeleton, exposes FK and wrist-target IK through the existing `FullBodyPoseController`, and registers bilateral finger controls through Game03's existing `HandInputRouter`. It does not add another Host, Router, or arm-bone writer.

The added `FullBodyPoseController.UpperLimb.cs` partial owns the additive geometry/output seam. It measures upper-arm and forearm lengths and captures the current neutral axes and rotations from the bound rig. The existing controller remains the component that applies arm rotations. During continuous upper-limb control, its seated preview blend no longer overwrites that side's solved output.

`BilateralUpperLimbController` binds one `UpperLimbHandPoseProvider` into the existing router provider list without replacing existing providers. The provider is independently available per side, validates 20 normalized hand channels and finite wrist pose metadata, and retains provenance, source, epoch, revision, timestamp, and cancellation details. Cancellation feeds a brief neutral hand frame through the existing route so held poses release. `ControllerHandPair` consumes the selected provider's wrist through `FirstPersonWrist.ApplyRigPose` and avoids writing finger controls while the provider owns that side.

## Runtime call path

```text
BilateralUpperLimbController.TrySetJointAngles
  -> FullBodyPoseController.TryApplyUpperLimbJointAngles
  -> UpperLimbKinematics.TryForward
  -> existing FullBodyPoseController applies shoulder/elbow/wrist rotations

BilateralUpperLimbController.TrySolveAndApplyUpperLimbTarget
  -> UpperLimbKinematics.SolveInverse
  -> existing FullBodyPoseController applies the solved rotations

BilateralUpperLimbController.TrySetHandControls
  -> per-side UpperLimbHandPoseProvider
  -> existing HandInputRouter
  -> existing ControllerHandPair / FirstPersonWrist / HandRigDriver
```

## Validation evidence

Unity 2022.3.62f3c1 compiled the changed runtime and test assemblies during the targeted batch runs.

| Check | Result | Coverage |
|---|---:|---|
| EditMode XML | 2 passed, 0 failed | Geometry and one-side-only rotations on the saved `FirstPersonFullBody.prefab` |
| PlayMode XML | 1 passed, 0 failed | Instantiated saved body and `FirstPersonHands.prefab`, existing Host/Router, Elena hand drivers, bilateral motion, provider routing, cancellation |

Measured software-runtime values are recorded in `upper-limb-r58-playmode-evidence.json`:

- Left wrist moved 0.1240756 m; right elbow moved 0.0975621 m and right wrist 0.1146215 m.
- Opposite-side wrist drift was 0 m for either isolated-side motion.
- Maximum upper-arm/forearm segment-length error was `8.94e-8 m`.
- Wrist-to-Elena-hand residual was 0 m in this instantiated prefab run.
- Existing router provider remained registered; the new provider was selected for left controls and did not capture the right side.
- Sample metadata retained source `Neuralife.UpperLimbCore.Lab`, provenance `Simulated`, epoch 1, revision 125.

These are Unity software simulation measurements, not real human motion, clinical thresholds, or rehabilitation outcomes. They do not establish a clinical tolerance. The 0.02 m seam tolerance used elsewhere in the project remains only an existing software engineering reference.

## Files

- Runtime additions: `FullBodyPoseController.UpperLimb.cs` and the six source files under `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/` with Unity `.meta` files.
- Existing runtime adapters: `FullBodyPoseController.cs`, `ControllerHandPair.cs`, `FirstPersonWrist.cs`, `SeatedArmPreview.cs`, and `SeatedArmSolver.cs`.
- Targeted tests: `UpperLimbR58EditModeTests.cs` and `UpperLimbR58IntegrationPlayModeTests.cs` with `.meta` files.
- Evidence: `baseline-manifest.json`, both Unity XML reports, `upper-limb-r58-playmode-evidence.json`, and `source.diff`.

`source.diff` contains the complete implementation/evidence patch from the clean baseline as of the R58 delivery. Raw Unity editor logs were not retained because they contain machine/licensing diagnostics; the XML results and structured measurements are retained.

## Protection audit

- Protected full-body prefab and StreetCrossing scene retained their recorded GUIDs and SHA256 hashes.
- Elena left/right hand prefabs, `FirstPersonHands.prefab`, avatar FBX, `ElenaWristAligner`, `VirtualHandHost`, `HandInputRouter`, `IHandPoseProvider`, and controller grip provider retained their recorded hashes and GUIDs.
- The five existing source files listed above have additive changes; their Unity GUIDs remain unchanged.
- Unity assets scan: 732 `.meta` files, 732 unique GUIDs, no duplicates.
- The dirty `integration/fullbody-game03` worktree stayed at HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac` with its pre-existing dirty files. R57 source remained read-only.

## Failures and remaining work

Two early PlayMode attempts exposed test-harness assumptions: the headless frame cadence made the original ramp too small, and a later assertion expected the fixed shoulder anchor itself to move. The test now uses a deterministic capture interval and checks the shoulder anchor stays fixed while the upper-arm rotation, elbow, and wrist move. The final targeted run passed.

The run was headless, so no visual screenshot was captured. No real person, EEG, EMG, IMU, motion-capture device, or rehabilitation hardware was involved. The current increment does not add a production scene binding, stance/camera acceptance matrix, visual review, or human validation. The overall upper-limb goal remains in progress; R58 alone does not establish production readiness.
