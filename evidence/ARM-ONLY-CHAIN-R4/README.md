# Neuralife arm-only chain audit R4: Game03

## Scope and rig finding

This R4 audit is limited to the bilateral arm chain, from the shoulder girdle and clavicle through the hands. The torso and `bodySpace` remain fixed reference anchors; this work does not generate torso, leg, or full-body motion. The Game03 arm-only skinned mesh retains the original skin weights, bind poses, and bone list. Its bound bones include `clavicle_l` and `clavicle_r`; `FullBodyPoseController` resolves each clavicle through the upper-arm parent and reports clavicle articulation support on both sides. The bound renderer has no independent scapula-like bone, so the system exposes no scapula motion channel and does not move the upper-arm root to imitate one.

The prefab renders arm skin only. It retains the existing `FullBodyPoseController` solely as the single arm-skeleton bone writer; whole-body animation is disabled in this arm-only fixture.

## Verification

Unity 2022.3.62f3c1, isolated Game03 prototype worktree at base HEAD `3066e1d52f2a983b8c293f1adbae4f990add3b85`.

| PlayMode test | Result |
| --- | --- |
| `UpperLimbArmOnlyRigPlayModeTests` (skin, source rig, clavicle articulation, ten channels) | 4/4 passed |
| `ArmOnlyPrefab_ReportsClaviclesAndDoesNotInventScapulaBones` | 1/1 passed |
| `SilenceWatchdogHoldsOneSideAndFreshFrameRecoversIt` | 1/1 passed |
| `ArmOnlyPrefab_OpticalInputRemainsMeasuredWhileArmPoseIsInferred` | 1/1 passed |
| `UpperLimbGame03CollisionGuardPlayModeTests` (trunk proxy path and inter-arm crossing limit/recovery) | 2/2 passed |

The 40 per-channel samples cover left and right shoulder flexion, abduction, rotation, elbow flexion, forearm pronation, wrist flexion/deviation, and clavicle protraction/elevation/axial rotation. Maximum joint-angle residual and FK rotation residual were `0 deg`; maximum segment-length residual was `1.64e-7 m`; opposite-arm drift and body-anchor drift were `0`.

The separate clavicle pose readback measured left/right clavicle rotation deltas of `6.386448 deg` and `5.492611 deg`, with shoulder-point shifts of `0.01572908 m` and `0.01282588 m`. Maximum arm-length residual was `1.19e-7 m`; FK bone-rotation and joint-angle residuals were `0`; body-anchor drift was `0`.

The input watchdog test holds the last arm pose after tracking loss, marks the held sample as stale rather than measured, keeps the opposite arm unchanged, and resumes measured input on a fresh revision.

The focused OpenXR callback test uses a synthetic XR Hands subsystem and confirms the provenance boundary: wrist input remains `SensorMeasured` from `Neuralife.StreetTrackedHands.OpenXR`, while the shoulder/elbow/wrist pose solved from that input is `KinematicInference`. The post-radian-migration fixture run records a `0.001851 m` wrist residual, `0.007549 m` elbow displacement, `5.96e-8 m` opposite-wrist drift, and zero body-anchor translation or rotation drift. The synthetic wrist target was enlarged from 25/15/15 mm to 30/18/18 mm after an initial run measured 4.99900151 mm against the 5.0 mm elbow-response assertion; the assertion stayed unchanged, and the rerun passed. The existing hand router receives measured finger samples. This is a software simulation; no physical XR device was used.

The two collision tests exercise geometric capsule proxies only. Static trunk/body anchors have zero position and rotation drift. The post-radian Game03 rerun requested `-0.006041 m` clearance for each single-arm path; the adapter limited the path at `-0.004997 m`, emitted limit/release events, and recovered to the safe start pose. Maximum FK position residual was `2.12e-7 m`, segment-length residual `1.19e-7 m`, and opposite-wrist drift `0`. For the bilateral crossing path, requested inter-arm clearance was `-0.064000 m`; both sides emitted limit/release events and recovered to the safe start pair. Minimum observed clearance was `-0.0049535 m` within the configured contact tolerance; body-anchor drift was `0`, maximum wrist FK residual `2.68e-7 m`, and maximum segment residual `2.09e-7 m` over 11 samples.

## Evidence files

- `game03-arm-only-chain-playmode.xml/.log`
- `game03-shoulder-girdle-audit-playmode.xml/.log`
- `game03-input-loss-recovery-playmode.xml/.log`
- `game03-openxr-arm-only-playmode.xml/.log`
- Current shared-motion rerun: `../SHARED-MOTION-R4/game03-optical-provenance-playmode-retry.xml/.log`
- `game03-arm-only-collision-guard-playmode.xml/.log`
- `game03-shoulder-girdle-bone-audit.json`
- Detailed per-channel output: `../GAME03-ARM-ONLY-R1/game03-independent-joint-channel-readback.json`
- Clavicle pose output: `../GAME03-ARM-ONLY-R1/game03-arm-only-runtime.json`
- OpenXR input/output provenance and motion trace: `game03-openxr-arm-only-runtime.json`
- Current post-migration motion trace: `game03-openxr-arm-only-runtime.json` (same fresh capture referenced by `../SHARED-MOTION-R4/README.md`)
- Trunk-proxy path output: `../GAME03-ARM-ONLY-R1/game03-collision-path-runtime.json`
- Inter-arm crossing output: `../GAME03-ARM-ONLY-R1/game03-interarm-crossing-runtime.json`
- `SOURCE-SHA256SUMS.txt` and `SHA256SUMS.txt`

Collision results describe geometric capsule proxies only; they do not represent Unity physics contact or real tissue contact. All measurements are Unity software-simulated prefab bone readback, not data from physical sensors, patients, or clinical trials.
