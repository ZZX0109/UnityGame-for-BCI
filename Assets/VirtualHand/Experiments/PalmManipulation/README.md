# R17 Palm Manipulation Labs

This directory contains the deterministic Unity 2022.3 experiments for
`GLM-H10-151` (palm-relative translation) and `GLM-H10-152`
(palm-relative rotation).

## Open and run

- Open `PalmTranslationLab.unity` for Sphere, Cube and Cylinder translation.
- Open `PalmRotationLab.unity` for Sphere and marked Cylinder rotation.
- Enter Play Mode to loop the selected deterministic trajectory. Change
  `previewTrajectoryIndex` on `PalmManipulationRecorder_REPLAY` to inspect a
  different trajectory.
- Use the recorder component's **Export Deterministic Palm Manipulation
  NDJSON** context menu to regenerate the scene's data.
- Use **Neuralife > Virtual Hand > Build R17 Palm Manipulation Labs** to
  deterministically rebuild both scenes and both data files.

Both scenes instantiate the actual
`Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab`. The palm frame is
the native Elena `hand.R_02` transform resolved by `ElenaSkinContactSampler`.
It serves as the rigid experiment reference frame. The live XR controller and
wrist components are disabled on these prefab instances so their visibility and
pose policies do not interfere with replay.

## Coordinates and time

Unity world positions are treated as metres. The Elena left hierarchy contains
mirrored/non-unit FBX scale, so the exported palm-relative position is computed
from a rigid pose only:

```text
p_palm = inverse(q_palm_world) * (p_object_world - p_palm_world)
q_relative = inverse(q_palm_world) * q_object_world
q_delta = inverse(q_relative_initial) * q_relative_current
```

`Transform.InverseTransformPoint` is deliberately not the metre-valued source.
Quaternions use XYZW order. Quaternion comparison uses whole-quaternion `q/-q`
equivalence and never per-component sign selection.

Each row is identified and paired by
`trajectory_id + sample_id + source_epoch + timestamp_s`. Palm and object poses
are read in the same capture call. There is no index-based pairing and no time
interpolation in this version; a timestamp mismatch is explicitly invalid.

## Deterministic trajectories

Translation includes palm X/Y/Z, diagonal motion, synchronous palm/object
translation, moving palm with the object world-fixed, and an object fixed in
the palm frame while the palm moves and rotates.

Rotation includes palm X/Y/Z axes, a compound palm axis, synchronous palm and
object rotation, fixed palm-relative orientation, and relative object
rotation. The recorder exports both the contract `q_delta` and a palm-frame
delta used to label the reported palm-frame rotation axis.

## Data

- `PalmTranslationSamples.ndjson`: 77 rows, 7 trajectories x 11 samples.
- `PalmRotationSamples.ndjson`: 77 rows, 7 trajectories x 11 samples.

Every row contains the raw palm/object world poses required to independently
recompute the relative pose. It also contains expected replay rotation fields,
observed/expected cumulative rotation, cumulative angular error, and
cumulative relative translation path. The source label for all rows is `REPLAY`.

An ideal sphere has no geometry-observable orientation. A symmetric cylinder
exposes its axis but not axial spin unless the off-axis asymmetric
`OrientationMarker` is enabled. Marker world and object-local poses are
exported when present.

No Rigidbody joint, contact state machine, grasp coordinator, IK/FK, hand
driver or source-authority implementation is added by these labs.
