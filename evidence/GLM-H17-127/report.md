# GLM-H17-127 — Side-isolated software ROM calibration (r1)

Task: `GLM-H17-127` (P1-SOFTWARE-ROM-EXERCISE-CALIBRATION).
Worktree `glm-h17-127`, single writer, baseline `46e28b3`
(accepted H17-122 r10).

## Deliverables

- `HandRomCalibrationLab.cs` — side-isolated calibration evaluator:
  `BeginCalibration(side)` clears ONE side's samples only;
  `SampleRange(side)` records per-channel min/max from the actual lab
  readback (non-finite lab values refuse the whole tick);
  `HasSufficientCoverage` enforces MinSamplesPerChannel=5 on every
  calibrated channel; `ApplyProfileBounds(profile, side)` returns a NEW
  profile whose per-channel ROM is the observed range clamped against
  the CONFIGURED envelope (narrowing only — a calibration that pushes
  past the configured 0.2..0.8 envelope is clamped back to it), and an
  under-sampled calibration refuses with `insufficient-samples`;
  `ResetSide(side)` clears exactly one side. The exported JSON is
  versioned `software-output-range/1.0.0` and carries the honesty note
  "software output range, NOT measured human ROM".
- `HandRomCalibrationLabBuilder.cs` + saved scene
  `HandRomCalibrationLab.unity` — both Elena hands on the accepted
  HandJointLab, the evaluator wired, a directional light, and a
  readable provenance label ("software output ranges, NOT measured
  patient joint range").
- `HandRomCalibrationLabTests.cs` — 6 PlayMode tests, all loading the
  ACTUAL saved scene via `EditorSceneManager.LoadSceneInPlayMode`
  (the H17-125 r4 pattern).

## Tests (all against the loaded saved scene)

1. `SidesCalibrate_Independently_NoLeakage` — left calibrated high
   (0.9), right low (0.1): the left range keeps 0.9, the right keeps
   0.1; `ResetSide(Left)` clears only the left side.
2. `UnderSampledCalibration_RefusesApply` — 2 samples < bar: applying
   returns null with `insufficient-samples`.
3. `AppliedBounds_CanOnlyNarrow_ConfiguredRom` — calibration sampling
   0.0/1.0 against a configured 0.2..0.8 envelope applies exactly
   0.2..0.8 (clamped); unconfigured channels take the observed range.
4. `NonFiniteLabValue_RefusesSampling` — an unbound lab refuses
   sampling with a typed `lab-not-bound` refusal.
5. `Calibration_Export_IsVersionedJson_WithHonestyNote` — the exported
   JSON carries the version, the honesty note, per-channel entries with
   sample counts, and is written to `rom-envelope.json`.
6. `CaptureScenePng` — the loaded scene, both hands (deterministic
   proxy geometry; the Elena meshes do not draw in this environment —
   H17-122/H17-125 precedent), a readable status board (coverage +
   narrowing-only + honesty lines), and in-test pixel asserts
   (variance > 0.2, lit share > 5%).

## Results

PlayMode **6/6 PASS**. Artifacts: `test-results.xml`, `scene.png`,
`rom-envelope.json` under `evidence/GLM-H17-127/`. No Host/Router
edits; no existing shared profile/controller file modified.

## User-operable capability

A person in the saved scene can calibrate each hand's software output
range independently — sampling real driven control values, resetting
one side without touching the other — and any exercise profile built
from the calibration provably cannot exceed the configured ROM envelope
and is labelled as software output, never as measured patient range.
