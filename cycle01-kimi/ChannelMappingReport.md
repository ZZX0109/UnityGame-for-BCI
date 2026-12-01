# K12 Channel Mapping Report

## Scope and evidence source

- Baseline: `34457cc26c26af2785824053ca2e6cb9390220d4` (`Integrate typed bilateral replay with the authored Elena rigs`).
- Real assets instantiated by Unity: `Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab` and `ElenaHand_R.prefab`.
- Profile: `ElenaNativeRig_R.asset`; 69 imported Transform bones per hand.
- Driver: production `HandRigDriver.SetControls`; no test FK solver, no substitute skeleton and no `LastControls`-only assertions.
- Neutral = `Profile.openControls`. Each channel uses Neutral plus Low=0, Mid=0.5 and High=1 while the other 19 stay neutral.
- Matrix rule: max absolute Quaternion.Angle from Neutral across Low=0, Mid=0.5, High=1.

## Frozen measurement thresholds

- No-motion threshold: **0.029999999329447746 deg**, matching the existing R11 actual-rig Transform comparison and covering quaternion serialization/readback noise.
- Measurable-active threshold: **0.10000000149011612 deg**, more than three times the no-motion threshold; it is not a requirement that unrelated joints be mathematically zero.
- Endpoint no-motion threshold: **0.000001 m**. Mirror comparison allows 0.000002 m position error and 0.05 deg reflected-axis error.
- Descendant world rotation caused by a parent is hierarchical motion, not local cross-talk. Ctrl/skin aliases and explicitly declared metacarpal/palm coupling are reported separately.

## 20-channel actual readback

| ID | Semantic | Neutral | Direct bindings | Left local readback | Right local readback | Left responding bones | Right responding bones |
|---:|---|---:|---:|---:|---:|---:|---:|
| 0 | Thumb.CMC.flexion | 0.0 | 1 | 1/1 | 1/1 | 1 | 1 |
| 1 | Thumb.MCP.flexion | 0.0 | 2 | 2/2 | 2/2 | 4 | 4 |
| 2 | Thumb.IP.flexion | 0.0 | 1 | 1/1 | 1/1 | 3 | 3 |
| 3 | Thumb.opposition | 0.5 | 1 | 1/1 | 1/1 | 1 | 1 |
| 4 | Index.MCP.flexion | 0.0 | 1 | 1/1 | 1/1 | 4 | 4 |
| 5 | Index.PIP.flexion | 0.0 | 1 | 1/1 | 1/1 | 2 | 2 |
| 6 | Index.DIP.flexion | 0.0 | 1 | 1/1 | 1/1 | 3 | 3 |
| 7 | Index.spread | 0.5 | 1 | 1/1 | 1/1 | 1 | 1 |
| 8 | Middle.MCP.flexion | 0.0 | 1 | 1/1 | 1/1 | 4 | 4 |
| 9 | Middle.PIP.flexion | 0.0 | 1 | 1/1 | 1/1 | 2 | 2 |
| 10 | Middle.DIP.flexion | 0.0 | 1 | 1/1 | 1/1 | 3 | 3 |
| 11 | Middle.spread | 0.5 | 1 | 1/1 | 1/1 | 1 | 1 |
| 12 | Ring.MCP.flexion | 0.0 | 1 | 1/1 | 1/1 | 4 | 4 |
| 13 | Ring.PIP.flexion | 0.0 | 1 | 1/1 | 1/1 | 2 | 2 |
| 14 | Ring.DIP.flexion | 0.0 | 1 | 1/1 | 1/1 | 3 | 3 |
| 15 | Ring.spread | 0.5 | 1 | 1/1 | 1/1 | 1 | 1 |
| 16 | Little.MCP.flexion | 0.0 | 1 | 1/1 | 1/1 | 4 | 4 |
| 17 | Little.PIP.flexion | 0.0 | 1 | 1/1 | 1/1 | 2 | 2 |
| 18 | Little.DIP.flexion | 0.0 | 1 | 1/1 | 1/1 | 3 | 3 |
| 19 | Little.spread | 0.5 | 1 | 1/1 | 1/1 | 1 | 1 |

**Channels without measurable real-bone response:** none.

### Declared association categories

- `direct-profile-binding`: path occurs in `ElenaNativeRigProfile.bindings` for this control.
- `authored-ctrl-skin-alias`: open and closed local rotations match a directly bound bone; this identifies duplicated authored Ctrl/skin chains without assuming they are independent degrees of freedom.
- `driver-declared-metacarpal-mcp-coupling`: native `_base` bones are assigned the same MCP control by `NativeFlexControlForName`.
- `driver-declared-shared-palm-flexion`: `hand.R.001` follows the mean of the four MCP controls (`NativeFlexWeight(-2)`).
- `hierarchical-world-motion-only`: the bone is a descendant of a bound bone; only its world pose is expected to follow.
- Anything else above the no-motion threshold is listed as unlisted coupling, not silently accepted.

## Left/right anatomical mapping

The native path uses the same source-right bone-local open/closed rotations on both prefabs. The left prefab supplies the anatomical mirror through a negative root X scale. Validation compares complete bone axes and world positions under reflection across the YZ plane; it does not choose quaternion component signs to hide errors.

- Maximum corresponding local-rotation difference: **0.00000000 deg**.
- Maximum reflected world-position error: **0.0000000000 m**.
- Maximum reflected bone-axis error: **0.00000000 deg**.

Detailed per-bone evidence: `MirrorMeasurements.csv` and `BilateralInfluenceComparison.csv`.

## Traceability files

`ChannelPerturbations.csv` contains every Neutral-relative Low/Mid/High bone readback. `LeftHandInfluenceMatrix.csv`, `RightHandInfluenceMatrix.csv` and `ControlInfluenceMatrix.csv` contain the local-rotation matrices; separate world matrices are also supplied.
