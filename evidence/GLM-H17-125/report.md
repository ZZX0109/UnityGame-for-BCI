# GLM-H17-125 — Thumb opposition contact lab (r1)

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
