# MOTION-PREDICTION-R2 — Bounded Wrist Endpoint Prediction

Date: 2026-12-09. Scope: arm and hand only. `bodySpace` is held fixed; no torso or full-body motion is developed.

## Implementation

`UpperLimbRuntime.WristPosePredictor` holds separate left/right wrist histories in the configured stable target-reference frame. It accepts only monotonic samples from the same side, input source, provenance, and clock. A source, provenance, clock, controller-mode, invalid-setting, or long sample-gap boundary clears the corresponding history.

Default bounds are a 16 ms prediction lead, 30 ms maximum extrapolation, 100 ms maximum sample age and sample gap, 1 m/s maximum linear velocity, and 720 degrees/second maximum angular velocity. Prediction runs only for `SensorMeasured` and `DeviceEstimate` wrist samples. The predicted target is `KinematicInference`; schema 6 records the prediction clock, horizon, and source age, while `originalProvenance` and `originalSourceId` remain attached to the source sample. If prediction is disabled or stale, the adapter returns the target to the latest accepted sample.

The predicted endpoint goes through the existing shared IK and project adapter path, including ROM limits, geometric collision checks, dynamic joint speed/acceleration limits, and the existing `FullBodyPoseController` bone writer. The shared package does not add another rig writer.

## Game04 targeted verification

Unity 2022.3.62f3c1; only the affected EditMode class and wrist provenance PlayMode case were run.

| Check | Result | Evidence |
|---|---:|---|
| `UpperLimbRuntimeBilateralMotionTests` EditMode | 10/10 passed | `game04-wrist-prediction-editmode-r4.xml` and `.log` |
| Saved Game04 arm-scene prediction integration | 1/1 passed | `game04-wrist-prediction-playmode-r6.xml` and `.log` |

Software rig readback: 0.0162170 s prediction horizon, 0.0002170 s sample age, and 0.0162170 m endpoint lead. Actual wrist movement during prediction was 0.0014897 m; upper-arm and forearm residuals were 0.000000075 m and 0.000000104 m. After the 100 ms sample-age bound, prediction cleared and the endpoint returned to the latest raw sample with 0.000000015 m residual. The body anchor drifted 0 m. The JSON trace retains `KinematicInference` output, original measured-source provenance, and confirms the separate `DeviceEstimate` probe is not marked measured.

These are synthetic software samples applied to the saved arm rig. No live XR device, participant, or clinical outcome was measured. The 16 ms default is an engineering default, not a device-calibrated latency measurement. Exact source file hashes are in `SOURCE-SHA256SUMS.txt`; result hashes are in `SHA256SUMS.txt`.

## Reference and stop state

- Game04 worktree HEAD: `1369549cc5722f6937110519369be06ede48e3c8`.
- Protected Game04 production baseline: `a0fb6473cadd44de2255b57c502783893540dea2`.
- `SAFE_STOP` remains in force: no commit, merge, push, or release was performed.
- This is a bounded wrist-input increment, not completion of the full upper-limb runtime objective.
