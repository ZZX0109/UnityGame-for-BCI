# GLM-H17-128 — Finger independence exercise (r4)

Task: `GLM-H17-128` (P1-FINGER-INDEPENDENCE-EXERCISE), REWORK v10 → r4.
Worktree `glm-h17-128`, single writer, baseline `1ce18bee` (r3).

## Review responses (codex-review-20261208-hour0045)

1. **"no normalized spillover ratio with stated denominator"** →
   `SpilloverReport.SpilloverRatio` = `MaxSpilloverDeg /
   TargetResponseDeg`; `RatioDenominator` states the denominator in
   words; both appear in the report, the trace JSON
   (`spilloverRatio` + `spilloverRatioDenominator`) and the live
   status label. The SpecMetrics test asserts ratio == max/response
   and that the bone-domain ratio (0.156) sits strictly below the
   control-domain 0.25 — proving the metric measures bones, not
   control echoes through the nonlinear joint chain.
2. **"no monotonic sample time"** → windows record
   `Time.unscaledTimeAsDouble` at baseline and final;
   `SampleMidWindow` refuses a sample earlier than the baseline
   (typed `non-monotonic-sample-time`); same-frame sampling is legal
   (monotonic, not strictly increasing). Trace JSON carries
   `baselineTime`/`finalTime`/`monotonicSampleTime`.
   `NonMonotonicSampleTime_Refuses` asserts final > baseline across a
   real frame.
3. **"no source-labelled trace"** → trace JSON v
   `finger-independence/1.2.0` carries `source`/`sourceLabel`
   (`actual-bone-deg`) plus per-sample `source` labels in a samples
   array; the report exposes `Source`.
4. **"no restricted-active goal"** → `IndependenceGoal.RestrictedActive`
   with configurable `restrictedActiveBandDeg` (4° default).
   `SpecMetrics` proves FAIL beyond the band and PASS inside; the V
   key cycles all three goals in the saved scene.
5. **"Begin/Evaluate sample endpoints only"** → `SampleMidWindow()`
   adds the DURING-movement sample the frozen spec demands
   ("before and during the movement"); optional, repeatable, merged
   per-channel by |delta| extreme into classification, monotonicity
   enforced, missing bones refuse typed.

Kept from r3: ArrowUp/Down in-scene user motion (ApplyUserRamp) and
the readable real-Elena screenshot with the live status band.

## Tests (11/11 PASS)

r3's nine (observer no-write + posture preservation, relaxation
spillover, missing-bone refusals both sides, NaturalCoupling real
band, opposite-hand refusal, versioned ExportTrace, saved-scene YAML
contract, saved-scene live-label integration with pixel-gated
capture, in-scene user-action ramp) plus `SpecMetrics_RatioTimesAnd
RestrictedActive` and `NonMonotonicSampleTime_Refuses`.

## Results

PlayMode **11/11 PASS**. Artifacts: `test-results.xml`, `scene.png`,
`bone-response.json` (ExportTrace 1.2.0), `results.json`,
`report.md` under `evidence/GLM-H17-128/`. Single commit; no
accepted shared file touched; logs sanitised; no push/merge/deps.

## User-operable capability

In the saved scene a person now trains against THREE selectable
goals — Independent (2°), RestrictedActive (4°) and NaturalCoupling
(8°) — performing real finger actions with the keyboard and reading
a scale-free spillover ratio (with its stated denominator), backed by
a versioned, source-labelled, time-monotonic JSON trace. Software
simulation only.
