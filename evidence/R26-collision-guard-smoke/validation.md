# R26 collision-guard stress smoke

## Result

The saved-scene Windows player built successfully with the opt-in `-upper-limb-collision-guard-smoke` path. The smoke found an in-ROM left-arm target that the capsule-proxy evaluator classified as penetrating, submitted it through `BilateralUpperLimbController`, and observed the controller reduce the requested motion before any captured frame reached `Penetration`.

- Requested target: shoulder flexion −45°, abduction −20°, rotation −45°, elbow flexion 0°.
- Requested proxy minimum clearance: −61.26 mm (`Penetration`).
- Controller accepted the target and emitted `CollisionMotionLimited` (event kind 12).
- The captured left/right motion frames both reported `Contact` (status 2), with raw clearances −0.962 mm and −0.950 mm. These are inside the configured 5 mm contact tolerance; neither frame reported `Penetration` or `InvalidSample`.
- The guard was available, the output changed, and the smoke result reports `motionLimitedBeforePenetration=true` and `passed=true`.

This verifies the geometric proxy guard in the actual standalone runtime. It does not validate Unity physics collision, avatar-mesh contact, unsampled paths, or clinical safety. The capsule radii and tolerances remain engineering parameters.

## Reproduction

1. Build the saved lab scene with `UpperLimbLabBuilder.BuildWindowsPlayerFromSavedScene`, directing `NEURALIFE_UPPER_LIMB_BUILD_DIR` to an external build folder. The R26 output folder total was 107,974,832 bytes.
2. Run `NeuralifeUpperLimbLab.exe -upper-limb-collision-guard-smoke` and wait for the player to exit.
3. Collect `upper-limb-collision-guard-smoke.json` and the trace from `%USERPROFILE%\AppData\LocalLow\DefaultCompany\Game04-VirtualHand\NeuralifeUpperLimb`.

## Evidence files

- `evidence/R26-collision-guard-player-build.log`
- `evidence/R26-collision-guard-smoke/player-runtime.log`
- `evidence/R26-collision-guard-smoke/collision-guard-smoke.json`
- `evidence/R26-collision-guard-smoke/collision-guard-trace.ndjson`
