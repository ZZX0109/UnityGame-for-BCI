# SHARED-MOTION-R10 — Game04 arm-only proxy collision and recovery

## Scope

This is a Game04-only, arm-and-hand PlayMode check. It loads the existing upper-limb lab scene, swaps the body renderer to the bare shoulder-cut arm mesh, enables only that arm mesh and the two hand renderers, and holds the saved body-space anchor and trunk capsule proxy fixed. Game04's existing `FullBodyPoseController` remains the only skeleton writer. No torso motion or whole-body dynamics are authored, and no second bone writer is introduced.

The trunk capsule is a geometric proxy used by `UpperLimbCollisionEvaluator`. It is not a Unity Collider contact result, a model of tissue, or clinical evidence. Inputs are software-simulated.

## Result

Unity 2022.3.62f3c1 PlayMode, final focused run passed **1/1**:

`Neuralife.VirtualHand.PlayTests.Game04ArmTrunkProxyCollisionPlayModeTests.ArmOnlyAdapterLimitsStaticTrunkProxyPathsAndRecoversOnBothSides`

Both side-specific unsafe targets were classified as proxy penetration. Each adapter emitted `CollisionMotionLimited`; sampled bone output remained within the configured contact band, then a safe return emitted `CollisionMotionReleased` and recovered the wrist to its saved start pose. The other wrist remained effectively stationary.

The configured penetration-classification tolerance is 5 mm. Negative clearance within that tolerance can still be classified as Contact and represents small overlap between geometric proxy capsules; this is not a zero-overlap guarantee, Unity Collider result, or tissue-contact measurement.

| Readback | Left | Right |
| --- | ---: | ---: |
| Requested proxy clearance | −92.130 mm | −30.769 mm |
| Minimum sampled proxy clearance | −4.993 mm | −4.993 mm |
| Maximum FK residual from actual elbow/wrist bones | 0.000150 mm | 0.000182 mm |
| Maximum upper-arm/forearm segment-length residual | 0.000149 mm | 0.000149 mm |
| Opposite-wrist drift | 0.000 mm | 0.025 mm |
| Wrist residual after recovery | 0.169 mm | 0.162 mm |
| Motion limited / released / recovered | Yes / Yes / Yes | Yes / Yes / Yes |
| Actual readback samples, including return | 33 | 33 |

The neutral-arm proxy evaluation began in `Contact` at −0.950 mm; this is an evaluator status within its tolerance, not a claim of physical contact. The body-space anchor and both proxy landmarks had zero measured drift. `game04-arm-trunk-proxy-collision-runtime.json` records each sample's output joint angles, actual elbow and wrist positions in metric body coordinates, and proxy clearance through the excursion and recovery.

## Reproduction and artifacts

Run the focused PlayMode filter listed above in the Game04 project using Unity 2022.3.62f3c1. `game04-arm-trunk-proxy-collision-playmode-final.xml` is the authoritative final result; its paired `.log` is the Unity log. Earlier exploratory result pairs are retained with their original filenames for audit. `SOURCE-SHA256SUMS.txt` pins the added test source and Unity meta file. `SHA256SUMS.txt` covers the result, runtime evidence, and retained attempt logs/XML.

## Source baseline and boundary

Prototype worktree HEAD at verification: `1369549cc5722f6937110519369be06ede48e3c8` (detached). The test/evidence additions are uncommitted. Existing unrelated prototype worktree changes were left intact. No commit, merge, push, or release was made. This closes the Game04 static trunk-proxy collision/recovery evidence gap only; it does not complete cross-project integration or validate Unity physics, unsampled paths, tissue contact, or patient outcomes.

