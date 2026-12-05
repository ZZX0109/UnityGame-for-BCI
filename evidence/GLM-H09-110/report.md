# GLM-H09-110 r2 — Seven-mode geometric grasp policy (rework of a06ecb5)

## Review findings -> responses

1. **Seven modes missing** -> `GraspCandidateMode` with independent predicates:
   TipPinch / PadPinch / LateralPinch / Hook / Cylindrical / Spherical / PalmSupport.
   Each has positive AND negative tests (30 targeted tests total).
2. **Finger-only key discards hand identity** -> `GraspCandidate.Hand` recorded;
   mixed-hand sets refuse (`MixedHands`); bimanual handover evaluated per hand.
3. **No source/episode/active-type checks** -> latest-sequence-per-finger episode
   state; only debounce-confirmed Down/Held active (raw Contact, Up, Cancel
   skipped); object-switch Cancel ends the episode; provenance recorded, never
   merged; enum/sequence payload integrity gated.
4. **No finite/normalized validation** -> non-finite points/normals, zero-length
   and non-unit normals refused (`InvalidGeometry`) before scoring.

## Test run

- Targeted: `Neuralife.VirtualHand.Tests.GeometricGraspPolicyTests` 30/30, exit 0.
- Full EditMode regression (same worktree, no filter): 768/768 passed, exit 0.
- Artifacts: targeted.xml/log, full.xml/log in this directory.

## Honest scope

Task-owned files only (`GeometricGraspPolicy.cs`, `GeometricGraspPolicyTests.cs`).
Coordinator/PhysicalGraspExecutor untouched and remain the sole grantor of grasp
state. Scores are software-geometric, not device/clinical truth.
