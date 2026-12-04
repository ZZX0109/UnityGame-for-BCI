# R22 upper-limb runtime validation

## Repair

The motion smoke previously stopped when the palm entered the 5 cm target radius. That could capture a moving arm and compare its current elbow against an IK branch for the final target. It now waits for both arms to enter the target radius and for all seven joint outputs to settle within 0.75 degrees of the returned IK joint angles with joint speeds no greater than 1 degree per second.

The v2 `elbowPoleResidualM` is now computed from the bound rig's measured shoulder and elbow transforms. `ikSolverElbowPoleResidualM` remains the residual of the solver's returned pose, so the two values describe separate points in the pipeline.

## Player build and smoke

- Unity 2022.3.62f3c1 Windows x64 player build succeeded; output size 107,967,045 bytes. See `player-build.log`.
- Runtime smoke passed with bilateral simulated input accepted, v2 body/world geometry and hand channels recorded, collision proxy evaluated without penetration, and independent hand-only input accepted.
- Both spatial goals were reached and both joint trajectories settled. The final trace has 38 frames per side; max joint speed is 0 degrees/second. Maximum joint target error is 0.0002 degrees on the left and 0 degrees on the right.
- Final palm-to-target distance: left 0.02647 m, right 0.01061 m.
- Left solver/executed elbow-pole residual: 0.00648 m / 0.00648 m. Right: 0.06425 m / 0.06425 m.
- Left solver/output position residual: 0.00676 m / 0.00676 m; orientation residual 1.20 degrees. Right position residual: 0.01747 m; orientation residual: 18.64 degrees.

The right IK result is `BestEffort` with the wrist-flexion ROM bit set (`jointLimitMask=32`, wrist flexion at 70 degrees). Its higher elbow-pole and orientation residuals are solver limitations for this target, not an execution-versus-solver mismatch. The smoke pass records functional routing, target contact, settling, telemetry, and collision checks; it does not assert clinical accuracy or that every IK target converges.

## EditMode results

- Three focused upper-limb tests passed before the final capture/telemetry follow-up: `InverseKinematicsPreservesExistingElbowPoleBranch`, `PoseSnapshotCopiesBothHandsAndFrameUsesExplicitV2CollisionState`, and `CapturedUpperLimbSmokeTraceCanBeLoadedForReplay`.
- A subsequent full EditMode run reported 729 passed and 1 failed. The failure log points to `JointLayoutBridgeTests.RuntimeIngress_AsymmetricSample_DrivesLiveRetargeter` constructing `XRHandsPoseProvider` with `new`, which emits Unity's prohibited-MonoBehaviour-construction error. These focused tests were not rerun after the final follow-up; the final verification for that patch is the successful Windows build and runtime smoke above.

## Elbow-pole weight follow-up

A follow-up runtime trial used an elbow-pole weight of 1.0 so the analytic elbow branch has the same scale as the metric wrist-position task. Unity 2022.3.62f3c1 rebuilt the Windows player successfully (reported build output size 107,967,045 bytes); the fresh settled runtime smoke passed. The weight is now exposed as the serializable `UpperLimbIkOptions.elbowPoleWeight` setting (default 1.0, supported range 0–2). Artifacts are `pole-weight-1.0-build.log`, `pole-weight-1.0-smoke.json`, `pole-weight-1.0-trace.ndjson`, and `pole-weight-1.0-runtime.png`.

Against the preceding settled 0.5-weight run, left/right solver and executed pole residuals improved from 6.48/64.25 mm to 2.45/24.51 mm. The right wrist position residual increased from 17.47 to 23.80 mm and orientation residual from 18.64° to 26.77°. Wrist flexion remains at its 70° upper ROM limit (`jointLimitMask=32`), so the right IK remains `BestEffort`. The new run still reached both touch goals (26.04 mm left, 4.13 mm right), settled with zero joint speed, and recorded nonpenetrating collision proxies. The smoke validates the runtime path and reach task; it does not establish that every position-orientation-branch combination is feasible or clinically accurate. No EditMode suite was rerun for this weight-only follow-up.

## Serializable weight verification

After exposing the weight through the serializable controller option, Unity 2022.3.62f3c1 rebuilt the Windows player successfully at 107,831,501 bytes. The fresh player smoke passed and the bilateral spatial goals settled. The final left/right solver and executed pole residuals were 2.478/2.479 mm and 24.372/24.372 mm. Left wrist position/orientation residuals were 8.23 mm/1.41°; right residuals were 23.73 mm/26.58°. The right wrist remains at the 70° flexion limit (`jointLimitMask=32`) and correctly reports `BestEffort`. Palm-to-goal distances were 26.01 mm left and 4.20 mm right. Both collision proxies were nonpenetrating and the independent hand-only input check passed.

The configurable setting preserves the branch-alignment improvement while retaining a measurable wrist pose trade-off. The runtime smoke verifies this build and configuration; it does not establish clinical accuracy or feasibility for all combined position, orientation, and elbow-branch objectives. No EditMode suite was rerun for this serialization change. See `weight-config-build.log`, `configurable-pole-weight-20261204T0931-smoke.json`, `configurable-pole-weight-20261204T0931-trace.ndjson`, and `configurable-pole-weight-20261204T0931-runtime.png`.

## Artifacts

- `upper-limb-motion-smoke.json`: machine-readable smoke result.
- `upper-limb-v2-20261204T085150569Z.ndjson`: final settled v2 trace.
- `upper-limb-lab-runtime.png`: rendered lab, avatar, controls, and status.
- `runtime-player.log`: relevant player startup, rig, trace, and smoke lines; local absolute paths are omitted.
