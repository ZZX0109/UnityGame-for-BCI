# R17 Redundancy Audit

## Reused without replacement

- `ElenaSkinContactSampler`: resolves actual Elena `hand.R_02`; no second
  skeleton or skin reader was added.
- `GraspGeometryTarget` and the H09 target prefab: provide ObjectId, TargetId,
  shape and metric dimensions; no shape-specific target components were added.
- `HandRigDriver` and `ElenaNativeRigProfile`: remain the existing hand/rig
  implementation.
- `BimanualGraspCoordinator`, `GraspConstraintCommandMapper`,
  `GraspPreviewCommand`, `FingerContactEvent` and the contact state machine are
  unchanged.

## New classes and why existing classes cannot own them

- `PalmRelativePoseSample`: a minimal immutable single-tick palm/object pose
  pair. H09 records finger-to-surface geometry and cannot represent time-aligned
  rigid object motion.
- `PalmManipulationRecorder`: one shared recorder/replay component for both
  H10 tasks. The H09 exporter emits static target x hand x finger contact rows;
  extending it with trajectory state would mix unrelated record granularities.
- `PalmManipulationLabBuilder`: Editor-only deterministic scene/data builder.
  It follows the H09 builder pattern and reuses its prefab; it is not a runtime
  Manager.

## Explicitly absent

No second contact sampler/state machine, grasp coordinator, IK/FK, hand driver,
control router, source authority, Rigidbody joint, physics ownership layer or
third-party dependency was introduced. Translation and rotation do not own
separate recorders or serializers.

Targets are selected by stable shape/identity validation, and samples are
matched to replay plans by trajectory/sample/epoch/timestamp keys. Object
identity is not inferred from an exported row index.
