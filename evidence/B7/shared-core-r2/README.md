# B7 shared-core R2: bilateral collision-aware path stepping

## Tested source

- Shared package: `com.neuralife.upper-limb-core` **0.3.0**, source commit `49143f0b8c3b893e768ac0fb9d17e22c34b61ce3`.
- Game03 consumer and controller: commit `49143f0b8c3b893e768ac0fb9d17e22c34b61ce3` on `codex/upper-limb-shared-core-r1-20261208`.
- Game04 consumer and UPM pin: commit `c6df54e20dbc6959a9e4c953b73b382775cfb39e` on `codex/upper-limb-game04-shared-core-r1-20261208`; `Packages/manifest.json` and `packages-lock.json` point to the shared package commit above.
- Unity: `2022.3.62f3c1`; PlayMode capture used Direct3D11.

## Shared change

`UpperLimbBilateralMotionGuard.TryFindMaximumSafeTargets` now owns ten-channel joint-vector interpolation, angular path sampling, and the common safe-fraction search for a paired left/right command. Each project supplies its own collision evaluator and continues to use its existing `FullBodyPoseController` as the only skeleton writer. This removes duplicate path stepping from the two project controllers without adding another hand or bone-control chain.

## Verification

| Consumer | Test | Result | Scope |
| --- | --- | --- | --- |
| Game03 | `UpperLimbBilateralMotionGuardTests` EditMode | 3 passed, 0 failed | Same fraction on both sides, all ten channels, unsafe start hold, and invalid-input rejection. |
| Game03 | `SavedPrefabsCrossBodyMidlineOnBothSidesWithStableElbowBranchAndLengths` PlayMode | 1 passed, 0 failed | Actual saved Game03 body and Elena hand Prefabs; both wrists crossed the midline, with no elbow branch flips and no opposite-wrist drift. This fixture explicitly disables the collision proxy, so it validates actual-bone response and continuity rather than collision limiting. |
| Game04 | `UpperLimbRuntimeInputFrameTests` EditMode | 7 passed, 0 failed | The consumer compiled and ran against the UPM package pinned to `49143f0`. |
| Game04 | `ActualLeftAndRightWristsCrossMidlineWithoutElbowBranchFlip` PlayMode | 1 passed, 0 failed | Saved `NeuralifeUpperLimbLab` scene, authored torso proxy, and actual Elena rig. Both sides crossed the midline through the collision-aware runtime path. |

Game03 measured maximum wrist position residuals of **9.999 mm left / 9.997 mm right** and orientation residuals of **3.988° / 3.980°**. Elbow branch flips and contralateral wrist drift were zero; maximum segment-length drift was under **0.18 μm**.

Game04 accepted and settled all **10/10** waypoints on each side. Both actual wrists crossed the body midline; collision penetrations, clamped waypoints, elbow branch flips, singular-band samples, and opposite-side drift were all zero. Maximum actual-to-FK wrist residual was **0 mm**, requested-target residual was **0.001 mm**, wrist orientation error was **0°**, and the smallest elbow radial magnitude was **144.394 mm**. Upper-arm length drift was at most **0.089 μm** and forearm drift at most **0.104 μm**.

The Game04 per-frame traces contain **1,054 NDJSON records per side**. They are gzip-compressed to keep the evidence package small; each compressed trace was decompressed and its SHA-256 checked against the original before the original temporary file was removed.

## Runtime images

Game03 saved-prefab run:

![Game03 left-arm midline crossing](visuals/left-cross-midline.png)

![Game03 bilateral midline crossing](visuals/bilateral-cross-midline.png)

Game04 collision-aware scene run:

![Game04 left-arm midline crossing](visuals/game04-left-cross-midline.png)

![Game04 right-arm midline crossing](visuals/game04-right-cross-midline.png)

## Limits and remaining B7 work

All commands and frames in these tests are software-simulated. They are not live headset or sensor measurements, patient performance, clinical ROM validation, or clinical outcomes. Wrist-target command ownership and the generic actual-rig port remain consumer-owned; this change advances B7 but does not complete the shared runtime.

## Artifacts

- `editmode-results.xml`, `playmode-results.xml`, and `midline-runtime.json`: Game03 results.
- `game04-editmode-results.xml`, `game04-collision-playmode-results.xml`, and the two `game04-scene-midline-*-runtime.json` files: Game04 results and residuals.
- `game04-scene-midline-left-v4.ndjson.gz` and `game04-scene-midline-right-v4.ndjson.gz`: losslessly compressed per-frame motion traces.
- `visuals/`: four diagnostic views of the actual saved rigs after the tested runs.
- `SHA256SUMS.txt`: SHA-256 hashes for all evidence artifacts in this directory.
