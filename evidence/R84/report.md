# R84: bilateral isolation after full-settle gating

## Run

- Unity `2022.3.62f3c1` PlayMode: **Passed 1/1**, exit code 0, duration 5.58 s.
- Unity `2022.3.62f3c1` EditMode metric-math suite: **Passed 6/6**, exit code 0.
- Test: `Neuralife.UpperLimbMetricsLab.Tests.UpperLimbRuntimeMetricsPlayModeTests.RecordsActualGame03BilateralRigMetricsAcrossPosturesAndExportsJson`.
- Captured 444 runtime frames (222 per side), three seated/standing segments, two seated-state transitions, four side-boundary frames, zero invalid frames, and zero dropped frames.
- Input was the software spatial-target task in `UpperLimbTaskLab`; results are software simulation, not patient motion or live tracking-device performance.

## Isolation check

R83 compared the non-target arm while allowing either side to remain within 0.5 degrees of its goal. The right-input interval therefore overlapped left-arm settling and reported a 1.853 mm world-space wrist change. R84 waits for **both** sides to remain within 0.01 degrees of their goals and below 0.05 degrees/second for three consecutive frames before capturing the other side.

During left-only and right-only target movement, the non-target shoulder, elbow, and wrist showed **0 measured change** in world position, body-space position, world orientation, and body-space orientation. Its maximum runtime joint-angle change was **0 degrees** in both directions. The original 5 mm world-space bound remains as a broad software guard; R84 also checks body-space endpoints within 1 mm, body-space rotations within 0.05 degrees, and non-target joint state within 0.01 degrees. These are engineering tolerances, not clinical limits.

## Actual-rig measurements

- Maximum same-frame shoulder position residual: `0.000000030 m` on both sides.
- Maximum elbow position residual: left `0.000001093 m`; right `0.000001077 m`.
- Maximum wrist position residual: left `0.000001287 m`; right `0.000001385 m`.
- Maximum upper-arm length drift: left `0.000000790 m`; right `0.000000730 m`.
- Maximum forearm length drift: left `0.000000760 m`; right `0.000000983 m`.
- Maximum wrist-to-palm relative-position drift: left `0.000000585 m`; right `0.000000536 m`.
- Recorded shoulder/elbow/wrist quaternion residuals: `0 degrees` for both sides.
- Elbow-pole direction flips: `0`. The run marked 2 left and 55 right frames as singular; continuity is checked between valid nonsingular samples. A dedicated singularity-exit recovery gate remains open.

Posture segments now follow the seated/standing state. The exact `bodyPoseName` remains recorded per frame, but a name change alone no longer creates a posture transition. This keeps the transition count aligned with the two observed seated-state changes.

## Evidence

- PlayMode XML: [`playmode-tests.xml`](playmode-tests.xml), **1 passed / 0 failed**.
- EditMode XML: [`editmode-tests.xml`](editmode-tests.xml), **6 passed / 0 failed**.
- Full runtime time series and residuals: [`runtime-metrics.json`](runtime-metrics.json).
- Bilateral non-target snapshots: [`non-target-motion.json`](non-target-motion.json).
- The runtime scene was unchanged from R83; its existing software preview is [`R83/runtime-first-person.png`](../R83/runtime-first-person.png), SHA-256 `222D8D7A3B9E4A81178A9DEEE4352C44F6ECF7BAA172E4E4B9E1B9FA286E61DE`.

## SHA-256

| File | SHA-256 |
|---|---|
| `Assets/UpperLimbMetricsLab/Runtime/UpperLimbRuntimeMetricsRecorder.cs` | `0A0A87BEBEE2ADAFC8820BA9C993F96A5B4A8D8DD5B79E176CB64DC335A97DAD` |
| `Assets/UpperLimbMetricsLab/Tests/PlayMode/UpperLimbRuntimeMetricsPlayModeTests.cs` | `36A5D90B61C2996E4595EC01AA9012B3854863B7BF4583012F40890239C3F857` |
| `evidence/R84/playmode-tests.xml` | `33330886AAAA1D8FE4632F92FEE53058ADA48CB4972ED11E1FE122DBBA8E6A0F` |
| `evidence/R84/editmode-tests.xml` | `CA5AB1FDF49566730A18C1A844B3D4380FE18345B67316989D57ED9C94D6E7B9` |
| `evidence/R84/runtime-metrics.json` | `01AAF7130838BF3837A5374E4047738F3B8A45270A15253825EA4A7E1C0DE7B7` |
| `evidence/R84/non-target-motion.json` | `5AF1C0F74EF04EA057A98C4B87AA4AFBE04779ECE692AAFFC367CB6F26D66650` |

## Remaining scope

This verifies bilateral isolation and actual prefab bone response for the saved software scene. It does not validate independently measured human anatomy, clinical range limits, live XR tracking, tracking-loss recovery, or continuous elbow-pole recovery after a singular interval. B2 remains partial; B3–B8 remain active.
