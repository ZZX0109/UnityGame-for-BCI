# R19 Physical Grasp Redundancy Audit

## Canonical owners

| Responsibility | Reused owner |
| --- | --- |
| Elena motion | `HandRigDriver` through the existing provider/router path |
| Contact geometry | `ElenaSkinContactSampler` and `GraspGeometryTarget` |
| Per-finger contact | `FingerContactStateMachine` owned by `VirtualHandHost` |
| Object ownership and handover | `BimanualGraspCoordinator` |
| Authorized physical verbs | `GraspConstraintCommandMapper` |
| Palm observation | `PalmAcceptedObservationRecorder` and the Host-accepted frame |
| Constraint execution | one `PhysicalGraspExecutor` instance |

## New responsibilities

- `PhysicalGraspLabDriver` sequences deterministic replay stages, updates
  authorized palm anchors, exposes manual controls, records Rigidbody state and
  exports NDJSON. It owns no contact FSM, grasp policy or object-ownership map.
- `PhysicalGraspExecutor` is the sole bridge from an already-authorized preview
  command to a Unity constraint. Its binding table mirrors executed constraints
  and is not an alternative grasp authority.

## Negative checks

- No second `HandInputRouter`, `HandRigDriver`, contact state machine, grasp
  coordinator, geometry sampler, IK/FK system or source authority.
- No hand-parented object and no runtime target Transform teleport.
- No Rigidbody Joint created before an authorized Attach.
- H10 rotation and H09 slip/force diagnostics remain observations, not physical
  control or measurement truth.
- ContactGraspLab remains available with its original default diagnostic target
  placement. The Physical lab disables that placement explicitly.
- Sphere, cube and cylinder reuse one geometry target prefab and one physical
  execution path.

## Shared-file changes

- `GraspPreviewCommand.cs` adds only a two-sink fan-out after the existing
  mapper has accepted one immutable command. It does not duplicate mapping or
  authority.
- `ContactGraspLabDriver.cs` exposes the latest Host-accepted palm observation
  and optional authorized sink, while preserving the R18 defaults.
- `ContactGraspLabBuilder.cs` exposes its existing scene-content construction
  seam so R19 can reuse the production graph instead of copying it.
- Test asmdefs add the PhysicalGrasp experiment reference only. No production
  assembly dependency is redirected.

No new general-purpose Manager was added. The experiment driver exists because
the canonical runtime classes intentionally do not own scenario sequencing,
goal visualization or evidence file paths.
