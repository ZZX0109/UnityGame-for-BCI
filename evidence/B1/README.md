# Game04 Upper Limb Runtime Evidence — B1 Supplement

Date: 2026-12-08

Consumer branch: `codex/upper-limb-game04-shared-core-r1-20261208`

Consumer baseline: `76f6c1204d3befcd0984e8c0df78acb95dc07fc4`

Shared UPM package pin: `30e9cb9d0f24db24e46d0aa003f8519fa5564829`

Unity editor: `2022.3.62f3c1`

## What was verified

The saved `Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity` scene instantiates the Elena full-body rig and `BilateralUpperLimbController`. The `UpperLimbCorePlayModeTests` class passed **4/4** against that scene. The individual bilateral midline case also passed **1/1**.

The midline test searches the scene's configured ROM for a collision-guarded joint-space path, then sends ten direct anatomical joint targets through the runtime controller on each side. It measures the bound arm bones and opposite-side hold at each settled waypoint.

| Measure | Left arm | Right arm |
| --- | ---: | ---: |
| Wrist X, start → finish | −0.160 → +0.052 m | +0.160 → −0.052 m |
| Elbow branch flips | 0 | 0 |
| Samples inside 5 mm singular band | 0 | 0 |
| Minimum elbow radial distance | 0.1444 m | 0.1444 m |
| Maximum requested wrist residual | 0.00000060 m | 0.00000067 m |
| Maximum actual-to-FK wrist residual | 0.00000015 m | 0.00000031 m |
| Maximum upper-arm / forearm length drift | 0.00000015 / 0.00000016 m | 0.00000009 / 0.00000010 m |
| Opposite-side position / rotation drift | 0 m / 0° | 0 m / 0° |
| Collision penetration / ROM-clamped waypoints | 0 / 0 | 0 / 0 |

Inputs are simulated against the saved avatar. This is not participant or device data, and the scene's broad demonstration ROM is not a clinical range.

## Evidence files

- `game04-upper-limb-core-playmode-final.xml` — complete class result, 4/4 passed.
- `game04-midline-direct-joint-playmode.xml` — focused bilateral midline result, 1/1 passed.
- `game04-actual-prefab-bilateral-playmode.xml` — earlier focused bilateral FK publication result, 1/1 passed.
- `game04-midline-left-runtime-final.json` and `game04-midline-right-runtime-final.json` — per-waypoint bone and residual metrics.
- `game04-upper-limb-core-final-runtime.zip` — raw runtime traces and recovery / wrist-palm measurements from the final run.
- `game04-midline-safe-fk-ik-playmode.xml` — exploratory wrist-IK route result, retained as a limitation record.

## Limitation and next step

The exploratory wrist-IK route did not reproduce the collision-checked joint path: at its first left waypoint, IK requested 4.97° shoulder flexion while the collision guard held the output at 1.63° with `Contact` status and 0.0257 m wrist residual. The passing midline test therefore validates the direct anatomical joint-input path and actual bone response; it does **not** establish a collision-safe wrist-IK midline trajectory. Keep IK branch selection, elbow-pole continuity, and collision-aware wrist-target planning as open runtime work.

This scene is an isolated lab scene and is not listed in the current Game04 build settings. The evidence does not establish production-scene integration or deployment.

## SHA-256

| File | SHA-256 |
| --- | --- |
| `game04-upper-limb-core-playmode-final.xml` | `91273D13CF8F6C4D4E7E3948AAD3866AA7CF2D6B46D837BF3FC52FF73835662D` |
| `game04-midline-direct-joint-playmode.xml` | `2B5F4BBF789DDE3A952502E8CCD626E4CB3284E28AFEDD96E7ED5B9D20C4B77F` |
| `game04-upper-limb-core-final-runtime.zip` | `FE979EDEADE4032FBE22A3FC3175B3C6894127D789376C68629E39080EF40E88` |
| `game04-midline-left-runtime-final.json` | `05210ABD0A8C99AB622854834215A6D2B7DCF2377A658584B7473CFEFA7E1655` |
| `game04-midline-right-runtime-final.json` | `908314F3B2AFC9B8A72753F10334E6B0ADC3EC66C9610475C7F7FD20100AB196` |
