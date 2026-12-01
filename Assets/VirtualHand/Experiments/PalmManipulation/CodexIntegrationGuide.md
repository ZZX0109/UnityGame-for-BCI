# Codex Integration Guide

## Runtime boundary

`PalmRelativePoseSample.TryCapture` is the only Transform read boundary shared
by translation and rotation. It reads the palm and object in one call and
produces an immutable rigid-pose sample. Consumers should retain these keys:

```text
ObjectId, TargetId, Hand, SourceEpoch,
TrajectoryId, SampleId, TimestampS,
PalmRelativePosition, PalmRelativeRotation
```

Do not feed replay object motion into `HandInputRouter`, `HandRigDriver`, the
contact state machine or tracking source authority. The recorder is an
experiment observer/replay driver only.

The H09 and H10 builders keep the original Elena prefab links. Their scene
instances omit the live host and disable controller, router, tracked-provider
and wrist components. H09 and H10 share the rigid palm-frame conversion. Their numeric
object IDs are scoped to each scene. Joining rows across scenes requires
matching target identity and experiment context, even when an ID is reused.

## Pairing and timing

Join data on `(trajectory_id, sample_id, source_epoch, timestamp_s)`. Do not
join array rows by position. The current recorder requires same-tick palm and
object poses within `timestampToleranceS` and performs no interpolation.

If an integration later needs interpolation, add it before
`PalmRelativePoseSample.TryCreate`, document a maximum time gap, use linear
position interpolation and shortest-path quaternion SLERP, and retain the two
source timestamps. Do not silently widen the current tolerance.

## Independent recomputation

From every valid NDJSON row:

```text
p_rel = inverse(q_palm_world) * (p_object_world - p_palm_world)
q_rel = normalize(inverse(q_palm_world) * q_object_world)
q_delta = normalize(inverse(q_rel_initial) * q_rel)
q_delta_palm = normalize(q_rel * inverse(q_rel_initial))
```

Treat `q` and `-q` as one rotation. `rotation_axis_palm_unit` is derived from
`q_delta_palm`; `delta_quaternion_xyzw` remains the specified right-delta
contract. `expected_*` fields come from deterministic replay plans and permit
external computation of instantaneous and cumulative error.

## Future physical grasping

For a later Rigidbody constraint, consume the valid palm-relative target pose
only after the existing `BimanualGraspCoordinator` has selected ownership.
Keep the coordinator's ObjectId/hand authority unchanged. A future physics
adapter may use:

```csharp
Pose desiredWorld = new Pose(
    palm.position + palm.rotation * sample.PalmRelativePositionM,
    palm.rotation * sample.PalmRelativeRotation);
```

That adapter is intentionally outside R17: these scenes create no joint,
change no Rigidbody ownership and infer no contact force.

## Observability gate

- Sphere: Transform orientation may be recorded, but surface geometry provides
  no orientation observation.
- Symmetric cylinder: the local Y axis is observable; axial spin is not.
- Marked cylinder: axial spin is observable only when the marker exists off the
  local Y symmetry axis. Consume the exported marker pose as evidence.

Never promote a geometry-unobservable orientation to a measured pose merely
because Unity stores a Transform quaternion.
