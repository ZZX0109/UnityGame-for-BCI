# CODEX-H02-110 static integration report — 2026-12-09

**State:** IN_PROGRESS. This is source and asset evidence only, not task acceptance. The formal scheduler remains SAFE_STOP.

## This round's implementation

- `NeuralifeDemoController` treats UI/API IK targets as metres in the Elena driver-root bind frame. It converts through world space into the resolved root frame frozen by the exact accepted H05 provider.
- The H05 solver predicts distal joint origins. The H02 adapter binds each existing Elena `*_03.R_end` marker to its parent joint, offsets the requested endpoint target by that link, iterates the offset against H05's solved flex channels, and converts the bind-relative proposal back to physical controls. Predicted and routed readback positions both refer to the same authored endpoint marker.
- The adapter preserves the accepted H05 source blob exactly. It does not edit H05 FK/Jacobian code or add a second solver.
- IK refuses a non-finite, non-orthogonal, or non-uniform driver/solver root scale, a changed scale after bind, or a marker whose parent does not match the H05 distal joint.
- After the exact software-solver source/epoch/sequence is routed, the controller compares the Router-composed controls with `HandRigDriver.LastControls` and samples the existing Elena terminal end-marker Transforms. The readback keeps Target, Predicted, and Actual positions and target residuals separate and labels their coordinate frame in metres.
- The controller remains a read-only observer of the real transforms. All control writes still go through `VirtualHandHost → HandInputRouter → JointCommandComposer → HandRigDriver`.
- H05 solves two flex channels per targeted digit and passes other controls through. IK does not solve DIP flexion, spread/abduction, thumb opposition, or palm arch.
- The existing Router allocation changes from the preceding round remain: reusable snapshot/control buffers and per-side control-layer lists.

## Evidence and limits

- `control-capability-map.json` is generated from `hand_rig_profile.json`, `ElenaNativeRig_R.asset`, the two exported Elena skeletons, `Elena_Rig_Mapping.csv`, and the current driver/provider/router source hashes.
- The skeleton exports contain 26 distinct landmarks per hand. The mapping CSV has 31 rows per hand because some mapped joints have multiple channel rows; 21 rows have control bindings and 5 distinct landmarks have no control binding. This is a skeleton/control-map audit, not proof that the runtime receives 26 optical joints.
- The serialized R/L prefab root scales are approximately ±0.104390092 / 0.104390092 / 0.104390092. The exported right wrist-to-middle-distal world distance is approximately 0.18 m, equal to about 1.72 rig-root local units. This exposed a scale mismatch in the H02 adapter's previous metre-labelled H05 inputs. Runtime conversion uses the live root transform instead of hard-coding the export value.
- The right native asset binds all 20 channel indices using 21 binding rows: thumb channel 1 covers two phalanges. The existing driver maps four centered spread channels onto MCP axes and thumb control 3 onto the existing thumb-opposition logic. These are configured software paths, not evidence of independent anatomical performance.
- No Unity, EditMode, PlayMode, build, scene, runtime, allocation-profiler, or hardware verification was run. No XML or actual motion sample is claimed. The new actual readback implementation remains unexercised until SAFE_STOP is lifted.
- The exact accepted H05 provider blob is `65f3f0715a94aaf47d06a363617949378834829d`, matching the source object from `38bc5f3`. Endpoint handling is confined to the H02 controller adapter. Unity verification remains prohibited while SAFE_STOP is active.
- H02 code was committed as `09f4a3f2c90ebafb2fb8d3b0fd81885f80ac2189` and pushed to `codex/h02-110-control-modes-20261207` at the user's request. It is a feature branch only; no production merge was made.
- The worktree still contains separate, uncommitted wrist-anatomy lab files and a static-review note outside H02 v4's allowlist. They were not included in the pushed branch.
- Appearance constraint retained: use bare wrists and forearms, without sleeves. Remote bare-forearm candidate remains `ba3050fafebb60078404dfa8c39bc5d650a2b4ed`, separate from production.

## Remote heads refreshed for this round

- Production `codex/virtual-hand-r20-demo-integration`: `a0fb6473cadd44de2255b7c502783893540dea2`
- A2 retargeting: `48cbfc1a76da440c8b58ec41e2a9e7c8106bf73c`
- A4 H05 IK: `d9aeb1c3e70a1eb04ed5c0e7e5d5be8570eb4daa`
- A6 trace: `39d722e28f55e9ae4a1c9340ba16af35fc952a7b`
- Bare forearm: `ba3050fafebb60078404dfa8c39bc5d650a2b4ed`
- Game03 reference: `50a69610f9e31c1f588e11db49360a1c883a38ef`

The bare-forearm asset branch remains separate from this H02 control-mode branch. No sleeves or appearance assets are introduced by this H02 candidate; the appearance branch is `codex/neuralife-bare-forearm-20261208` at `ba3050fafebb60078404dfa8c39bc5d650a2b4ed`.
## Verification notes

- Static verification: git diff --check passed, the capability map and results record parse as JSON, and the H05 base blob was verified before the candidate endpoint geometry extension; the current candidate SHA is recorded in results.json.
- Actual and predicted now refer to the same authored Elena terminal end-marker point. The marker is a skeletal endpoint, not a baked skin-surface contact point. The interface is implemented but unexercised.
- Requested appearance is bare wrists and forearms, without sleeves. No appearance assets were changed in this H02 code/evidence scope; the separate bare-forearm candidate is not in the production baseline.
- No Unity run, tests, build, XML, or runtime motion sample was produced while SAFE_STOP applies. The feature-branch publication recorded above is not runtime acceptance.
- The exported right rig has five explicit terminal child markers. Their offsets from distal bone origins, computed from exported local positions and the prefab root scale 0.104390092, are thumb 21.294 mm, index 19.515 mm, middle 25.777 mm, ring 21.981 mm, and little 14.591 mm. The existing ElenaSkinContactSampler uses these same marker transforms.

## Static H05-to-Elena compatibility review — 2026-12-09

**State:** source/profile audit only. No Unity, build, EditMode, PlayMode, or runtime motion was run because the formal scheduler is SAFE_STOP.

### Control normalization mismatch

- The earlier controller adapter passed `rom: null`, so the accepted H05 provider used its default symmetric `[-90°, +90°]` ROM. Under H05's linear angle-to-control mapping, zero flex mapped to `0.5`, while Elena's open flex control (`0`) mapped to the negative ROM boundary.
- This round keeps the accepted provider unchanged and supplies an explicit `[0°, +90°]` engineering envelope for its ten flex DOFs. The adapter now maps zero flex to control `0` and the configured positive limit to `1`, matching Elena's open-to-closed control direction.
- The 90° upper limit is reused as an engineering bound from the accepted H05 default; it is not a measured or clinical anatomical ROM. The new PlayMode regression case checks an index fingertip target at the current open pose and verifies the solved MCP/PIP controls remain open. It also checks actual routed readback, but the test has not been run.
- This corrects the neutral/range encoding only. It does not resolve H05's fixed `+Z` flex axes versus the Elena profile axes below, and no runtime IK accuracy is claimed.

### Flex-axis frame mismatch

H05 FK and its Jacobian use `Vector3.forward` (+Z) for every flex DOF in the resolved rig-root frame. The table below derives the sampled native open-to-fist delta axis from `ElenaNativeRig_R.asset` and the corresponding bind parent rotations, expressed in the exported right-hand prefab-root frame. H05's two flex DOFs per digit act at the `_01` and `_02` parent joints; angles here are profile samples, not clinical ROM measurements.

| Digit | Native joint | Sampled delta | Axis in rig-root frame | `abs(dot(axis,+Z))` |
| --- | --- | ---: | --- | ---: |
| Thumb | `_01` | 82.95° | (0.091, -0.065, 0.994) | 0.994 |
| Thumb | `_02` | 39.03° | (-0.050, 0.945, 0.323) | 0.323 |
| Index | `_01` | 49.12° | (0.040, 0.994, 0.106) | 0.106 |
| Index | `_02` | 93.21° | (-0.255, 0.953, 0.162) | 0.162 |
| Middle | `_01` | 53.34° | (-0.092, 0.994, 0.059) | 0.059 |
| Middle | `_02` | 94.74° | (-0.089, 0.981, 0.173) | 0.173 |
| Ring | `_01` | 63.04° | (-0.032, 0.999, 0.015) | 0.015 |
| Ring | `_02` | 77.77° | (-0.032, 0.999, -0.002) | 0.002 |
| Pinky | `_01` | 74.55° | (0.069, 0.998, 0.001) | 0.001 |
| Pinky | `_02` | 57.31° | (0.167, 0.977, -0.135) | 0.135 |

The non-thumb native axes are primarily +Y and nearly orthogonal to H05's fixed +Z flex axis; thumb axes also vary by joint. The endpoint-marker offset corrects the distal target point but does not reconcile these rotational axes. Consequently, H05's predicted residual alone cannot establish that the routed controls reach the requested target on the actual Elena skeleton.

### Scope and appearance

- The H05 provider source remains byte-identical to the accepted import (`65f3f0715a94aaf47d06a363617949378834829d`). H02 v4 requires that exact provider and limits source changes to its listed targets; I made no provider or driver change in this static review.
- Existing reuse candidate: the refreshed A4 remote branch `codex/neuralife-a4-h05-ik-integration-20261208` is at `d9aeb1c3e70a1eb04ed5c0e7e5d5be8570eb4daa`; its current provider blob is `3376b68069d788aa978c8855e5572f70dfbc377b`. Static source inspection finds native profile-derived per-finger FK/flex axes and thumb-opposition modeling there, addressing the fixed-axis mismatch identified above. The A4 import records its ancestor source as the accepted `GLM-H05-104` candidate `c1c86470e6e91a59f5b1160c374549228acde405`; the current A4 provider has subsequent integration changes and is not byte-identical to that accepted source.
- This A4 implementation is a reuse candidate, not a permitted drop-in for H02 v4: H02 v4 pins the different accepted H05-102 provider blob `65f3f0715a94aaf47d06a363617949378834829d`. Do not replace it under the current v4 scope. Adopting the A4 provider requires an authorized task-scope revision and current-head runtime verification after `SAFE_STOP` is lifted. No IK acceptance or runtime accuracy is claimed here.
- The bare-forearm visual remains on its separate branch `codex/neuralife-bare-forearm-20261208` (`ba3050fafebb60078404dfa8c39bc5d650a2b4ed`), already matching its remote ref. Keep first-person wrists and forearms bare; do not use the legacy cuff/sleeve presentation. This change was not merged into the H02 worktree.
- Canonical gate snapshot at the start of this round: `blackboardctl status` reported version 4292, SHA256 `457bbf79b9c93dfe1d07c7ca5c57cccdd40484133bcd21716bf0511979034f50`, and consistent human projection. It listed `CODEX-H02-110` IN_PROGRESS v8, `CODEX-H06-120` TODO, `CODEX-R19-INTEGRATION-001` TODO, `EXT-R19-STAGE2-INHAND` REWORK v12, and `GLM-H06-120` ACCEPTED v7. Therefore the official prefab integration remains gated on R19 acceptance. H06-120 forbids early prefab edits and deletion of cuff assets/generator. The separate `ba3050fa` candidate deletes `FirstPersonWristCuffBuilder.cs`, so it remains an unaccepted visual candidate and was not copied into H02 or merged. The official prefab is not yet sleeve-free; the bare-wrist appearance requirement remains in force for future authorized presentation work.

## Control-mode entry fail-closed refinement — 2026-12-09

**State:** source change and regression case authored; PlayMode execution remains prohibited while the formal scheduler is SAFE_STOP.

- `NeuralifeDemoController` now starts in an explicit `DemoMode.None` state (added at the end of the enum, preserving existing serialized enum values). Selecting None leaves no input mode active and retains the accepted hand pose.
- Joint, manual Synergy, model Synergy, and IK entry now return failure when required authorization or pose restoration is refused. Failure cleanup revokes any grant, clears the active mode and pending lab/IK work, and preserves the refusal status instead of leaving `CurrentMode` claiming an unusable mode.
- Added `FailedModeAuthorizationLeavesNoModeAndRecovers`, which disables the existing Router, checks that Synergy entry fails with no remaining grant/mode, then reenables the Router and checks Joint mode can recover. The test was not run.
- Mode reset now always deactivates the existing keyboard-prototype root; only entering Keyboard mode reactivates it. Added `KeyboardPrototypeIsDisabledWhenLeavingItsMode` to check Joint ownership disables the former source and rejects keyboard steps. This test was not run.
- Static verification this round: `git diff --check` passed. No Unity tests/build, XML, runtime trace, or motion sample was produced; no runtime behavior is claimed.

## Open-pose IK control-range correction — 2026-12-09

**State:** controller adapter and PlayMode regression case authored; execution remains prohibited while the formal scheduler is SAFE_STOP.

- `CreateOpenFlexIkRom()` now passes per-DOF `[0°, +90°]` bounds to both unchanged H05 provider instances, so the open control seed maps to zero flex rather than `-90°`.
- Added `OpenPoseIkTargetDoesNotIntroduceFingerFlexion`: it targets the left index tip at its current open-pose position, checks index MCP/PIP controls remain zero, and requires an actual routed tip residual below 1 mm. This is authored evidence only; it has not been executed.
- The native axis mismatch documented above remains unresolved and requires a separately authorized integration/runtime round. No prefab, appearance asset, or provider source was changed. The bare-wrist/forearm requirement remains active; no sleeves were introduced.
- No Unity tests/build, XML, runtime trace, or motion sample was produced under SAFE_STOP. Publication of this source change is not IK acceptance.
