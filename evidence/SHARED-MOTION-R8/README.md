# SHARED-MOTION-R8 — Reverse-side tracking-loss isolation

## Scope
Arm-only validation. The body-space anchor remains fixed; no torso, leg, or full-body motion is authored. Each project continues to use its existing `FullBodyPoseController` as the only skeleton writer. Input data in these tests is simulated, not measured from a device or patient.

R8 complements R7 by losing the right-side stream while refreshing the left-side stream, then restoring right-side input. The arm skeletons are read back from the actual Game03 arm-only rig and the Game04 arm-only mesh.

## R8 results
Both Unity 2022.3.62f3c1 PlayMode tests passed 1/1. Each records 30 samples at 60 Hz and uses a 220 ms freshness limit.

| Project | Right wrist drift during stale hold | Left wrist movement while right is held | Right wrist movement after recovery | Max FK residual | Max segment residual | Body anchor drift |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Game03 | 0 m | 0.055251 m | 0.069961 m | 3.1195e-7 m | 1.7881e-7 m | 0 m / 0 deg |
| Game04 | 0 m | 0.030560 m | 0.028632 m | 2.4756e-7 m | 2.3842e-7 m | 0 m / 0 deg |

Both runs recorded tracking-lost and tracking-recovered receipts, fresh left-side stream state throughout the right-side hold, and a fresh recovered right-side motion frame. These are software simulation results, not clinical outcomes.

The Game04 right-loss case was rerun after the R9 controller change. The source hash manifest covers the test source, project adapter, bone writer, shared runtime, and kinematics used by both sides.

## Reciprocal R7 results
The earlier R7 tests lost the left-side stream while the right-side stream continued; those tests also passed 1/1 in each project. Held-left wrist drift was 0 m; right wrist movement during the hold was 0.055263 m (Game03) and 0.030533 m (Game04); recovery movement was 0.069995 m and 0.028651 m. Maximum FK residuals were 2.8116e-7 m and 2.8971e-7 m, respectively. The Game04 left-loss case was rerun after the R9 controller change.

## Exact source baselines and current worktree heads
- Game03 protected reference: `50a69610f9e31c1f588e11db49360a1c883a38ef`
- Game03 prototype worktree: `3066e1d52f2a983b8c293f1adbae4f990add3b85`
- Game04 protected reference: `a0fb6473cadd44de2255b57c502783893540dea2`
- Game04 prototype worktree: `1369549cc5722f6937110519369be06ede48e3c8`

The corresponding R75 and R58 reference commits are ancestors of their project prototype heads; the prototype worktrees remain uncommitted. No merge, push, or release was performed.