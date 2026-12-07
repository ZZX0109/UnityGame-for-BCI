# Game04 B7 shared-core R2 evidence

## Tested source

- Consumer branch: `codex/upper-limb-game04-shared-core-r1-20261208`.
- Tested Game04 source commit: `c6df54e20dbc6959a9e4c953b73b382775cfb39e`.
- Shared package: `com.neuralife.upper-limb-core` **0.3.0**, pinned to source commit `49143f0b8c3b893e768ac0fb9d17e22c34b61ce3` in `Packages/manifest.json` and `packages-lock.json`.
- Unity: `2022.3.62f3c1`; PlayMode capture used Direct3D11.

## Verification

| Test | Result | Scope |
| --- | --- | --- |
| `UpperLimbRuntimeInputFrameTests` EditMode | 7 passed, 0 failed | Game04 consumer against the pinned shared package. |
| `ActualLeftAndRightWristsCrossMidlineWithoutElbowBranchFlip` PlayMode | 1 passed, 0 failed | Saved `NeuralifeUpperLimbLab` scene, torso proxy collision guard enabled, and actual saved Elena rig. |

Both sides accepted and settled **10/10** waypoints, and both actual wrists crossed the body midline. The recorded run had zero collision penetrations, clamped waypoints, elbow branch flips, singular-band samples, and opposite-side drift. Maximum actual-to-FK wrist residual was **0 mm**, requested-target residual **0.001 mm**, wrist orientation error **0°**, and minimum elbow radial magnitude **144.394 mm**. Upper-arm length drift was at most **0.089 μm**; forearm drift was at most **0.104 μm**.

Each per-frame trace contains **1,054 NDJSON records** and is gzip-compressed. The compressed traces were decompressed and SHA-256 checked against the originals before the temporary uncompressed files were removed.

## Runtime images

![Game04 left-arm midline crossing](visuals/game04-left-cross-midline.png)

![Game04 right-arm midline crossing](visuals/game04-right-cross-midline.png)

## Limits and remaining B7 work

These commands and frames are software-simulated on a saved rig. They are not live headset or sensor measurements, patient performance, clinical ROM validation, or clinical outcomes. This evidence advances B7 but does not complete the shared upper-limb runtime.

## Artifacts

- `game04-editmode-results.xml` and `game04-collision-playmode-results.xml`: Unity test-run results.
- `game04-scene-midline-left-runtime.json` and `game04-scene-midline-right-runtime.json`: per-side runtime metrics and waypoint data.
- `game04-scene-midline-left-v4.ndjson.gz` and `game04-scene-midline-right-v4.ndjson.gz`: compressed per-frame traces.
- `visuals/`: diagnostic views of the actual saved rig after the tested runs.
- `validation-manifest.json`: machine-readable test provenance and scope.
- `SHA256SUMS.txt`: SHA-256 hashes for all evidence artifacts in this directory.
