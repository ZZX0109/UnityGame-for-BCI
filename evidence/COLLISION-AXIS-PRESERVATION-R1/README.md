# COLLISION-AXIS-PRESERVATION-R1 — Game04

## Scope

Arm and hand only. The torso/body-space reference remains fixed. The project retains its existing adapter, hand router, and sole arm-bone writer. Collision observations come from the static geometric capsule proxy.

The saved scene uses a 5 mm contact margin and a 5 mm penetration-classification tolerance. Clearance from −5 mm through +5 mm is classified as Contact. Therefore the measured −4.998 mm is a small overlap between proxy capsules inside the configured tolerance, not a zero-overlap result or evidence of physical/tissue contact.

## Result

Game04 shared-policy EditMode: **1/1 passed**; static-proxy collision recovery PlayMode: **1/1 passed**; real arm + hand route PlayMode: **1/1 passed**. The route test is game04-playmode-hand-chain-shared-policy-r1.xml; the proxy recovery test is game04-playmode-proxy-shared-policy-r1.xml. The collision-limited right arm retained the requested distal rotations while proximal channels remained constrained.

| Channel (degrees) | Right requested | Right final output |
| --- | ---: | ---: |
| Shoulder flexion | 22.0 | 1.6998 |
| Shoulder abduction | −7.0 | −1.0045 |
| Shoulder axial rotation | −5.0 | −0.8190 |
| Elbow flexion | 129.5173 | 120.7062 |
| Forearm pronation | −12.0 | −12.0 |
| Wrist flexion | −7.0 | −7.0 |
| Wrist radial/ulnar deviation | −4.0 | −4.0 |

The arm + hand route recorded Contact at **−4.998 mm** minimum proxy clearance; the separate 33-frame recovery run observed **−4.993 mm** minimum clearance on both sides. Both are inside the configured 5 mm classification tolerance and indicate small proxy-capsule overlaps. The arm + hand route's actual wrist bone moved **10.879 mm** and rotated **17.324°**; opposite wrist drift was **0 mm**. Maximum arm segment-length residual was **0.0000894 mm**; maximum wrist-hand seam residual was **0.000268 mm**. Fingers still closed through the existing hand route. The requested and final angle values are logged separately in ../HAND-CHAIN-ROUTE-R1/runtime-report.json.

The shared path guard samples forearm pronation and wrist rotation as a distal-only path. If that path is clear, it retains those target angles while the shared bilateral fraction limits channels that move the capsule endpoints. If the distal-only path is unsafe, the guard samples and limits the complete joint path. The near-contact result is a geometric proxy measurement, not Unity Collider or tissue contact.

## Verification

- Shared UpperLimbBilateralMotionGuard.cs SHA-256 in both projects: 7b04e13f08db71b38c515a31f457d2c19826fc3f65b5562edac7ddf7f6e1aa83.
- Shared clearance-policy helper SHA-256 in both projects: 5423e46072dd56f5c34a45714e2f6a72e15d9986d6ed2d5a3dad87230fc73f8b.
- Game04 prototype HEAD: 1369549cc5722f6937110519369be06ede48e3c8.
- Game04 runtime evidence: game04-arm-trunk-proxy-shared-policy-r1.json, game04-playmode-proxy-shared-policy-r1.xml/.log, and game04-playmode-hand-chain-shared-policy-r1.xml/.log.
- Game03 shared-guard unit and proxy recovery results: Game03 collision-axis evidence README.
- Inputs are software-simulated; no patient or clinical outcome is claimed.
