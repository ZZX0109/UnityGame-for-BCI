# R14-ASTRA-01 Redundancy Audit

## Reused without reimplementation

- Cherry-picked GLM-H09-151 commit `4e49b80` as branch commit `60ca374`.
  `GraspLabGeometry`, its 34 authored targets, validation, diagnostic scene,
  and target JSON remain GLM-owned and unchanged by the Astra delta.
- `FingerContactEvent` remains the frozen event payload; the experiment emits
  no contact events.
- `BimanualGraspCoordinator` remains the sole grasp/handover coordinator; the
  experiment never calls it.
- `GraspConstraintCommandMapper` and `GraspPreviewCommand` remain the R14
  preview seam; no second constraint/ownership path was added.
- `HandRigDriver` and `ElenaNativeRigProfile` are only read. No control map,
  IK/FK, filter, or source-authority implementation was added.

## New classes and second consumers

- `GraspSurfaceTarget`: one analytic projection component covers sphere, box,
  cylinder, and plane. It is used by the scene builder, exporter, and R14
  tests; there is no per-shape manager.
- `ElenaSkinContactSampler`: reusable read-only Elena surface sampler used by
  the exporter, builder alignment, and tests. It uses `BakeMesh` instead of
  copying `TaskController.ContactCalibration`'s task-private manual skinning
  and hold-fit search.
- `GraspGeometryExporter`: deterministic serialization boundary used by the
  scene context-menu entry, builder evidence generation, and tests.
- `GraspGeometryExperimentBuilder`: editor-only asset generation. It does not
  ship in runtime and owns no gameplay state.

## Prefab/configuration audit

- Exactly one new reusable prefab: `GraspSurfaceTarget.prefab`.
- Four scene instances configure that single prefab; no shape-specific prefab
  set or duplicate contact logic was introduced.
- No third-party package, ScriptableObject configuration, physics manager, or
  Rigidbody joint was added.

## Integration boundary

Geometry validity means only that an actual Elena skin sample is within the
declared surface tolerance. It is not a confirmed `Down`, grasp, force, or
ownership decision. Production integration must continue through the frozen
contact state machine and coordinator.

