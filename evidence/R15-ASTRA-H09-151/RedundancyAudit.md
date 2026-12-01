# R15-ASTRA-H09-151 Redundancy Audit

## Existing production responsibilities preserved

- `FingerContactStateMachine` remains the only per-finger contact state owner.
  The lab emits no `FingerContactEvent`.
- `BimanualGraspCoordinator` remains the only grasp/handover coordinator.
- `GraspConstraintCommandMapper` remains the preview-command mapping seam.
- `HandRigDriver` and `ElenaNativeRigProfile` are read only. No second driver,
  source authority, IK/FK path, or 20-channel mapping was added.
- Original Elena prefabs and meshes are not modified.

## New code with concrete consumers

- `GraspGeometryTarget` is one analytic component for sphere, box, cylinder,
  and finite plane. The scene builder, sampler, exporter, and tests consume it.
- `ElenaSkinContactSampler` is one read-only `SkinnedMeshRenderer.BakeMesh`
  sampler. It resolves actual distal skin weights, ten Elena tip transforms,
  and two native palm references. It does not duplicate the task-private hold
  fitting policy in `TaskController.ContactCalibration`.
- `GraspGeometryExporter` is the deterministic NDJSON boundary used by its
  context-menu entry, the scene builder, and tests.
- `GraspGeometryLabBuilder` is Editor-only asset generation and owns no
  gameplay state.

## Asset/configuration audit

- Exactly one reusable target prefab is added; four scene instances configure
  its common component.
- No shape-specific target prefabs, manager object, third-party package,
  Rigidbody joint, or physics ownership system is introduced.
- Export rows are explicitly `REPLAY`, never `DEVICE`, and make no force,
  human, clinical, or physical grasp claim.

## Downstream boundary

The export retains stable `object_id`, `target_id`, object-local contact,
palm-local contact, target transform, dimensions, and geometry version for
H10 translation/rotation and later physics consumers. Geometry validity is
not contact confirmation or grasp ownership; those decisions remain in the
frozen state machine and coordinator.
