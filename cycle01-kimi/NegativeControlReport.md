# K12 Negative Control Report

These checks prove that the audit can reject incorrect mappings and invalid production input. N5 deliberately swaps `index_02` and `middle_02` paths in a cloned in-memory profile assigned to a real Elena instance; production assets and runtime scripts are not modified.

| ID | Result | Acceptance rule | Actual Transform evidence |
|---|---|---|---|
| N1-index-pip-only | PASS | target >0.1 deg; MCP/DIP <=0.03 deg | `target=93.20811; other=0` |
| N2-middle-pip-index-quiet | PASS | all index local deltas <=0.03 deg | `max=0` |
| N3-opposition-tip-relationship | PASS | thumb-index endpoint distance decreases | `before=0.1061597; after=0.07164664` |
| N4-index-spread-other-fingers-quiet | PASS | middle/ring/little local deltas <=0.03 deg | `max=0` |
| N5-swapped-index-middle-pip-detected | PASS | healthy/corrupt matrix distance >1 deg and both affected rows differ | `signature=37.33678; index=19.07536; middle=18.26143` |
| N6-fixed-channel-stops-local-response | PASS | fixed PIP <=0.03 deg while others move; release >0.1 deg | `fixed=0; released=69.90607` |
| N7-bilateral-isolation | PASS | opposite-hand local deltas <=0.03 deg | `right=0; left=0` |
| N8-invalid-input-rejected | PASS | NaN/Infinity/out-of-range/wrong-length preserve last trusted controls and bones | `case0:drift=0,preserved=True;case1:drift=0,preserved=True;case2:drift=0,preserved=True;case3:drift=0,preserved=True;` |

N1/N2 isolate PIP from adjacent joints and fingers. N3 measures thumb/index endpoints. N4 checks spread isolation. N5 requires the influence signature to change after deliberate corruption. N6 distinguishes local PIP response from parent-driven world motion. N7 uses different left/right inputs. N8 checks NaN, Infinity, below-range, above-range and wrong-length arrays.
