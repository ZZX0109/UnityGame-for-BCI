# GLM-H17-128 — Finger independence exercise (r2)

Task: `GLM-H17-128` (P1-FINGER-INDEPENDENCE-EXERCISE), REWORK v4 → r2.
Worktree `glm-h17-128`, single writer, baseline `9ce7ab47` (r1).

## Review responses (MSG-GLM-H17-128-R1-SYNTHETIC-20261207-2345)

1. **"does not observe arbitrary user action … destroys prior posture"**
   → The lab is now a pure OBSERVER. `BeginSpilloverWindow` only
   snapshots the baseline actual-bone readings of BOTH hands (15
   flexion channels per side) and writes nothing — asserted in-test:
   every reading stays at baseline after Begin. The user then acts
   arbitrarily through the authorized `HandJointLab.SetFlexionControl`
   manual seam (the same single-writer route the accepted diagnostics
   use); `EvaluateSpillover` re-reads the bones and classifies. No
   `ResetControls` anywhere in the lab; the user's posture is preserved
   exactly (asserted: control values unchanged after classification).
2. **"SnapshotFingerResponse silently skips missing bones … scored as
   zero"** → `SnapshotSide` returns null on ANY invalid reading; both
   Begin and Evaluate refuse with typed `actual-bone-unavailable`
   (measured side and opposite observer side separately — a missing
   observer bone is not "zero mirrored motion").
   `MissingBones_RefuseWindow_NeverScoredAsZero` covers both sides.
3. **"maxSpillover only compares maxDeg"** → per-finger delta is now
   the max over the finger's channels of `|current − baseline|` —
   relaxation of a pre-coupled finger is spillover.
   `RelaxationDelta_IsDetected_AsSpillover` proves ring RELAXING below
   baseline is reported as the largest spillover.
4. **"NaturalCoupling unconditionally succeeds"** → the goal
   classifies against a configurable `naturalCouplingBandDeg` (8°
   default, wider than the Independent 2° band).
   `NaturalCoupling_FailsOutsideItsBand` proves FAIL beyond the band
   and PASS inside.
5. **"scene.png is test-created proxy … hard-coded message"** → the
   evidence capture loads the ACTUAL saved scene
   (`EditorSceneManager.LoadSceneInPlayMode`, H17-125 r4 pattern),
   re-Binds idempotently, operates one real observer window through
   the public API, and the scene's OWN ProvenanceLabel — refreshed
   every frame by the lab's `Update` with live `FunctionalStatus`
   (window state, refusal, target response, spillover, goalMet, data
   source, honesty note) — is the readable display. Real Elena hands
   visible; no test-created proxy geometry or text.

## Tests (8/8 PASS)

Observer semantics (no-write + posture preservation), relaxation
spillover, missing-bone refusals both sides, NaturalCoupling real
band, opposite-hand refusal, versioned `finger-independence/1.1.0`
ExportTrace, saved-scene YAML contract, saved-scene live-label
integration with pixel-gated capture.

## Results

PlayMode **8/8 PASS**. Artifacts: `test-results.xml`, `scene.png`
(real Elena hands + live observer status), `bone-response.json`
(ExportTrace output), `results.json`, `report.md` under
`evidence/GLM-H17-128/`. Single commit; no accepted shared file
touched; logs sanitised; no push/merge/dependencies.

## User-operable capability

In the saved scene a person opens an observer window (G), moves any
fingers any way they like through the authorized input chain, and
evaluates (H): the status label shows how far the target finger's
bones actually moved, which non-target finger moved most (including
relaxation), and whether the goal is met — Independent within 2°,
NaturalCoupling within 8°; Tab/1-4/V switch side, finger and goal.
The export is a versioned JSON trace labelled as real bone response.
Software simulation only.
