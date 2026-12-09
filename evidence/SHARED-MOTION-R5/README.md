# Neuralife arm-only shared wrist IK R5

## Scope

This increment develops the arm chain only. Torso and body-space remain a fixed reference; no trunk, lower-body, or full-body motion was added. Game03 and Game04 retain their existing FullBodyPoseController as the only skeleton writer.

## Change

UpperLimbRuntime now owns the shared body-space wrist-target solve path. It maps wrist orientation, calls the existing upper-limb IK solver, returns accepted joint targets in radians, and rejects PositionClamped results as unreachable. Its bilateral API exposes no accepted joint vector unless both requests succeed.

Each project adapter still converts its selected target reference frame into body-space, prepares rig geometry and current arm angles, stores accepted commands, and retains its own skeleton-write route. Single-side reference-frame refresh also uses the shared solver, so Game04 no longer accepts a clamped target during refresh.

## Verification

Unity version: 2022.3.62f3c1.

| Project | Compile check | Result |
| --- | --- | --- |
| Game03 | UpperLimb.Core source, VirtualHand runtime, and VirtualHand test assembly via Unity Roslyn response files | All exit code 0 |
| Game04 | UpperLimb.Core source, VirtualHand runtime, and VirtualHand test assembly via Unity Roslyn response files | All exit code 0; three pre-existing warnings in GraspLabGeometry, HandInputRouter, and HandTrackingFrameContract |

| Project | Focus | Result | XML |
| --- | --- | ---: | --- |
| Game03 | Shared runtime IK admission, EditMode | 3/3 passed | game03-runtime-ik-admission-editmode-final.xml |
| Game03 | Bilateral wrist admission atomicity, PlayMode | 1/1 passed | game03-bilateral-wrist-atomicity-playmode-retry.xml |
| Game03 | Arm-only bound rig: single and bilateral shared wrist IK, PlayMode | 2/2 passed | game03-shared-ik-bound-rig-playmode.xml |
| Game04 | Shared runtime IK admission, EditMode | 3/3 passed | game04-runtime-ik-admission-editmode.xml |
| Game04 | Bound arm rig: single and bilateral shared wrist IK, PlayMode at fixed 60 Hz | 2/2 passed | game04-shared-ik-bilateral-final-fixed-step.xml |

Both project pair tests first submit a reachable left target with an unreachable right target. The adapter rejects the pair, keeps both prior joint commands, and produces zero elbow/wrist bone drift. Each then submits two reachable targets and reads back both real arm chains after the shared motion update.

Game03's arm-only bound rig measured solver residuals of 4.087 mm and 1.009 mm, and actual wrist-to-target residuals of 4.127 mm and 1.005 mm. Elbow FK residuals were 1.05e-7 m and 1.22e-7 m; wrist FK residuals were 3.3e-8 m and 1.01e-7 m. The four upper-arm/forearm segment-length residuals were at most 1.19e-7 m. Accepted-pair elbow/wrist displacements were 12.496/32.368 mm on the left and 11.801/14.248 mm on the right. Rejected-pair bone drift and fixed body-anchor position/rotation drift were zero. No full-body animation was enabled.

Game04's fixed-step bound rig measured solver residuals of 1.268 mm and 0.469 mm, and actual wrist-to-target residuals of 1.640 mm and 0.836 mm. Elbow FK residuals were 6.3e-8 m and 1.27e-7 m; wrist FK residuals were 1.35e-7 m and 1.47e-7 m. Segment-length residuals were at most 8.9e-8 m. Accepted-pair elbow/wrist displacements were 15.932/23.785 mm on the left and 16.170/14.668 mm on the right. Rejected-pair bone drift and fixed body-anchor position/rotation drift were zero. These are software rig measurements, not patient or clinical evidence.

Historical failed attempts remain recorded: the earlier test fixture signature and filter errors, Game04 setup/teardown issues, and three paired-rig runs that exposed an overstrict assertion that a frame-by-frame IK re-solve must preserve the first solve's exact joint vector. The final Game04 test fixes the simulation step at 60 Hz and checks actual wrist-target, FK, segment, and refusal residuals. Only the final result rows above count as passed. Frozen R57, R58, B6 and B7 tests were not rerun.

## References

- Game03 worktree HEAD: 3066e1d52f2a983b8c293f1adbae4f990add3b85.
- Game04 worktree HEAD: 1369549cc5722f6937110519369be06ede48e3c8 (detached at this commit).
- Protected Game03-Repair HEAD: 50a69610f9e31c1f588e11db49360a1c883a38ef.
- Protected Game04 production HEAD: a0fb6473cadd44de2255b57c502783893540dea2.

No commits, merge, push, or release were made. This prototype increment is not completion of the long-term UpperLimbCore goal.

## Hash manifests

- SHA256SUMS.txt covers the R5 notes and retained Unity invocation logs; it omits itself.
- SOURCE-SHA256SUMS.txt records the changed shared runtime, both project adapters, and the focused tests, including both projects' bound-rig bilateral IK checks.
- PACKAGE-SHA256SUMS.txt records every file in both embedded package copies.

