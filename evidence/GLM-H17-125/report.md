# GLM-H17-125 — Thumb opposition contact lab (r4)

## r4 review closure (hour2015) — all three lines

1. **"OpenSavedScene() actually calls RebuildLabInPlace()" → FIXED.**
   OpenSavedScene now loads the COMMITTED
   `Assets/VirtualHand/Scenes/Diagnostics/ThumbOppositionContactLab.unity`
   via `EditorSceneManager.LoadSceneInPlayMode` (no build-settings
   registration needed), asserts the active scene IS the saved lab
   scene, and that the evaluator + both hand roots resolve from the
   loaded scene. All evaluator tests now run against the saved scene.
2. **"SavedScene_Exists_WithBothHands only greps YAML" → SUPPLEMENTED.**
   The file-level YAML check remains as a cheap existence gate, and the
   new integration test
   `SavedScene_BothSides_TargetSwitch_AndRefusals_ThroughEvaluator`
   drives the LOADED scene end to end: right-hand distance refusal,
   same-side target switch (fresh dwell), left-hand side switch (own
   dwell bucket), and a held right-pinky contact completing its dwell.
3. **"scene.png only shows two hands, no readable state" → FIXED.** The
   capture now runs on the loaded saved scene and renders a READABLE
   status board (TextMesh): gesture target + side, live distance in
   metres, evaluator state (refusal reason or CONTACT), and the
   provenance disclaimer. Verified in-test: the board text occupies
   ~17% of the capture's upper half as white pixels.

## Results

PlayMode **9/9 PASS** (7 previous + 2 new/rewritten integration cases).
r3's input-refusal fixes (invalid target, non-finite threshold/dwell,
non-finite distance) are all preserved.

## r3 review closure (hour1945) — all three lines

1. **`dwellSeconds` not validated → FIXED.** The property SETTER now
   refuses 0/negative/NaN/Infinity (a negative dwell made the very first
   in-proximity tick a completed contact); `EvaluateContact`
   re-validates defensively with a typed `invalid-dwell` refusal.
2. **Non-finite tip Transform → non-finite `Vector3.Distance` →
   `distance > threshold` false → dwell accumulated → FIXED.** The
   evaluator now refuses any non-finite distance with a typed
   `non-finite-distance` refusal BEFORE the dwell comparison. Test
   coverage note: Unity itself rejects NaN/Infinity position ASSIGNMENT
   (LogAssert-expected in the test), so the production path is
   protected by both the evaluator guard and the engine; the counter-
   example `NonFiniteDwell_And_NonFiniteTipPositions_AreRefused` pins
   the refusal behaviour and the recovery to normal scoring.
3. **`test-results.xml` still unparseable (bare `<sanitized>`) →
   FIXED.** The r2 sanitization wrote `<sanitized>` — an illegal bare
   `<` inside an attribute — AFTER my parseability check ran (checked
   pre-replacement, committed post-replacement). r3 replaces the path
   segment with the legal string `sanitized` (no angle brackets) and
   the COMMITTED file is re-parsed before submission (verified: the
   committed XML parses cleanly).

## Results

PlayMode **8/8 PASS** (7 r2 + 1 new combined counterexample). No
Host/Router edits; no other task's evidence touched.

## r2 review closure (hour1915) — all five lines

1. **Out-of-scope `ProjectSettings/EditorBuildSettings.asset` change →
   RESTORED.** The file is byte-identical to the accepted H17-122
   baseline again (`git diff 46e28b3 -- ProjectSettings/` = empty); the
   stray untracked `h17-125-testsA.log` is removed. This round's receipts
   live only under `evidence/GLM-H17-125/`.
2. **Invalid enum target could index `FingerStems` out of range → FIXED.**
   `EvaluateContact`/`TryResolveTips` validate the FingerTarget first and
   refuse with a typed `invalid-target` reason (no crash inside the tick).
3. **Non-finite/non-positive `contactThresholdMeters` → FIXED.** The
   property SETTER now refuses NaN/Infinity/<=0 (a NaN threshold made
   `distance > threshold` always false, letting the dwell accumulate into
   a false contact); `EvaluateContact` re-validates defensively.
4. **Dwell shared across hands → FIXED.** The dwell accumulator is
   bucketed by (side, target): switching hands with the same target
   restarts from zero — the right hand's completed dwell can never
   pre-charge the left hand's contact.
5. **`test-results.xml` unparseable (bare `<` in sanitized path) →
   FIXED.** This round ships Unity's native NUnit XML output, copied
   verbatim (no hand-concatenated attributes).

6. **All-black `scene.png` → FIXED.** Root cause chain: the Elena prefab
   meshes do not draw in this batchmode environment (r2 diagnostics:
   renderers resolve but render nothing), and the capture set
   `RenderTexture.active` before `cam.Render()` without
   `cam.targetTexture`. Now: deterministic PROXY hand geometry
   (H17-122 precedent), a scene light + flat ambient, targetTexture-first
   capture order, and an in-test pixel-variance assert (maxL-minL > 0.2,
   lit share > 5%) — the committed scene.png passes all three.

## New tests (r2)

- `InvalidTargets_Thresholds_AndCrossHandDwell_AreRefused` — covers the
  invalid-target refusal, non-finite threshold refusal, and the
  cross-hand dwell-bucketing counterexample.
- `CaptureScenePng` — hardened with light + proxy hands + pixel asserts.
- `SavedScene_ResolvesAllTips_BothSides_NoCrossSwap` — resolves the lab
  through its own root (stale same-named roots from prior tests are
  destroyed first; FindAnyObjectByType would pick up a dead-link lab).

## Results

PlayMode **7/7 PASS** (6 r1 + 1 new; CaptureScenePng re-hardened).
Test-results XML is Unity-native and parseable.

## r1 deliverables (task-owned, read-only evaluator)

## Problem (spec)
ThumbOppositionSequence provides normalized joint targets, but no saved
exercise proved the actual Elena thumb tip reaches each of the four other
fingertips. A curled pose can look plausible while missing contact.

## Deliverables (task-owned, read-only evaluator)
- `ThumbOppositionContactLab.cs` — geometry evaluator: resolves real tip
  transforms (prefix `thumb_tip.R_` / `<finger>_tip.R_`, `_end` frames
  excluded), measures world-space distance, requires dwell 0.25 s within
  threshold 0.02 m; missing/wrong-side transforms refuse conservatively.
- `ThumbOppositionContactLabBuilder.cs` — saved scene
  `ThumbOppositionContactLab.unity` with BOTH Elena hands, the accepted
  Host/router wiring, and a visible provenance label ("software geometry
  only; not force, not verified patient activity").
- `ThumbOppositionContactLabTests.cs` — 6 PlayMode tests (incl. scene capture).

## Honesty gates (spec acceptance)
1. Tips resolve on BOTH sides with no cross-side swap (root-instance guard).
2. Commanded curl WITHOUT spatial tip proximity does NOT count contact
   (CurlWithoutProximity test drives index channels to 1.0 while the thumb
   tip stays away — refused with distance reason).
3. Contact requires sustained proximity through the dwell.
4. Missing hand root refuses instead of guessing.
5. No force or verified human activity claim anywhere (labels + code).

## Tests
PlayMode 6/6 PASS (test-results.xml, incl. CaptureScenePng). Scene-load strategy: batchmode test
processes could not rely on build-settings registration, so tests rebuild
the identical hierarchy in place; the saved scene file is asserted at the
file level (SavedScene_Exists_WithBothHands).
