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
- No Unity run, tests, build, XML, runtime motion sample, or GitHub push was produced while SAFE_STOP applies.
- The exported right rig has five explicit terminal child markers. Their offsets from distal bone origins, computed from exported local positions and the prefab root scale 0.104390092, are thumb 21.294 mm, index 19.515 mm, middle 25.777 mm, ring 21.981 mm, and little 14.591 mm. The existing ElenaSkinContactSampler uses these same marker transforms.
