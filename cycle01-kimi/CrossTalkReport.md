# K12 Cross-Talk Report

## Decision rule

A multi-bone response is not automatically a failure. The audit separates direct bindings, authored aliases, metacarpal/MCP coupling, shared palm closure and parent-to-child world motion from non-target-finger local motion.

| Side | ID | Semantic | Maximum non-target-finger local delta (deg) | Unlisted local couplings |
|---|---:|---|---:|---|
| left | 0 | Thumb.CMC.flexion | 0.00000000 | none |
| left | 1 | Thumb.MCP.flexion | 0.00000000 | none |
| left | 2 | Thumb.IP.flexion | 0.00000000 | thumb_Ctrl_03.R_07|thumb_tip.R_048 |
| left | 3 | Thumb.opposition | 0.00000000 | none |
| left | 4 | Index.MCP.flexion | 0.00000000 | none |
| left | 5 | Index.PIP.flexion | 0.00000000 | none |
| left | 6 | Index.DIP.flexion | 0.00000000 | index_tip.R_044 |
| left | 7 | Index.spread | 0.00000000 | none |
| left | 8 | Middle.MCP.flexion | 0.00000000 | none |
| left | 9 | Middle.PIP.flexion | 0.00000000 | none |
| left | 10 | Middle.DIP.flexion | 0.00000000 | middle_tip.R_045 |
| left | 11 | Middle.spread | 0.00000000 | none |
| left | 12 | Ring.MCP.flexion | 0.00000000 | none |
| left | 13 | Ring.PIP.flexion | 0.00000000 | none |
| left | 14 | Ring.DIP.flexion | 0.00000000 | ring_tip.R_046 |
| left | 15 | Ring.spread | 0.00000000 | none |
| left | 16 | Little.MCP.flexion | 0.00000000 | none |
| left | 17 | Little.PIP.flexion | 0.00000000 | none |
| left | 18 | Little.DIP.flexion | 0.00000000 | pinky_tip.R_047 |
| left | 19 | Little.spread | 0.00000000 | none |
| right | 0 | Thumb.CMC.flexion | 0.00000000 | none |
| right | 1 | Thumb.MCP.flexion | 0.00000000 | none |
| right | 2 | Thumb.IP.flexion | 0.00000000 | thumb_Ctrl_03.R_07|thumb_tip.R_048 |
| right | 3 | Thumb.opposition | 0.00000000 | none |
| right | 4 | Index.MCP.flexion | 0.00000000 | none |
| right | 5 | Index.PIP.flexion | 0.00000000 | none |
| right | 6 | Index.DIP.flexion | 0.00000000 | index_tip.R_044 |
| right | 7 | Index.spread | 0.00000000 | none |
| right | 8 | Middle.MCP.flexion | 0.00000000 | none |
| right | 9 | Middle.PIP.flexion | 0.00000000 | none |
| right | 10 | Middle.DIP.flexion | 0.00000000 | middle_tip.R_045 |
| right | 11 | Middle.spread | 0.00000000 | none |
| right | 12 | Ring.MCP.flexion | 0.00000000 | none |
| right | 13 | Ring.PIP.flexion | 0.00000000 | none |
| right | 14 | Ring.DIP.flexion | 0.00000000 | ring_tip.R_046 |
| right | 15 | Ring.spread | 0.00000000 | none |
| right | 16 | Little.MCP.flexion | 0.00000000 | none |
| right | 17 | Little.PIP.flexion | 0.00000000 | none |
| right | 18 | Little.DIP.flexion | 0.00000000 | pinky_tip.R_047 |
| right | 19 | Little.spread | 0.00000000 | none |

## Unlisted coupling conclusion

- **left Thumb.IP.flexion**: thumb_Ctrl_03.R_07|thumb_tip.R_048.
- **left Index.DIP.flexion**: index_tip.R_044.
- **left Middle.DIP.flexion**: middle_tip.R_045.
- **left Ring.DIP.flexion**: ring_tip.R_046.
- **left Little.DIP.flexion**: pinky_tip.R_047.
- **right Thumb.IP.flexion**: thumb_Ctrl_03.R_07|thumb_tip.R_048.
- **right Index.DIP.flexion**: index_tip.R_044.
- **right Middle.DIP.flexion**: middle_tip.R_045.
- **right Ring.DIP.flexion**: ring_tip.R_046.
- **right Little.DIP.flexion**: pinky_tip.R_047.

The shared palm and metacarpal responses remain visible in `MatrixRecords.csv` even when classified as declared. Their presence is not removed from the matrix.

## Spread independence

| Side | Channel | Low MCP deg | High MCP deg | Low endpoint m | High endpoint m | Low away-dot m | High away-dot m |
|---|---|---:|---:|---:|---:|---:|---:|
| left | Index.spread | 9.999970 | 9.999970 | 0.018156 | 0.018156 | -0.172445 | 0.166291 |
| left | Middle.spread | 9.999970 | 9.999970 | 0.020074 | 0.020074 | -0.146779 | 0.123242 |
| left | Ring.spread | 9.999970 | 9.999970 | 0.019027 | 0.019027 | -0.166553 | 0.151483 |
| left | Little.spread | 9.999970 | 9.999970 | 0.014472 | 0.014472 | -0.126185 | 0.134214 |
| right | Index.spread | 9.999970 | 9.999970 | 0.018156 | 0.018156 | -0.172445 | 0.166291 |
| right | Middle.spread | 9.999970 | 9.999970 | 0.020074 | 0.020074 | -0.146779 | 0.123242 |
| right | Ring.spread | 9.999970 | 9.999970 | 0.019027 | 0.019027 | -0.166553 | 0.151483 |
| right | Little.spread | 9.999970 | 9.999970 | 0.014472 | 0.014472 | -0.126185 | 0.134214 |

Positive high away-dot and negative low away-dot mean the endpoint moves away from/toward the mean of the other three fingertips in hand-root coordinates. PIP/DIP local rotations and non-target fingers are separately gated by the Unity test.

## Thumb opposition

| Side | Neutral tip distance m | Low m | High m | Neutral separation deg | Low deg | High deg |
|---|---:|---:|---:|---:|---:|---:|
| left | 0.106160 | 0.144328 | 0.071647 | 35.925560 | 53.888350 | 17.962780 |
| right | 0.106160 | 0.144328 | 0.071647 | 35.925560 | 53.888350 | 17.962780 |

Opposition is evaluated by actual thumb/index endpoint geometry, not by a thumb quaternion alone. The high response uses the authored `ControlBinding.influence = 0.5` and is measured from actual Elena Transform readback.
