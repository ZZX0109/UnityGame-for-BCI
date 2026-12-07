# R57 — Elena bound-rig near-extension continuity

## Baseline and boundary

- Worktree: `C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261206/codex-upper-limb-forearm-r1`
- Branch: `codex/upper-limb-forearm-r1`
- Exact parent/baseline SHA: `b37e91da3302b8ab2c724442a2b3580a6c91436b`
- Referenced R20 source baseline: `a0fb6473cadd44de2255b57c502783893540dea2`
- Unity: `2022.3.62f3c1`
- The worktree was clean before this increment. Baseline scene SHA256 and source asset GUIDs/hashes are recorded in `baseline-manifest.json`.
- Production integration, hand meshes/skins/BindPose, Host/Router, and the saved lab scene were protected. No production worktree, scene, or original hand asset was modified.
- Formal scheduler state remains `SAFE_STOP`; no formal cycle, merge, push, or review submission was started.

## Implementation

- `FullBodyPoseController` now measures each bound Elena elbow's captured bend angle and anatomical bend axis, derives a stable elbow pole from the captured arm geometry, and defines FK elbow flexion from full extension (`0°`). The captured rest pose is represented by its measured angle.
- `BilateralUpperLimbController` preserves that measured rest pose at startup and safe recovery. Wrist IK targets at maximum reach within the existing `SeatedArmSolver.ReachToleranceMeters` (`10 µm`) keep the elbow at extension, avoiding branch switching while the solver is at its straight-arm singularity. Pole convergence uses the existing 1 mm bound-rig engineering scale.
- New pose snapshots and motion frames carry elbow convention version `1`. Version `0` snapshots/replay traces are converted using the calibrated side-specific captured rest angle and then passed through the existing ROM clamp. Invalid versions and non-finite converted values are rejected. Legacy values above the ROM cap may therefore restore at the cap.
- The hand rig, contact system, Host/Router, and scene serialization were not replaced or duplicated.

## Call path

Saved Elena geometry is captured by `FullBodyPoseController` → the existing `BilateralUpperLimbController` admits `TrySetWristTarget` → `UpperLimbKinematics.SolveInverse` performs the calibrated FK/IK solve with extension lock and stable pole → `FullBodyPoseController.TryApplyUpperLimbJointAngles` drives the existing bound bones → `TryGetMotionFrame` provides the observed pose and timestamps. Legacy trace playback passes through `UpperLimbReplayPlayer.ApplyFrame`; legacy snapshots pass through `TryRestorePoseSnapshot`.

## Changes

- Modified runtime: `FullBodyPoseController.cs`, `SeatedArmSolver.cs`, `BilateralUpperLimbController.cs`, `UpperLimbKinematics.cs`, `UpperLimbReplayPlayer.cs`.
- Modified focused EditMode coverage: `UpperLimbCoreTests.cs`.
- Added actual saved-rig PlayMode test: `UpperLimbSingularityPlayModeTests.cs` and its stable Unity `.meta` identity.
- Added the exact baseline/current SHA256s, GUIDs, verification results, and runtime measurements to `baseline-manifest.json`.
- Saved the full frozen-baseline source patch as `source.diff`.

## Verification

### EditMode

Native NUnit XML: `upper-limb-focused-editmode.xml` — 3 passed, 0 failed. Covers scene binding/host routing, legacy snapshot conversion and clamp behavior, and replay metadata/control continuity across the old/new elbow convention.

### PlayMode on the saved Elena scene

Native NUnit XML: `upper-limb-singularity-playmode.xml` — 1 passed, 0 failed. One test runs both bound sides, generates targets from the measured arm geometry, approaches full extension and recovers to the neighboring pose, submits them through the existing wrist target API, and records actual bone/motion-frame results.

| Measurement | Left | Right |
| --- | ---: | ---: |
| Commands accepted and settled | 3 / 3 | 3 / 3 |
| Max wrist-to-request residual | 0.000915 m | 0.000970 m |
| Max actual-to-FK wrist residual | 0.000000274 m | 0.000000209 m |
| Max arm-segment length drift | 0.000000164 m | 0.000000089 m |
| Opposite-side drift | 0 m | 0 m |
| Neighbor radial recovery difference | 0.0626° | 0.0656° |

The measured bound lengths were approximately 0.2460 m (upper arm) and 0.2424 m (forearm). At full extension the elbow radial residual was below 0.00000013 m for each side. The best-effort wrist orientation residual at the singular pose was about 2.77° because the straight-arm configuration loses one rotational degree of freedom; the requested position and bone geometry remained within the test harness bounds.

Evidence images: `elena-near-extension-left.png`, `elena-near-extension-right.png`. Raw recorded frames/events: `elena-near-extension-left.ndjson`, `elena-near-extension-right.ndjson`. Per-side JSON summaries contain the targets, timestamps, revisions, measured bones, and acceptance results.

### Compile and diagnostic

Unity's final post-cleanup asset refresh completed script compilation with no C# compiler errors (`interactive-export.log`, final refresh `CompileScripts: 1.537 ms`). The temporary editor-only XML export helper used to capture Unity-native PlayMode XML was deleted and is not part of this change.

An earlier headless PlayMode attempt reached the Unity Test Framework's 180-second child timeout. That diagnostic is retained as `upper-limb-singularity-playmode-batchmode-timeout.xml`; it is not represented as a product test failure or hidden. The same focused test then passed in Unity's interactive Test Runner and produced the passing native XML above.

## Thresholds and limits

The 5 mm band defines where this engineering test samples the extension singularity; it is not a clinical threshold. The 25 mm command residual, 1 mm actual/FK and bone-length tolerances, 0.1 mm opposite-side drift bound, and existing 10 µm solver reach tolerance are software/harness values. None are presented as clinical or human performance standards. Results come from software simulation on the saved Elena rig; there was no live human, EEG/EMG, IMU, or motion-capture input.

## Failure cases and follow-up

- Headless PlayMode execution timed out at 180 seconds; the interactive run passed.
- Wrist orientation is underdetermined at full extension. The current solver returns its best-effort result there; the measured orientation residual is retained above.
- Legacy pose/replay values are converted then ROM-clamped. A legacy value whose offset plus captured rest exceeds the current 145° flexion maximum restores at that cap.
- This increment covers the near-extension singularity issue and convention migration. It does not claim complete upper-limb runtime readiness, hardware input support, clinical validation, or production integration.

## Production disposition

**Not ready for the unified production version.** The implementation and focused evidence are complete on the isolated branch, but the administrator-visible formal scheduler is `SAFE_STOP`. Keep the increment isolated for independent review; do not promote or merge it until the formal cycle is authorized and the review accepts the convention migration and singular-pose orientation limitation.

Implementation/evidence commit: `10feb1a62dea89160c8570dbb1bcfacdf23d96d3`.
