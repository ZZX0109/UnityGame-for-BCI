# B7: shared upper-limb runtime ownership audit (R1)

Status: static ownership and dependency audit only. This document does not claim that the package-level `UpperLimbRuntime` is implemented or that B7 is complete.

## Audited revisions

- Game03 reference line: `codex/game03-integrated-repair` at `50a69610f9e31c1f588e11db49360a1c883a38ef`.
- Game03 consumer/runtime line: `codex/upper-limb-game03-r75-posture-matrix` at `30000d3882f77efc10efe8992165a6f40cf9bfaf`; it descends from the reference line.
- Shared solver package: `codex/upper-limb-shared-core-r1-20261208` at `434b8f6ee7eb8cae3082c18e46334cc056ea43b5`.
- Game04 consumer: code validated at `c661be6d08a7369454076e9020f8298d4c64bb64`, based on `08d0671a501b4901a88250905bb5eced9299e75b`, a descendant of production pin `a0fb6473cadd44de2255b57c502783893540dea2`. Evidence-only follow-up is at `f2d2f564a67a558a5ba78b2ac92c48a00d3e0e9a`.

The Game03 and Game04 histories remain separate. This audit reads committed objects and does not modify either consumer project.

## Current ownership

| Responsibility | Current owner | Audit finding |
| --- | --- | --- |
| Two-bone IK, joint-space FK/IK, anatomical frames and mapping, collision evaluation, shared side and motion data types | `com.neuralife.upper-limb-core` | The package contains reusable solving and data contracts, but no class named `UpperLimbRuntime`, no project-neutral rig port, and no package-level dynamic controller. |
| Input-frame admission, source/provenance bookkeeping, per-side runtime state, assistance, replay, motion dispatch | `BilateralUpperLimbController` in each Unity project's `Assets` | The Game03 R75 file is 2,837 lines; the Game04 validated file is 1,963 lines. These are materially different implementations and should not be copied over one another without a behavioral and serialized-reference audit. |
| Actual avatar bone application and body calibration | Project-owned `FullBodyPoseController` and calibration components | Game03 R75 has `FullBodyPoseController.cs` plus `FullBodyPoseController.UpperLimb.cs` (416 lines); Game04's R20-descendant controller is a different monolithic implementation. The shared runtime must not become a second bone writer. |
| Optical/controller input | Game-specific adapters | Game03's `StreetTrackedHands` depends on Unity XR Hands/OpenXR and is wired through `StreetCrossingFullBodyBinding`; this belongs in the consumer adapter, not the kinematics package. |
| Hand skeleton retargeting and virtual-hand routing | Existing project hand-control chain | Game03 and Game04 `HandJointRetargeter` files differ (482 versus 349 lines at audited revisions). Keep one existing writer per project's hand rig; do not add a second virtual-hand chain. |

The five shared implementation files (`SeatedArmSolver`, `UpperLimbKinematics`, `UpperLimbAnatomicalFrames`, `UpperLimbAnatomicalJointMapper`, and `UpperLimbCollisionEvaluator`) have no content diff between the Game03 R75 sources and package commit `434b8f6`. The divergence is in the surrounding Unity runtime and binding layers, not in those five solver files at the audited revisions.

## Safe shared-runtime boundary

1. Add the common runtime coordinator to the package. It should accept the existing normalized joint/wrist frame types and keep side, timestamp/epoch, source ID, provenance, confidence, and validity explicit. It should own common continuity, constraint, stale/recovery, and result/receipt behavior while delegating FK/IK and collision checks to the existing package implementations.
2. Keep Unity scene discovery, XR/BCI device callbacks, project-specific calibration UI, and serialized prefab references in each consumer adapter. Adapters map device or task data into the shared input contract; they must not relabel estimated shoulder/elbow values as measured data.
3. Keep each project's current `FullBodyPoseController` as its authoritative bone applier. A narrow rig port can submit a solved pose and read actual bone transforms back for residuals, but it must call the existing writer and must not introduce another arm skeleton writer.
4. Pass palm orientation/pose to the existing hand-control provider and retargeter. Do not move hand ownership into the arm runtime or create a parallel virtual-hand control chain.
5. Keep replay, trace, and test-only capture out of the production input path. Runtime telemetry should preserve source and measurement-versus-estimate distinctions.

## Required extraction checks

- Audit each consumer's serialized component fields, prefab/scene references, assembly definitions, and `.meta` GUIDs before moving any `MonoBehaviour`.
- Add package-level deterministic tests for left/right isolation, timestamp and source-epoch changes, invalid-frame rejection/recovery, reachability, continuity, and collision limits.
- Bind the exact same package commit in Game03 and Game04, then verify each saved rig in PlayMode: actual shoulder/elbow/wrist readback, bone-length drift, pose residuals, wrist/palm seam, source labels, and hand-chain continuity.
- Retain each project's raw result XML, compact runtime residuals, scene/prefab SHA-256 values, and exact package/consumer commit IDs. Software-only replay must remain labeled as synthetic.

## Current decision

B7 is partial: the shared package centralizes solver/math code, while the stateful runtime controller and real-rig adapters are still project-owned and divergent. The next implementation step is a package API and dependency contract followed by one consumer adapter at a time. Do not port the entire Game03 R75 controller into Game04 or move either controller wholesale into the package.

This was a static source/branch audit. It did not run Unity tests or change runtime code.
