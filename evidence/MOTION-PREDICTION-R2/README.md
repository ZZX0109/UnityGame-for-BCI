# MOTION-PREDICTION-R2 — Bounded Wrist Endpoint Prediction

Date: 2026-12-09. Scope: arm and hand only. `bodySpace` is held fixed; no torso or full-body motion is developed.

## Implementation

`UpperLimbRuntime.WristPosePredictor` holds separate left/right wrist histories in the configured stable target-reference frame. It accepts only monotonic samples from the same side, input source, provenance, and clock. A source, provenance, clock, controller-mode, invalid-setting, or long sample-gap boundary clears the corresponding history.

Default bounds are a 16 ms prediction lead, 30 ms maximum extrapolation, 100 ms maximum sample age and sample gap, 1 m/s maximum linear velocity, and 720 degrees/second maximum angular velocity. Prediction runs only for `SensorMeasured` and `DeviceEstimate` wrist samples. The predicted target is `KinematicInference`; schema 6 records the prediction clock, horizon, and source age, while `originalProvenance` and `originalSourceId` remain attached to the source sample. If prediction is disabled or stale, the adapter returns the target to the latest accepted sample.

The predicted endpoint goes through the existing shared IK and project adapter path, including ROM limits, geometric collision checks, dynamic joint speed/acceleration limits, and the existing `FullBodyPoseController` bone writer. The shared package does not add another rig writer.

## Game03 targeted verification

Unity 2022.3.62f3c1; only the affected EditMode class and arm-rig PlayMode case were run.

| Check | Result | Evidence |
|---|---:|---|
| `UpperLimbRuntimeBilateralMotionTests` EditMode | 10/10 passed | `game03-wrist-prediction-editmode-r5.xml` and `.log` |
| Saved arm Prefab prediction integration | 1/1 passed | `game03-wrist-prediction-playmode-r4.xml` and `.log` |

Software rig readback: 0.0162071 s prediction horizon, 0.0002071 s sample age, and 0.0162071 m endpoint lead. Upper-arm and forearm residuals were 0.000000060 m and 0.000000015 m. After the 100 ms sample-age bound, prediction cleared and the endpoint returned to the latest raw sample with 0 m residual. Right-wrist drift and body-anchor drift were 0 m. The JSON trace retains `KinematicInference` output and the original `SensorMeasured` source `xr-prediction-left` on `Unity.realtimeSinceStartupAsDouble`.

These are synthetic software samples applied to the saved arm rig. No live XR device, participant, or clinical outcome was measured. The 16 ms default is an engineering default, not a device-calibrated latency measurement. Exact source file hashes are in `SOURCE-SHA256SUMS.txt`; result hashes are in `SHA256SUMS.txt`.

## Reference and stop state

- Game03 worktree HEAD: `3066e1d52f2a983b8c293f1adbae4f990add3b85`.
- Protected Game03-Repair baseline: `50a69610f9e31c1f588e11db49360a1c883a38ef`.
- `SAFE_STOP` remains in force: no commit, merge, push, or release was performed.
- This is a bounded wrist-input increment, not completion of the full upper-limb runtime objective.
