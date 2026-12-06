# Anatomical Lab Spatial Wrist Control

## Scope and exact build

- Tested source commit: `aee89ef04d5ca2c785b07855535f908f0c6db6eb`.
- Implementation and PlayMode assertions were added in `83e5dc824799159cbb0325dfbfd6a2d596aadad4`; `aee89ef04d5ca2c785b07855535f908f0c6db6eb` fixes the scene-root tracking-origin binding discovered by the first PlayMode run.
- Test project: Unity 2022.3.62f3c1, detached clean worktree at the tested commit.
- Runtime source: `Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandResponseLab.cs`.
- Runtime test: `Assets/VirtualHand/Tests/PlayMode/AnatomicalHandResponseLabPlayModeTests.cs`.

## Runtime path and behavior

Each side keeps its own 20 normalized finger controls and optional spatial wrist draft. A wrist pose is expressed as tracking-origin position in metres and an XYZW quaternion. The lab rejects non-finite positions, non-finite quaternions, and zero-length quaternions without changing the draft.

Accepted poses travel in the side-specific `AuthorizedHandInputFrame` with MANUAL source identity, epoch, revision and timestamp. The lab advances its accepted cache only after Host admission. The existing `HandInputRouter` exposes that accepted pose to `ControllerHandPair.TryGetTrackedWrist`; the existing `FirstPersonWrist.ApplyCalibratedWristPose` remains the transform writer. The lab only reads the resulting wrist root back in tracking-origin coordinates. There is no additional writer.

The scene places `FirstPersonHands` at the root, so its pair has no parent by default. When `trackingOrigin` is unset, the lab binds the existing pair transform as the tracking origin; when a parent exists, it binds that existing parent. The initial run at `83e5dc824799159cbb0325dfbfd6a2d596aadad4` caught this scene setup issue and failed at binding. The failure XML, log and run manifest are preserved under `initial-binding-failure/`. The fix passed the same targeted PlayMode case at the tested SHA above.

`SaveCurrentPose` and `RestoreSavedPose` now include both the accepted finger controls and accepted spatial wrist pose. Capture schema v2 records selected and wrist source identity, epoch/revision, requested wrist pose, and actual applied wrist-root readback.

## Verification

Targeted clean-worktree runs at `aee89ef04d5ca2c785b07855535f908f0c6db6eb`:

| Platform | Assembly / filter | Result |
| --- | --- | --- |
| EditMode | `Neuralife.VirtualHand.Tests` / `AnatomicalHandResponseLabTests` | 4 passed, 0 failed |
| PlayMode | `Neuralife.VirtualHand.PlayTests` / `AnatomicalHandResponseLabPlayModeTests` | 1 passed, 0 failed |

The PlayMode case loaded `AnatomicalHandLab.unity`, found one Host, one Router and two existing `HandRigDriver`s, exercised independent left and right wrist motion, and checked that finger controls on the other side remained unchanged. It also checked invalid-pose rejection, save/restore, routed provenance and refusal/recovery while the Router was disabled.

The captured pose is `captures/20261206T202007072Z-c3f8666e7237499a90552e005de645f5.json`. It records schema `neuralife.anatomical-hand.response.v2`; left input source `Manual` / `anatomical-hand-lab.manual`, epoch 2, revision 5; wrist source `Manual` with the same source ID, epoch 2, revision 5; applied left wrist position `(0.025, -0.012, 0.018)` m; and a valid applied quaternion readback. Each Elena hand mesh has 16,330 vertices and 28,994 triangles. The captured left mesh displacement RMS is 0.0008204474 m; the right mesh remains at 0 m displacement in that left-pose capture. Raw mesh SHA-256 values are recorded in the PlayMode XML and `SHA256SUMS.txt`.

The PlayMode assertions also move the right wrist independently after this left-pose capture and verify the left wrist stays fixed. That runtime assertion is in the XML; the saved JSON is the earlier left-pose sample, not a simultaneous two-wrist sample.

## Evidence limits and open work

Evidence grade: `SOFTWARE_REAL_ELENA_SCENE`. This is a Unity software run with the Elena asset and a MANUAL software source. It does not establish real tracker/device, participant, clinical, contact, grasp, anatomical wrist-constraint, or latency performance. Wrist inputs are checked for finite position and a normalizable quaternion; anatomical workspace limits and IK constraints remain future work.

The XML, Unity logs, run manifests, baseline and pose JSON, raw mesh binaries, and initial failed binding run are stored beside this README. `SHA256SUMS.txt` hashes the evidence files other than itself and this README.
