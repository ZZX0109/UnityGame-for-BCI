# GLM-H17-128 — Finger independence exercise (r3)

Task: `GLM-H17-128` (P1-FINGER-INDEPENDENCE-EXERCISE), REWORK v7 → r3.
Worktree `glm-h17-128`, single writer, baseline `6638f473` (r2).

## Review responses (codex-review-20261208-hour0015)

1. **"the saved scene has no user action input to move either hand"**
   → `FingerIndependenceLab.ApplyUserRamp(direction)` is the saved-
   scene user action: the ArrowUp/ArrowDown keys drive it while HELD
   each frame, ramping the selected finger's three flexion channels
   0.02/frame through the authorized `HandJointLab.SetFlexionControl`
   seam (clamped at range ends; zero direction writes nothing).
   `UserRamp_MovesSelectedFinger_InsideOpenWindow` proves the ramp
   moves controls AND the real Elena bones past the response floor
   INSIDE an open observation window, clamps at 1, and the window
   classifies. Full keyboard operability: G begin, HOLD ArrowUp/Down
   to curl/extend, Tab side, 1..4 finger, V goal, H evaluate.
2. **"status text overlapping hands"** → builder moved the
   ProvenanceLabel to the empty band below the hands (y=−0.42,
   LowerCenter); the evidence camera re-framed orthographic (0.46,
   centre y=0) so the real Elena hands are LARGE and the six-line
   live status sits in its own clear band — no overlap, no clipping.

## Tests (9/9 PASS)

r2's eight observer-semantics tests (no-write + posture preservation,
relaxation spillover, missing-bone refusals both sides,
NaturalCoupling real band, opposite-hand refusal, versioned
`finger-independence/1.1.0` ExportTrace, saved-scene YAML contract,
saved-scene live-label integration with pixel-gated capture) plus the
new in-scene user-action ramp test.

## Results

PlayMode **9/9 PASS**. Artifacts: `test-results.xml`, `scene.png`
(real Elena hands large + full live status in its own band),
`bone-response.json`, `results.json`, `report.md` under
`evidence/GLM-H17-128/`. Single commit; no accepted shared file
touched; logs sanitised; no push/merge/dependencies.

## User-operable capability

In the saved scene a person now actually PERFORMS the exercise with
the keyboard: open an observer window (G), hold ArrowUp/ArrowDown to
curl or extend the selected finger through the authorized input seam,
switch side/finger/goal (Tab/1-4/V), and evaluate (H) — the status
label shows the real target-finger bone response, the most-coupled
non-target finger (relaxation included), and the goal verdict;
ExportTrace yields the versioned honesty-labelled JSON. Software
simulation only.
