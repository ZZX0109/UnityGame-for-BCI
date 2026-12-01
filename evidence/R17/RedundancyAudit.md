# R17 Redundancy Audit

## Current integration

The original R17 test counts belong to commit `493ffd2`. The Astra repair
replaces the two experiment-only GLM H10 components and their synthetic trace
exporters. Their commits and evidence remain in history.

R17 keeps one implementation for each production or experiment responsibility.

| Responsibility | Canonical implementation | Decision |
|---|---|---|
| Grasp affordance targets (Pinch, Tripod, Lateral, Power) | `GraspLabGeometry` | Retained as a pure predefined affordance library. It does not project arbitrary object surfaces. |
| Object surface projection (Sphere, Box, Cylinder, Plane) | `GraspGeometryTarget` | Astra implementation retained as the single standard surface projection component. |
| Elena deformed-skin sampling | `ElenaSkinContactSampler` | Astra implementation retained as the single sampler. It reads `SkinnedMeshRenderer`, calls `BakeMesh`, and resolves finger ownership from skin weights. |
| Geometry trace export | `GraspGeometryExporter` | Astra implementation retained as the single geometry recorder. It emits REPLAY provenance and does not grant contact or grasp authority. |
| Elena hierarchy and skin binding inventory | `ElenaSkeletonExporter` and `ElenaBindPoseInventoryExporter` | Retained as Editor-only, read-only asset exporters. They do not drive runtime bones. |
| Palm-relative rigid-pose math | `PalmRelativePoseSample` | H09 points and H10 pose pairs use the same rigid frame in metres. |
| Palm motion capture, scoring and export | `PalmManipulationRecorder` | One Astra runtime component and serializer serve both saved scenes. Translation and rotation retain separate metrics and schema identifiers. |
| Elena experiment scene setup | `GraspGeometryLabBuilder.InstantiateReplayHands` | H09 and both H10 scenes reuse the same prefab instantiation, read-only sampler and instance-only overrides for replay. |
| Independent source bind review | `Tools/verify_elena_bindposes.py` | Reads the source GLB and existing JSON inventory. It does not add a runtime bind-pose exporter. |
| Contact state | `FingerContactStateMachine` | Unchanged and unique. |
| Object ownership and handover | `BimanualGraspCoordinator` | Unchanged and remains the only ownership ledger. |
| Event ordering and stale-terminal rejection | `BimanualCoordinator` | One per-finger episode map now handles Down deduplication and Held/Up/Cancel validation. ActionSequence identifies recorded actions, including synthetic terminals. Production ownership remains with `BimanualGraspCoordinator`. |
| Physical preview commands | `GraspConstraintCommandMapper` plus fake sink | Retained as software-only command generation. No Rigidbody joint or forced attach is enabled. |

## Removed or excluded duplicates

- `GraspSurfaceTarget` was not imported. Its object projection responsibility is covered by `GraspGeometryTarget`.
- The older `GraspGeometryExperimentBuilder`, `GraspGeometryExperiment.unity`, and `GraspSurfaceTarget.prefab` lineage was not imported.
- The older geometry exporter and Elena sampler copies from the Codex H01 branch were not imported. The R17 runtime uses the later Astra H09 implementation.
- The two GLM H10 lab components, `PalmRelativePoseMath`, and the two legacy Editor trace entry points were retired from the current tree. The scene-backed Astra recorder now produces the H10 datasets.
- No second contact state machine, control writer, object ownership manager, IK/FK solver, or physics-constraint manager was added.

## Scene and asset decisions

- `GraspLab.unity` remains the R16 affordance diagnostic scene.
- `GraspGeometryLab.unity` is the single H09 geometry sampling scene.
- `GraspGeometryTarget.prefab` is the single reusable surface target prefab.
- `PalmTranslationLab.unity` and `PalmRotationLab.unity` configure two distinct experiments on the same recorder and H09 geometry prefab.
- Elena exports stay under `Assets/VirtualHand/Exports/ElenaSkeleton` and retain per-renderer identity. Bindings are never collapsed by a global `BoneIndex`.

## Authority boundary

`GraspGeometryExporter.Validity` means that a software geometry sample is finite, lies on a supported surface, and is within the configured distance threshold. It is not a `Down`, `Held`, contact confirmation, grasp acquisition, ownership change, or physical attachment permission.
