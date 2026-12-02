# R19 Stage 2 In-Hand Manipulation Redundancy Audit

## Canonical owners retained

| Responsibility | Existing owner reused by Stage 2 |
| --- | --- |
| Tracked joint ingestion | `XRHandsPoseProvider` |
| Source arbitration and 20-channel routing | the single `HandInputRouter` |
| Elena articulation | the existing `HandRigDriver` on each real hand |
| Elena contact geometry | `ElenaSkinContactSampler` and `GraspGeometryTarget` |
| Per-finger contact lifecycle | `FingerContactStateMachine` owned by `VirtualHandHost` |
| Object ownership, transfer and loss | `BimanualGraspCoordinator` |
| Transition-to-command mapping | `GraspConstraintCommandMapper` |
| Accepted palm lineage | `PalmAcceptedObservationRecorder` |
| Rigidbody binding and soft constraint | the single `PhysicalGraspExecutor` |

No Stage 2 class is allowed to replace or vote against one of these owners.

## Minimal additions and why they are needed

- `InHandManipulationMath` owns only pure, deterministic rigid-pose math for a
  keyed Elena finger constellation. Existing `PalmRelativePoseSample` already
  supplies scale-free palm transforms and quaternion helpers, but it does not
  model finger identity, centroid motion, a non-collinear basis or contact-set
  rebasing. The new helper builds on it instead of copying it.
- `InHandManipulationLabDriver` owns scenario sequencing, fixed-wrist evidence
  gates, post-step commit correlation and the four-file experiment export.
  Runtime contact, ownership and
  binding state are queried from their canonical owners. This responsibility
  does not belong in `VirtualHandHost` or the production executor.
- `ContactGraspLabDriver.SetReplayFingerCurl` extends the already-owned
  deterministic 26-joint source. Adding a second replay provider would have
  duplicated source authority and bypassed the router. Wrist and palm samples
  remain unchanged by this seam.
- `ContactGraspLabDriver.SetReplayContactEligibilityMask` is an
  experiment-only gate on the same deterministic source. Disabled fingers
  submit explicit finite separation samples through `VirtualHandHost`, allowing
  the existing FSM to release and re-enter through its normal debounce. It adds
  no contact state and defaults to all fingers enabled outside Stage 2.
- `ElenaSkinContactSampler` gains an opt-in preferred signed-depth selection
  for keyed and unkeyed queries. It still returns an actual Elena
  skinned-mesh vertex, reuses the same mesh readback and target analytic
  query, and leaves the existing closest-surface selection as the default.
  This avoids a second skin reader while allowing the frozen FSM's inferred
  contact threshold to be reached without deep penetration.
- `ContactGraspLabDriver` also accepts an opt-in stable `objectId` replay
  target filter. Its default `0` preserves the original all-target behavior;
  Stage 2 uses it only to prevent an intended target acquisition from being
  contaminated by incidental geometry from another lab target.
- Stage 2 acquisition uses the existing routed wrist pose as its only fitting
  actuator. Initial transfer/gait acquisition may fit against all five real
  Elena finger samples, and initial mode-switch acquisition against Thumb
  through Ring, while retaining the original stage mask as the only
  contact-eligibility mask. This is one
  overdetermined rigid-pose fit, not a second contact or ownership path.
- Dynamic fresh reacquisition feeds the observed one-step Rigidbody
  displacement into that same damped wrist correction. It does not assign the
  Rigidbody Transform or velocity and therefore does not add an object
  trajectory controller.
- `PhysicalGraspExecutor.TryUpdateAuthorizedPalmRelativeTarget` lives on the
  sole executor because the current constraint target and Attach/Transfer
  reference pose are already private binding state there. A separate
  manipulation executor would duplicate constraint ownership. The seam cannot
  attach, transfer, release or manufacture a binding.
- `PhysicalGraspExecutor.TryRebaseAuthorizedPalmRelativeTarget` is adjacent to
  the target seam because it must update the same private reference envelope.
  It derives the replacement reference from the live Rigidbody, refuses
  excessive slip, and cannot manufacture contact, owner, pose or a second
  constraint.
- `PhysicalGraspLabDriver.externalExperimentControl` prevents the inherited R19
  scenario runner and the Stage 2 runner from stepping the same accepted graph
  at once. Its default remains false, preserving the original R19 lab.
- `InHandManipulationLabBuilder` opens and saves a configured copy of the
  accepted `PhysicalGraspLab` scene. It does not rebuild Elena hands, targets,
  Host, router, coordinator or executor. Its validation requires exactly one
  Host, one router, one executor and zero serialized `Joint` instances before
  an authorized Attach.

## Negative checks encoded in the design

- No second `HandInputRouter`, `HandRigDriver`, contact state machine,
  `BimanualGraspCoordinator`, command mapper, Elena sampler, IK/FK system,
  source arbiter or generic Manager.
- No object is parented to a hand.
- No Stage 2 runtime `Transform` teleport; object motion remains Rigidbody plus
  the existing authorized `ConfigurableJoint` path.
- No Rigidbody-velocity write during recovery. Residual target velocity is
  observed only to feed the routed-hand pursuit term.
- The slip/drop fault uses `Rigidbody.AddForce` and a temporary, positive
  profile limit restored on separation/reset/disable. It is labelled fault
  injection and does not introduce a force estimator or alternate drop owner.
- No serialized Joint exists in the authored scene. A runtime joint is created
  only by the existing executor after a mapped Attach.
- No control-array-derived fingertip geometry. The constellation is sampled
  from actual Elena skin/tip transforms after routing.
- No self-certified deep contact. Counted rows must pass both the analytic
  target gate and an independent Unity Collider gate in `[-8 mm, +6 mm]`, with
  at most 3 mm disagreement between their surface points.
- No array-index object identity. Object and target lookup preserves the
  existing `objectId` and `targetId` contracts.
- No silent contact-set correspondence. Finger masks and enum identities must
  match; transfer/regrasp explicitly rebases. `ContactSetRebase` captures only
  after two stable exact-mask frames and then holds the immutable reference; it
  does not repeatedly drive the object during contact-set change.
- No quaternion component sign matching. Rotation comparisons use whole
  quaternion geodesic equivalence.
- No replay relabelling as `DEVICE`, human or physical measurement.

## Shared-file impact

| Existing file | Narrow Stage 2 change |
| --- | --- |
| `ContactGraspLabDriver.cs` | Finger-curl, explicit replay contact-eligibility, preferred-depth and stable-object filters plus read-only latest-step contact/transition snapshots; all new production defaults are off/zero |
| `ElenaSkinContactSampler.cs` | Optional preferred-depth choice among existing real Elena skin vertices; no duplicate mesh readback and default closest-surface behavior unchanged |
| `PhysicalGraspLabDriver.cs` | One opt-in external-control guard plus FixedUpdate-only manual step dispatch; it cannot mint two executor steps from repeated UI calls |
| `BimanualGraspCoordinator.cs` | One exact four-non-thumb continuation policy; it cannot cold-acquire, receive or intercept an already-pending handover, so the unique historical owner ledger remains authoritative |
| `PhysicalGraspExecutor.cs` | Absolute requests queue per live binding generation and commit once per Host step; newer anchors/rebases expire old work, and v1.1 commit records carry the consumed identity and real clamp without adding a second owner |

The scene and driver reuse the R19 sphere, box and cylinder targets. The one
new `Stage2CylinderCollider.asset` is a deterministic 120-segment convex mesh
that replaces Unity's capsule approximation for independent cylinder surface
validation; it is referenced by the lab scene and is not a duplicate target
or contact implementation. No per-shape contact implementation, per-scenario
prefab, second recorder or unconsumed configuration asset was introduced.

The free-space evidence configuration turns target gravity off and ignores
only collisions between the target colliders and the existing support table.
It does not add a physics owner or move a Transform: the existing Rigidbody,
authorized executor and single runtime ConfigurableJoint remain the sole
actuation path. The main trace exports both isolation flags so this experimental
condition cannot be mistaken for an ordinary gravity/table trial.

Acquisition-depth tuning is local to the existing Stage 2 scenario driver:
ordinary acquisition remains `-5.5 mm`, transfer/gait/mode fitting uses
`-6.5 mm`, and tracking-loss fresh-epoch recovery uses `-7 mm`. All remain
inside the unchanged independent `[-8 mm, +6 mm]` gate. Cylinder translation
uses the existing 20-channel route with Middle curl fixed at `0.34` while
Thumb and Index change, providing support without introducing a new policy
component or direct rig write.

## Verification receipt boundary

This audit describes ownership boundaries; the measurements and receipts are
kept separately in `evidence/R19-stage2/Results.md`, `manifest.tsv` and
`SHA256SUMS.txt`. Receipts from the pre-pending-target revision are stale and
must be regenerated once after this code is frozen. The final gate must still
show independent four-stream verification of all fourteen scenarios: positive
command rows pass the analytic/Collider band and surface-agreement checks;
later settle rows contain fixed-palm relative Rigidbody motion; wrist and
preset controls stay excluded. Ring/Little gaiting and the Thumb-open
`FingerCage` interval preserve one binding, while the deliberately separate
fresh-epoch reacquisition, drop and tracking-loss recovery paths use a new
binding.
