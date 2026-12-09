# Neuralife Upper Limb Core

This Unity package is the shared upper-limb kinematics and runtime layer for Neuralife projects.

It owns:

- `SeatedHandSide` and the existing two-bone `SeatedArmSolver`.
- Joint-space FK/IK, coordinate frames, ROM data types, and continuity-aware motion planning.
- Anatomical landmark frames and shoulder/elbow/forearm/wrist mapping.
- Geometric collision-path evaluation and motion guards. Forearm pronation and wrist flexion/deviation retain their requested targets when their separately sampled path is safe; they use the common bilateral fraction when that distal path is unsafe.
- `UpperLimbBilateralMotionGuard` for synchronized left/right joint-path sampling and safe-fraction selection.
- `UpperLimbRuntime` source-frame lifecycle: canonical frame validation, independent left/right watermarks, source and epoch transitions, silence detection, tracking recovery, and structured receipts.

In package version `0.5.0`, the shared runtime contract uses radians: `UpperLimbJointInputFrame.jointAnglesRad`, admitted frame targets, motion positions and derivatives, and planner limits are in radians, radians/second, and radians/second squared. Legacy rig-facing `UpperLimbJointAngles` and ROM ranges remain in degrees. Game03 and Game04 adapters convert at the boundary before calling their existing degree-based rig APIs.

`UpperLimbRuntime` asks a consumer callback to admit a joint target against its bound rig and ROM. It does not discover scenes or write avatar bones. Each Unity project keeps its existing `FullBodyPoseController` as the authoritative skeleton writer, its device callbacks as input adapters, and its existing hand provider/retargeter as the single hand-control route.

The runtime source-frame API and paired collision-aware path stepping are shared orchestration layers. R5 also adds UpperLimbRuntime.TrySolveWristTarget and TrySolveBilateralWristTargets: body-space targets pass through the existing orientation mapper and IK solver, accepted joints return in radians, and position-clamped targets are refused. A bilateral pair is accepted only when both arms are reachable. Project adapters still own reference-frame conversion, command storage, rig-specific admission, and the actual-rig port.

Each project keeps its existing FullBodyPoseController as the only skeleton writer. This package version must not be treated as completion of the full B7 runtime.

All lengths are metres. Joint angles and calibration provenance are explicit. Presentation-only geometry defaults are not measurements; synthetic test fixtures are not anatomical or clinical validation.

## Bounded wrist endpoint prediction (prototype)

`UpperLimbRuntime.WristPosePredictor` keeps independent left/right sample histories in the stable target-reference frame. It requires two monotonic samples with matching side, source ID, provenance, and clock ID; source, clock, provenance, stale-gap, and controller-mode boundaries clear the history. The current adapters use `Unity.realtimeSinceStartupAsDouble` for the arrival clock.

The default limits are a 16 ms lead, 30 ms maximum extrapolation, 100 ms maximum sample age and sample gap, 1 m/s linear speed, and 720 degrees/second angular speed. Only `SensorMeasured` and `DeviceEstimate` samples are extrapolated. The predicted wrist endpoint is explicitly `KinematicInference`; the motion frame schema 6 records its clock, horizon, and source age while retaining the original source ID and provenance. Invalid, stale, or disabled prediction returns the target to the latest accepted sample and leaves it on the existing IK, ROM, collision-guard, motion-planner, and project-owned bone-writer path.

These defaults are bounded software behavior, not a measured XR latency profile. The paired Game03/Game04 PlayMode probes use synthetic input against saved arm rigs; they do not validate live devices, participants, or clinical outcomes. Each project adapter remains the only skeleton writer, and `bodySpace` remains fixed.
