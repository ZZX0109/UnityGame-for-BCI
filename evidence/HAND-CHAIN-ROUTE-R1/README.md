# HAND-CHAIN-ROUTE-R1 — Game03 arm + hand integration

## Scope

Arm and hand only. The test asserts `FixedReference`; torso/body space is only a fixed reference. No trunk or whole-body motion command is submitted. Game03 retains its existing adapter, `HandInputRouter`, and sole arm-bone writer.

For each side, the test submits shoulder flexion/abduction/axial rotation, elbow flexion, forearm pronation, wrist flexion/deviation, and open/fist hand controls through the existing route. It reads back the real upper-arm, elbow, wrist, and finger bones. Inputs are software-simulated.

## Result

Unity 2022.3.62f3c1 targeted PlayMode: **1/1 passed**. Both side frames and hand providers were accepted; each side moved independently while the opposite arm and hand remained stable.

| Channel (degrees) | Left requested → final output | Right requested → final output |
| --- | ---: | ---: |
| Shoulder flexion | 24.0 → 24.0 | 22.0 → 22.0 |
| Shoulder abduction | 8.0 → 8.0 | −7.0 → −7.0 |
| Shoulder axial rotation | 6.0 → 6.0 | −5.0 → −5.0 |
| Elbow flexion | 49.0925 → 49.0925 | 47.0925 → 47.0925 |
| Forearm pronation | 15.0 → 15.0 | −12.0 → −12.0 |
| Wrist flexion | 8.0 → 8.0 | −7.0 → −7.0 |
| Wrist radial/ulnar deviation | 5.0 → 5.0 | −4.0 → −4.0 |

| Actual rig readback | Left phase | Right phase |
| --- | ---: | ---: |
| Wrist-bone travel | 236.928 mm | 210.240 mm |
| Elbow relative rotation | 19.1876° | 15.6085° |
| Wrist-bone rotation delta | 49.0070° | 36.7902° |
| Opposite wrist drift | 0 mm | 0 mm |
| Maximum arm segment-length residual | 0.000536 mm | 0.000536 mm |
| Maximum wrist-hand seam residual | 0 mm | 0 mm |

Wrist-bone rotation delta is the compounded movement produced by the complete shoulder-to-wrist target; it is not an isolated single-axis measurement. The seam metric compares each real body wrist bone with the existing hand-wrist overlay anchor in both movement phases. The serialized ElenaWristAligner tolerance is 20 mm.

Each hand closed through the existing router. All five real fingertip distances changed with the requested open/fist controls; opposite-side fingertips stayed within the 4 mm software assertion. The collision evaluator was not active in this route scene; separate arm-only collision evidence is recorded in R4.

These are software-simulated rig measurements, not patient or clinical results.

## Version and reproduction

- Prototype HEAD: `3066e1d52f2a983b8c293f1adbae4f990add3b85`; test changes are uncommitted.
- Filter: `StreetCrossing.Tests.PlayMode.UpperLimbHandChainRoutePlayModeTests.AdapterHandControlsReachRealBilateralFingerBonesIndependently`
- Authoritative XML/log: `game03-playmode-arm-hand-integration-r7.xml` / `game03-arm-hand-integration-r7.log`.
- `runtime-report.json` records all requested/final joint angles, actual bone motion, seam/segment residuals, finger distances, fixed reference, and simulated input route.
- Earlier exploratory XML/log files are retained and are not authoritative.
- `SOURCE-SHA256SUMS.txt` and `SHA256SUMS.txt` cover the test source and evidence files.
