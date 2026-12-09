# COLLISION-AXIS-PRESERVATION-R1 — Game03 and Game04

## Scope

The shared guard and both project adapters are validated for **arms and hands only**. The torso/body-space and collision-proxy landmarks remain static references. No torso, leg, or whole-body motion is created. Game03 and Game04 keep their own adapters and existing FullBodyPoseController bone writers.

## Change

The geometric evaluator checks upper-arm and forearm segment capsules from shoulder, elbow, and wrist points. It does not use wrist orientation to test contact. The shared bilateral path guard now separates these channels:

- Shoulder, elbow, and supported clavicle channels follow the same bilateral safe fraction for the capsule-position path.
- Forearm pronation and wrist flexion/deviation follow a separately sampled distal-rotation path. When that path is safe, those angles stay at their requested values while the proximal path is limited.
- When the distal-only path is unsafe, the guard returns to the common bilateral fraction and samples across both positional and distal angular changes, so it does not skip an unsafe middle segment.

The FK model defines the forearm pronation axis parallel to the local elbow-to-wrist segment; wrist flexion/deviation change wrist orientation. The runtime still checks the sampled proxy path, and it continues limiting proximal channels at the contact band.

## Game03 evidence

- Targeted EditMode guard class: **5/5 passed**, including the configured −5 mm classification boundary, tolerated Contact clearance, pre-existing penetration recovery, unsafe-middle-path fallback, and invalid-input handling.
- Targeted PlayMode collision recovery: **1/1 passed** on both sides.
- Proxy clearance for the requested unsafe targets: −6.041 mm; observed minimum contact-band clearance: **−4.997 mm**.
- Default settings use a 5 mm contact margin and a 5 mm penetration-classification tolerance. Clearance from −5 mm through +5 mm may be labeled Contact, so the measured −4.997 mm is a small overlap between proxy capsules inside that configured tolerance. This is not a zero-overlap guarantee.
- Collision-limited and released events were observed on both sides; both recovered to their safe start poses.
- Maximum FK position residual: **0.000212 mm**; maximum segment-length residual: **0.000119 mm**; opposite-wrist drift: **0 mm**.
- The original R4 capture is preserved as game03-pre-existing-r4-collision-path-runtime.json. Earlier trajectories remain game03-collision-path-post-change.json and game03-collision-path-final-guard-r2.json; the latest shared-policy capture is game03-collision-path-shared-policy-r1.json. Pre-rerun XML/log and all authoritative results are retained.

## Game04 actual-rig evidence

Game04 shared-policy EditMode: **1/1 passed**; geometric-proxy recovery PlayMode: **1/1 passed** on both sides; real arm + hand route PlayMode: **1/1 passed**. In the arm + hand route, the right arm remained proxy-limited while pronation **−12°**, wrist flexion **−7°**, and wrist deviation **−4°** reached their requested values. Shoulder and elbow outputs remained constrained: shoulder flexion 22° → 1.6998°, elbow flexion 129.5173° → 120.7062°. The real wrist bone moved **10.879 mm** and rotated **17.324°**; maximum arm segment residual was **0.0000894 mm**, maximum wrist-hand seam residual **0.000268 mm**, and opposite-wrist drift **0 mm**.

The evaluator is metric-segment-capsules-v1. Its Contact status and negative clearance are geometric proxy results, not Unity Collider contact or real tissue contact. All movement inputs are software-simulated.

The shared decision helper is UpperLimbCollisionMotionGuard.IsSafeRelativeToStart. It applies the same configured-status tolerance in both adapters and rejects invalid/non-finite readings. A pose already classified as Penetration may move only without worsening beyond the 0.1 mm numerical comparison tolerance.

## Shared source and reproduction

- Game03 prototype HEAD: 3066e1d52f2a983b8c293f1adbae4f990add3b85.
- Game04 prototype HEAD: 1369549cc5722f6937110519369be06ede48e3c8.
- Shared UpperLimbBilateralMotionGuard.cs SHA-256 (identical in both embedded 0.4.0 packages): 7b04e13f08db71b38c515a31f457d2c19826fc3f65b5562edac7ddf7f6e1aa83.
- Shared clearance-policy source is identical in both embedded packages; both adapters call this policy.
- Game03 tests: game03-editmode-collision-policy-r2.xml / .log; game03-playmode-collision-policy-r1.xml / .log.
- Game04 tests: game04-editmode-collision-policy-r2.xml / .log, game04-playmode-proxy-shared-policy-r1.xml / .log, and game04-playmode-hand-chain-shared-policy-r1.xml / .log.
- Shared collision-policy SHA-256: 5423e46072dd56f5c34a45714e2f6a72e15d9986d6ed2d5a3dad87230fc73f8b.
- No commits, merges, pushes, or publication were made.
