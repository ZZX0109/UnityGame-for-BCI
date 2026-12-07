# GLM-H17-128 — Finger independence exercise (r1)

Task: `GLM-H17-128` (P1-FINGER-INDEPENDENCE-EXERCISE).
Worktree `glm-h17-128`, single writer, baseline `46e28b3`
(accepted H17-122 r10).

## Deliverables

- `FingerIndependenceLab.cs` — read-only per-finger spillover evaluator
  on the accepted HandJointLab: `EvaluateSpillover(side, targetFinger,
  goal)` curls ONLY the target finger's flexion channels
  (`SetFlexionControl`), then reports target response and non-target
  spillover as baseline-relative REAL bone degrees from
  `ReadDrivenJoint` — commanded control values are never substituted
  for measured motion. Goals: `Independent` (spillover must stay in a
  configurable 2° noise band) and `NaturalCoupling` (spillover is
  reported, never scored as failure). Honesty refusals, all typed via
  `LastRefusal`: unbound lab, unknown finger, opposite-hand motion
  during the window, and target response below the configurable floor
  (which is how missing/unavailable bones are refused — nothing is
  scored as a fake response).
- `FingerIndependenceLabBuilder.cs` + saved scene
  `FingerIndependenceLab.unity` — both Elena hands on the accepted
  HandJointLab, the evaluator wired, a directional light, and a
  readable provenance label ("real bone response / command echo and
  mirrored motion are not target data").
- `FingerIndependenceLabTests.cs` — 7 PlayMode tests in the H17-122
  pattern: saved-scene YAML wiring assert + runtime behaviour on the
  rebuilt-in-play-mode identical wiring.

## Tests (7/7 PASS)

1. `IndependentGoal_TargetCurl_KeepsSpilloverInNoiseBand` — real
   target response clears the floor, spillover stays in the band,
   bilateral coverage (right/index and left/middle windows).
2. `NaturalCouplingGoal_ReportsSpillover_WithoutFailing` — tolerance
   tightened to 0.001° still reports GoalMet=true and names the
   max-spillover finger.
3. `WrongSideCommand_IsNeverScored_AsTargetOrSpillover` — a full
   wrong-hand Index-MCP curl before the window leaves the report
   untouched; the evaluator never writes the opposite side.
4. `MissingTargetBones_RefuseConservatively` — destroyed bound bones
   refuse the window with `target-response-below-floor` (never a
   fabricated report); unknown finger refuses with `unknown-finger`.
5. `BoneResponseExport_IsVersionedJson_WithHonestyNote` —
   `finger-independence/1.0.0` JSON with the honesty note and 4
   windows (side × goal) round-trips JsonUtility.
6. `CaptureScenePng` — deterministic proxy hands (Elena meshes do not
   draw here — H17-122/H17-125 precedent), readable status board,
   in-test pixel gates (variance > 0.2, lit share > 5%).
7. `SavedScene_Exists_WithExpectedWiring` — the saved scene file
   carries the evaluator, both hands and the provenance label.

## Results

PlayMode **7/7 PASS**. Artifacts: `test-results.xml`, `scene.png`,
`bone-response.json`, `results.json` under `evidence/GLM-H17-128/`.
No accepted shared producer/controller/rig file touched
(HandJointLab/Host/Router/driver read-only consumers).

## Review-cycle fixes applied before submission (r1)

- `FingerChannels` remapped from raw control indices (4/5/6…) to the
  flexion-channel domain 0..14 that `ReadDrivenJoint` validates
  (ArgumentOutOfRangeException guard), i.e. index=3/4/5, middle=6/7/8,
  ring=9/10/11, little=12/13/14; driving goes through
  `SetFlexionControl` so the control-index translation stays inside
  the accepted lab.
- Builder hand GameObjects renamed `Hand_L/R` → `ElenaHand_L/R` to
  match the wiring contract asserted by the tests.
- Capture: orthographic tight camera + Unlit proxy materials so the
  pixel-variance gate measures geometry coverage, not shading; status
  board placed in the bottom band with identity rotation (the earlier
  180°-Y variant mirrored the glyphs in this camera).

## User-operable capability

A person in the saved scene can pick a target finger and an
independence goal, curl that finger, and read a report of how much
the target finger's bone actually moved versus the most-coupled
non-target finger, classified as Independent (in-band vs not) or
NaturalCoupling (reported, never failed). Any attempt to pass
mirrored motion, command echo, or destroyed-joint noise off as target
response is refused with a typed reason; the exported JSON is
versioned and honesty-labelled. Software simulation only.

## discipline

Single commit, no push/merge, no new dependencies, no .Time/.Input
namespaces, logs sanitised (Ait→user never appears), task ID declared
once at claim time.
