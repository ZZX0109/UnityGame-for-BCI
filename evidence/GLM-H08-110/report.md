# GLM-H08-110 r2 delivery report

Date: 2026-12-04. Round: r2 (Codex static review 2026-12-04 response).
Worktree: glm-h08-110-press-poke (baseline a0fb647, r1 commit d967238 preserved; r2 is a new single commit on top).

## Point-by-point response to codex-review-20261204-latest-five.md

1. **"No press axis/travel or bounded SIMULATED displacement"** — FIXED.
   `NonGraspActionTarget` now declares the press geometry: a local press
   axis (normalised by the gate; an explicitly-passed degenerate axis is
   refused), `MaxTravelMeters` (finite, positive) and
   `PressActuationFraction` (0..1]. The bounded SIMULATED displacement is
   `SimulatedPressDisplacementMeters()` = fraction x travel, strictly
   inside [0, MaxTravelMeters]. Test: `R2_PressGeometry_BoundedSimulatedDisplacement`.

2. **"`ConsumeAuthorizedEvents` advances `_lastSequence` per event; a
   mid-batch duplicate leaves half-committed state"** — FIXED.
   `ConsumeAuthorizedEvents` is now two-pass: the whole batch is validated
   (object scope, hand filter, strictly-increasing sequence) BEFORE the
   watermark commits. Test: `R2_BatchPreValidation_NoHalfCommittedState`
   (a batch valid at the front and regressing at the back commits nothing;
   the retried batch then succeeds).

3. **"`EvaluatePress` collapses a batch into one enum; Down+Up in the same
   batch hides the Pressed edge"** — FIXED. New `EvaluatePressAll` returns
   PER-EVENT ordered transitions; the same-batch Down+Up sequence yields
   [Pressed, Released]. Test:
   `R2_PerEventTransitions_SameBatchDownThenUp`. The r1
   `EvaluatePress(batch)` contract is preserved as the last non-None
   transition for existing callers.

4. **"Spec evidence paths missing"** — FIXED: this directory
   (`evidence/GLM-H08-110/`) contains `report.md` (this file),
   `results.json` (NUnit XML summary) and the raw `unity-r2.xml`.

## Honest limitations

- The press response is still a bounded SIMULATED displacement value for
  the caller to apply; no physics force is claimed, and no Transform is
  written by this slice (the caller owns the rig).
- Unity receipts are self-run; independent re-run remains Codex's call.

## Evidence

- EditMode `PressPokeProcessorTests` 7/7 green (`unity-r2.xml`, r1's 4
  tests preserved + 3 new r2 tests; r1's `TwoHandButton` and
  `ReleaseOrCancel` assertions unchanged and still green).
- Tracked XML: `evidence/unity-r2.xml`, `evidence/unity-r2.log`.
