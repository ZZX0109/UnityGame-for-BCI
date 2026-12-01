# R17 Astra Palm Manipulation Validation

Date: 2026-12-01 (Asia/Shanghai)

Base: `b026822b34394cb25fc307a97db025b8ebdc4770`

## Unity build and scene generation

Unity `2022.3.62f3c1` executed
`Neuralife.VirtualHand.Editor.PalmManipulationLabBuilder.BuildLabs` in batch
mode. `build-labs-v2.log` contains the successful build marker, no C# compile
error and a clean batch-mode return code 0. The builder generated both scenes
and both NDJSON files from the real Elena hands prefab. The final test run then
recompiled the current source before executing its tests.

## Directed EditMode tests

`editmode-results-final.xml`: 8/8 passed, 0 failed, 0 skipped. The final Unity
test process exited normally.

Coverage includes rigid-pose scale isolation, timestamp mismatch rejection,
whole-quaternion q/-q equivalence, shortest axis-angle, deterministic
translation and rotation records, observability, and opening both generated
scenes to verify their actual Elena prefab link, `hand.R_02` palm references,
unit target roots and 77 valid replay records per scene.

## Independent NDJSON recomputation

Each file has 77 rows, 7 trajectories, 77 unique
`trajectory/sample/epoch/timestamp` keys, strictly increasing per-trajectory
timestamps, zero invalid rows and source `REPLAY` only.

Translation shapes: Sphere, Cube, Cylinder.

Rotation shapes: Sphere, Cylinder.

Maximum independent recomputation errors across both files:

- palm-relative position: `4.20e-8 m`
- normalized relative quaternion: `1.12e-7 rad`
- contract delta quaternion: `1.04e-7 rad`
- marked-cylinder world marker position: `8.68e-9 m`
- instantaneous actual/expected rotation: `3.67e-7 rad`
- cumulative-error field identity: `1.43e-14 rad`

## Data SHA-256

- `PalmTranslationSamples.ndjson`:
  `B91B8DBD8E83ECCE7DD0398735E8BCFFA2102A29F2B5F2099F1C9140E75453CF`
- `PalmRotationSamples.ndjson`:
  `86E806B64D547CCDF81601A11032B5B2E974AB157FD92219793F76FE10C70AC7`
