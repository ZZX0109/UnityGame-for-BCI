# HAND-CHAIN-ROUTE-R1 — Game04 arm + hand integration

## Scope

Arm and hand only. The test asserts FixedReference; torso/body space is only a fixed reference. No trunk or whole-body motion command is submitted. Game04 retains its existing arm adapter, HandInputHost/HandInputRouter, and sole arm-bone writer.

For each side, the test submits shoulder flexion/abduction/axial rotation, elbow flexion, forearm pronation, wrist flexion/deviation, and open/fist hand controls through the existing route. It reads back the real upper-arm, elbow, wrist, and finger bones. Inputs are software-simulated.

## Result

Unity 2022.3.62f3c1 targeted PlayMode r10: **1/1 passed**. Both side frames were accepted. The clear left target passed through unchanged. The right proximal pose was limited by the geometric capsule proxy while its distal rotations and hand control remained effective.

| Channel (degrees) | Left requested → final output | Right requested → final output |
| --- | ---: | ---: |
| Shoulder flexion | 24.0 → 24.0 | 22.0 → 1.6998 |
| Shoulder abduction | 8.0 → 8.0 | −7.0 → −1.0045 |
| Shoulder axial rotation | 6.0 → 6.0 | −5.0 → −0.8190 |
| Elbow flexion | 131.5173 → 131.5173 | 129.5173 → 120.7062 |
| Forearm pronation | 15.0 → 15.0 | −12.0 → −12.0 |
| Wrist flexion | 8.0 → 8.0 | −7.0 → −7.0 |
| Wrist radial/ulnar deviation | 5.0 → 5.0 | −4.0 → −4.0 |

| Actual rig readback | Left phase | Right phase |
| --- | ---: | ---: |
| Wrist-bone travel | 130.903 mm | 10.879 mm |
| Elbow relative rotation | 19.1876° | 12.0580° |
| Wrist-bone rotation delta | 54.3571° | 17.3242° |
| Opposite wrist drift | 0 mm | 0 mm |
| Collision proxy status | Clear, 34.918 mm clearance | Contact, −4.998 mm clearance; proximal pose limited |


Across both phases, the maximum arm segment-length residual was 0.0000894 mm and the maximum wrist-hand seam residual was 0.000268 mm. The right-side metric-segment-capsules-v1 evaluator changed the proximal channels at its contact band. At the saved 5 mm tolerance, the −4.998 mm Contact clearance indicates a small overlap between geometric proxy capsules; the guard does not claim zero overlap. The result is not Unity Collider contact or real tissue contact. Wrist-bone rotation delta is the compounded movement from the complete shoulder-to-wrist target, not an isolated single-axis measurement. The seam metric compares each real body wrist bone with the existing hand-rig wrist landmark in both movement phases. All five real fingertip distances changed with open/fist controls; opposite-side fingertips remained within the 4 mm software assertion. These results are software measurements, not patient or clinical outcomes.

## Diagnostic note

The r7 attempt incorrectly required requested right shoulder rotation to equal final output during proxy contact. The r8 test corrected that assertion and recorded requested versus proxy-limited values, exposing that a single fraction also reduced pronation and wrist rotations whose geometry was safe. The r10 guard now samples the distal-only path and preserves those requested rotations when that path is clear, while still constraining proximal channels. Earlier r7/r8/r9 logs and XML files remain available as diagnostic history; r10 is authoritative.

## Version and reproduction

- Prototype HEAD: 1369549cc5722f6937110519369be06ede48e3c8; prototype changes remain uncommitted.
- Filter: Neuralife.VirtualHand.PlayTests.UpperLimbHandChainRoutePlayModeTests.AdapterHandControlsReachRealBilateralFingerBonesIndependently
- Authoritative XML/log: game04-playmode-arm-hand-integration-r10.xml / game04-arm-hand-integration-r10.log.
- runtime-report.json records requested/final joint angles, proxy model/status/clearance, actual bone motion, seam/segment residuals, finger distances, fixed reference, and simulated route.
- Earlier exploratory XML/log files are retained; r10 is authoritative.
- SOURCE-SHA256SUMS.txt and SHA256SUMS.txt cover the test source and retained evidence files.
