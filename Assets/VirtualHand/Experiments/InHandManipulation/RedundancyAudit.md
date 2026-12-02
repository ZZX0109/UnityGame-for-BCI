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
  gates and the four-file experiment export. Runtime contact, ownership and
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
- The slip/drop fault uses `Rigidbody.AddForce` and a temporary, positive
  profile limit restored on separation/reset/disable. It is labelled fault
  injection and does not introduce a force estimator or alternate drop owner.
- No serialized Joint exists in the authored scene. A runtime joint is created
  only by the existing executor after a mapped Attach.
- No control-array-derived fingertip geometry. The constellation is sampled
  from actual Elena skin/tip transforms after routing.
- No array-index object identity. Object and target lookup preserves the
  existing `objectId` and `targetId` contracts.
- No silent contact-set correspondence. Finger masks and enum identities must
  match; transfer/regrasp explicitly rebases.
- No quaternion component sign matching. Rotation comparisons use whole
  quaternion geodesic equivalence.
- No replay relabelling as `DEVICE`, human or physical measurement.

## Shared-file impact

| Existing file | Narrow Stage 2 change |
| --- | --- |
| `ContactGraspLabDriver.cs` | Finger-curl and explicit replay contact-eligibility seams plus read-only latest-step contact/transition snapshots; production defaults unchanged |
| `PhysicalGraspLabDriver.cs` | One opt-in external-control guard; plus a 7→9-sample symmetric acquisition margin in the existing mass/friction regression so its debounce transition cannot cross the phase boundary |
| `PhysicalGraspExecutor.cs` | Bounded one-observation target update and live-Rigidbody rebase on an already-live binding; no new authority or constraint owner |

The scene and driver reuse the R19 sphere, box and cylinder targets. No
per-shape contact implementation, per-scenario prefab, second recorder or
unconsumed configuration asset was introduced.

## Verification completed for review

This audit describes ownership boundaries; the measurements and receipts are
kept separately in `evidence/R19-stage2/Results.md`, `manifest.tsv` and
`SHA256SUMS.txt`. The final gate passed 26/26 focused EditMode tests, 12/12
Stage 2 PlayMode tests, the existing R19 physics 7/7 and scene 2/2 regressions,
and independent four-stream verification of all fourteen scenarios. Positive
rows contain observed fixed-palm relative Rigidbody motion; wrist and preset
controls remain excluded; transfers preserve one binding; terminals are
unique; and both drop and tracking-loss recovery require a fresh epoch and new
binding.
