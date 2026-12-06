# R56 forearm motion validation

## Scope and baseline

- Authorized R20 source baseline: `a0fb6473cadd44de2255b57c502783893540dea2`.
- Isolated worktree baseline: `f2d356c284cd36438a4aef5f933de8e74b09bb53`.
- Branch: `codex/upper-limb-forearm-r1`; Unity `2022.3.62f3c1`.
- No production runtime, scene, prefab, mesh, skin, BindPose, Host, or Router files were changed.
- Added one PlayMode test and evidence under `evidence/R56/`; see `baseline-manifest.json` for protected file GUIDs and ownership records.

## Algorithm and call chain

The test loads the saved `NeuralifeUpperLimbLab` scene in Play Mode, waits for its `BilateralUpperLimbController` and `FullBodyPoseController` bindings, and uses the existing `TrySetJointAngles` API to hold elbow flexion at 90 degrees while requesting forearm pronation at +45 and -45 degrees on each side. It waits for a low-velocity motion frame, compares the actual Elena elbow/forearm and wrist transforms with `UpperLimbKinematics.TryForward`, and measures segment lengths, proximal drift, and opposite-arm drift. The controller's v4 motion frames and measured transforms are exported as JSON and NDJSON.

This is software-driven validation using simulated joint targets. `hasMeasuredInput` is false; no participant, hardware sensor, or human-motion claim is involved.

## Results

- Left and right sides each accepted both +45 and -45 degree requests without ROM clamping.
- Actual signed local forearm-axis twist matched the mirrored convention on both sides.
- Forearm and wrist FK rotation residuals were 0 degrees in all four cases.
- Upper-arm rotation and elbow-position drift were 0; wrist-position drift was at most `1.08e-7 m`.
- Upper-arm and forearm length drift were at most `1.20e-7 m`.
- Opposite-arm elbow and upper-arm rotation drift were 0; opposite wrist-position drift was at most `1.31e-7 m`.
- Test harness limits are `0.0001 m`, `0.05 degrees`, and `0.0005 m` for position, rotation, and segment length. These are software-test tolerances for this harness, not clinical standards or an independently frozen acceptance benchmark.

## Verification artifacts

- PlayMode XML: `upper-limb-forearm-playmode.xml` — 1/1 passed, 0 failed, 0 skipped; duration `3.5067 s`.
- EditMode XML: `upper-limb-forearm-editmode.xml` — 2/2 passed, 0 failed, 0 skipped; bilateral wrist quaternion decomposition cases.
- Detailed measurements: `elena-forearm-pronation-r1.json`.
- Motion-frame trace: `elena-forearm-motion-frames-r1.ndjson`.
- Unity Editor opened the saved scene and displayed its Elena full-body rig in Play Mode. The live view was shown during this task, but the CUA screenshot API did not persist a PNG into this evidence directory.

## Limits and production decision

This increment validates the existing FK forearm pronation/supination path on the saved bilateral Elena rig. It does not validate shoulder/elbow IK, cross-body reach, transitions, singularities, tracking loss, task interaction, or measured human motion. The default Unity lab scene was inspected visually; the tests provide the pose-specific runtime measurements.

**Production conclusion: not ready for a unified production release.** This is one bounded A2 validation increment and needs the remaining kinematics, continuity, recovery, and independent benchmark work before production acceptance. The Blackboard manifest recorded `SAFE_STOP`; no formal cycle was started and no merge or submission was made.
