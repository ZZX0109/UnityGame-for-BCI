# R17 Redundancy Audit

## Result

R17 keeps one implementation for each production or experiment responsibility.

| Responsibility | Canonical implementation | Decision |
|---|---|---|
| Grasp affordance targets (Pinch, Tripod, Lateral, Power) | `GraspLabGeometry` | Retained as a pure predefined affordance library. It does not project arbitrary object surfaces. |
| Object surface projection (Sphere, Box, Cylinder, Plane) | `GraspGeometryTarget` | Astra implementation retained as the single standard surface projection component. |
| Elena deformed-skin sampling | `ElenaSkinContactSampler` | Astra implementation retained as the single sampler. It reads `SkinnedMeshRenderer`, calls `BakeMesh`, and resolves finger ownership from skin weights. |
| Geometry trace export | `GraspGeometryExporter` | Astra implementation retained as the single geometry recorder. It emits REPLAY provenance and does not grant contact or grasp authority. |
| Elena hierarchy and skin binding inventory | `ElenaSkeletonExporter` and `ElenaBindPoseInventoryExporter` | Retained as Editor-only, read-only asset exporters. They do not drive runtime bones. |
| Palm-relative rigid-pose math | `PalmRelativePoseMath` | New shared pure utility used by both H10 labs. It replaces duplicated transform, validity, quaternion and scale logic. |
| Palm translation experiment | `PalmTranslationLab` | Retained as the translation metric and trace owner. |
| Palm rotation experiment | `PalmRotationLab` | Retained as the rotation metric, observability and trace owner. |
| Contact state | `FingerContactStateMachine` | Unchanged and unique. |
| Object ownership and handover | `BimanualGraspCoordinator` | Unchanged and remains the only ownership ledger. |
| Event ordering and stale-terminal rejection | `BimanualCoordinator` | Retained as a validator. It does not own an object. |
| Physical preview commands | `GraspConstraintCommandMapper` plus fake sink | Retained as software-only command generation. No Rigidbody joint or forced attach is enabled. |

## Removed or excluded duplicates

- `GraspSurfaceTarget` was not imported. Its object projection responsibility is covered by `GraspGeometryTarget`.
- The older `GraspGeometryExperimentBuilder`, `GraspGeometryExperiment.unity`, and `GraspSurfaceTarget.prefab` lineage was not imported.
- The older geometry exporter and Elena sampler copies from the Codex H01 branch were not imported. The R17 runtime uses the later Astra H09 implementation.
- No second contact state machine, control writer, object ownership manager, IK/FK solver, or physics-constraint manager was added.

## Scene and asset decisions

- `GraspLab.unity` remains the R16 affordance diagnostic scene.
- `GraspGeometryLab.unity` is the single H09 geometry sampling scene.
- `GraspGeometryTarget.prefab` is the single reusable surface target prefab.
- Elena exports stay under `Assets/VirtualHand/Exports/ElenaSkeleton` and retain per-renderer identity. Bindings are never collapsed by a global `BoneIndex`.

## Authority boundary

`GraspGeometryExporter.Validity` means that a software geometry sample is finite, lies on a supported surface, and is within the configured distance threshold. It is not a `Down`, `Held`, contact confirmation, grasp acquisition, ownership change, or physical attachment permission.
