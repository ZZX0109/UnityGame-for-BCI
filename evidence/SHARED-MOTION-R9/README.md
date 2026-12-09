# SHARED-MOTION-R9 — Wrist-source provenance across Game03 and Game04

## Scope
Arm-only. Body space remains the fixed reference in the test; no trunk, leg, or full-body motion is authored. Each project keeps its existing `FullBodyPoseController` as the sole skeleton writer. Both tests use software probes to exercise provenance labels; no live device or patient data was collected.

## Adapter change
Game04's `BilateralUpperLimbController` now exposes `TrySetWristTargetWorld(...)` for explicit world-space wrist samples. It preserves the per-side source label and source ID while its IK-derived shoulder, elbow, and forearm joint angles are reported as `KinematicInference`. Fresh source age and `hasMeasuredInput` are tracked separately: a `SensorMeasured` wrist sample contributes measured input; a `DeviceEstimate` wrist sample does not. Existing untagged body-reference wrist targets remain supported and clear stale wrist-source metadata. Joint-frame and direct joint-control paths clear the wrist metadata when they take over.

Game03 already had this world-wrist metadata path. Its outdated assertion expected the whole inferred joint frame to be marked `SensorMeasured`; the assertion now verifies `KinematicInference` for derived joint angles and preserves the original measured wrist source separately.

## PlayMode results
Unity 2022.3.62f3c1, both focused tests passed 1/1.

| Project | Current arm-joint provenance | Original input provenance | Device-estimate marked measured | FK residual | Body anchor drift |
| --- | --- | --- | --- | ---: | ---: |
| Game03 | KinematicInference | SensorMeasured wrist probe | Not exercised in this test | Not reported in R9 JSON | Not reported in R9 JSON |
| Game04 | KinematicInference | DeviceEstimate after also exercising a SensorMeasured probe | No | 8.56e-8 m | 0 m / 0 deg |

The Game04 wrist moved about 1.56 mm. Its JSON confirms the simulated `SensorMeasured` probe set measured contribution true, while the `DeviceEstimate` probe did not; the inferred joint frame stayed `KinematicInference` for both. A subsequent direct joint command replaced the wrist target and cleared its metadata.

## Exact source baselines and worktree heads
- Game03 protected reference: `50a69610f9e31c1f588e11db49360a1c883a38ef`
- Game03 prototype worktree: `3066e1d52f2a983b8c293f1adbae4f990add3b85`
- Game04 protected reference: `a0fb6473cadd44de2255b57c502783893540dea2`
- Game04 prototype worktree: `1369549cc5722f6937110519369be06ede48e3c8`

The corresponding Game03 R75 and Game04 R58/Forearm R1 commits are ancestors of their project prototype heads. The named shared-core/runtime R1 commits are not ancestors of these prototype heads; those lines remain unmerged. No commit, merge, push, or release was performed.