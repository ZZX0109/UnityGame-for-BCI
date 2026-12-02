# R18 Redundancy Audit

## Result

PASS. R18 extends the canonical production owners and adds only an experiment
orchestrator plus its Editor builder. No duplicate contact, ownership, routing,
geometry, recorder, or constraint subsystem was introduced.

## Canonical owners retained

| Responsibility | Canonical implementation used | R18 action |
| --- | --- | --- |
| Analytic target surface | `GraspGeometryTarget` | Reused sphere/cube/cylinder target prefab and projection API. |
| Elena skin/tip geometry | `ElenaSkinContactSampler` | Added keyed batch snapshot API; retained scalar API. |
| Per-finger contact state | `FingerContactStateMachine` | Consumed only through `VirtualHandHost`. |
| Object ownership/handover | `BimanualGraspCoordinator` | Drained existing transitions; no parallel owner table. |
| Input/source authority | `VirtualHandHost` + `HandInputRouter` | Kept production route; added a narrow internal deterministic-replay opt-in. |
| Preview command mapping | `GraspConstraintCommandMapper` | Reused with `RecordingGraspPreviewCommandSink`. |
| Palm-relative recording | `PalmAcceptedObservationRecorder` and `PalmRelativePoseSample` | One accepted validation and serialization pipeline. The diagnostic replay component delegates its legacy accepted API to it. |
| Editor target authoring | `GraspGeometryTargetAuthoring` | Geometry, palm and contact labs share prefab validation, shape dimensions and visual/collider creation. |
| Experimental diagnostics | `ContactGraspAcceptedDiagnostics` | Fans out the driver's existing Host batches to the accepted GLM observers. |
| Elena hand actuation | `HandRigDriver` | Standard `FirstPersonHands.prefab` instances only. |

## New classes and why they exist

- `ContactGraspLabDriver`: experiment-only sequencing, visualization, and
  normalized trace serialization. Production classes deliberately do not own
  deterministic scenario layout or experiment files. It contains no contact
  FSM or ownership algorithm.
- `ContactGraspLabBuilder`: Editor-only reproducible scene construction from
  `FirstPersonHands.prefab` and the existing H09 target prefab. Runtime classes
  must not depend on `UnityEditor`.
- `ContactGraspAssemblyInfo`: grants the named experiment assembly access to
  the internal replay authorization seam without making it a public production
  API.

`TraceRecord` and the replay source are private/nested lab adapters. They do not
act as a second event ledger or source authority: authoritative contact events,
transitions, and commands are drained from the production owners and serialized
unchanged with their identities.

## Explicit negative checks

- No new class named `*Manager`, `ContactStateMachine`, `GraspCoordinator`,
  `HandRigDriver`, `HandInputRouter`, or `PalmManipulationRecorder`.
- No `Joint`, forced pose attachment, Rigidbody ownership, IK/FK, filtering,
  grasp-force estimation, or third-party package.
- No modification of `FingerContactEvent` fields or frozen public frame/event
  contracts.
- No modification of original Elena prefabs, FBX/GLB assets, or the BCI-Game
  submodule pointer.
- GLM task branches retain their evidence and history. The integration guide
  records which upstream sources entered this release.

