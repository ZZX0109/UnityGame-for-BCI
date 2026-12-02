# R19 Stage 2 In-Hand Manipulation Lab

`InHandManipulationLab.unity` is the software-only Stage 2 experiment built on
the accepted R19 contact, ownership, command-mapping and physical-execution
chain. Its purpose is to distinguish finger-driven motion relative to a fixed
palm from the older wrist-driven grasp demo.

The scene contains the existing Elena left and right hands and the existing
sphere, box and cylinder Rigidbody targets. The current fourteen deterministic
replay scenarios use the left hand; the right hand remains present and routed
through the same production input path.

## Run and export

1. Open
   `Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationLab.unity`.
2. Enter Play Mode. `SphereTranslation` runs automatically by default.
3. Select another scenario through `InHandManipulationLabDriver.initialScenario`,
   or invoke `SelectScenario`, `StepDemo`, `StartAutoDemo` and `ResetLab` from a
   test or Editor control.
4. Completion automatically writes the configured trace. The component context
   menu **Export Stage 2 In-Hand NDJSON** exports the current records on demand.

The configured primary path is
`Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationTrace.ndjson`.
One export produces four aligned files:

| File | Contents |
| --- | --- |
| `InHandManipulationTrace.ndjson` | Stage 2 controls, wrist gate, requested/desired/actual palm-relative poses and acceptance outcome |
| `InHandManipulationTrace.contacts.ndjson` | Existing contact/FSM/coordinator/mapper evidence |
| `InHandManipulationTrace.executor.ndjson` | Existing physical binding, constraint, slip and terminal evidence |
| `InHandManipulationTrace.palm.ndjson` | Existing Host-accepted palm observations and source lineage |

Alignment is by logical identity, never by line number or array index. The main
stream joins the palm stream on `trajectory_id`, `hand`, `source_epoch`,
`source_revision` and source timestamp. It joins contact geometry on
`scenario_id`, `phase`, `hand`, epoch/revision and source timestamp. The legacy
executor schema intentionally has no scenario/sample field, so an accepted
relative-target row uses the strongest existing composite key: `object_id`,
`hand`, epoch/revision, `command_sequence` and `transition_sequence`. The
offline verifier executes all three joins and requires exactly one palm and
executor match (and at least one per-finger geometry match) where applicable.
Tracking-loss rows with epoch/revision zero intentionally have no positive
palm/contact join.

In the contacts stream, `signed_distance_m` is the value actually submitted to
the canonical FSM. For an eligible finger it is the analytic signed distance;
for a disabled replay finger it is the explicit +20 mm separation value. The
unaltered analytic distances selected for manipulation are retained in the
joined main row as `active_surface_signed_distances_m`, alongside
`contact_eligibility_mask`; consumers must not reinterpret a separation sample
as measured surface geometry.

The main schema is `neuralife.r19-inhand/1.1.0`. Every row declares
`source_type=REPLAY`, `physics_source=UNITY_SIMULATION`, the mixed world/rigid
palm-local coordinate contract, and metres/radians/seconds explicitly. These
files are not device, human, force-sensor, anatomical or clinical measurements.

`validity` in the main stream is row/palm-pose validity: it says that the row
has the authorized finite pose needed for measurement. It is not a statement
that contact, authorization, the constraint or the manipulation succeeded.
Those claims require, respectively, contact-stream `geometry_validity`, the
main target/refusal fields, executor `accepted`/`refusal`/`terminal`, and the
fixed-wrist admission fields below. Palm-stream `validity` has its existing
accepted-observation meaning. An invalid main row must carry a non-empty
`invalid_reason`; a valid row must not.
For machine-readable clarity, every main row also writes
`validity_scope=POSE_RECORD_ONLY`, `pose_validity`, `geometry_evaluated`,
`geometry_validity`, `authorization_evaluated` and
`authorization_validity`; one kind of validity must not be inferred from
another.

## Reused runtime chain

Finger input is not written directly to Elena controls. The lab changes an
official 26-joint deterministic replay frame through the existing
`ContactGraspLabDriver`, then preserves the production path:

`replay joints -> XRHandsPoseProvider -> HandInputRouter -> HandRigDriver ->`
`Elena transforms/skin -> VirtualHandHost/FingerContactStateMachine ->`
`BimanualGraspCoordinator -> GraspConstraintCommandMapper ->`
`PhysicalGraspExecutor -> existing ConfigurableJoint binding`.

`InHandManipulationLabDriver` reads actual Elena skin samples for the currently
confirmed finger identities. `InHandManipulationMath` converts those points
with a rigid palm `Pose`, deliberately excluding FBX hierarchy scale. Two
points define translation by their centroid shift. Rotation uses the
deterministically selected maximum-area, non-collinear three-finger basis.

The deterministic lab also declares a per-step contact-eligibility mask. A
disabled replay finger submits an explicit finite +20 mm separation sample
through the same Host/FSM; it does not edit FSM or ownership state. The requested,
eligibility and observed active masks must match exactly before a constellation
can be captured or applied.

R19 deliberately enlarges analytic contact volumes so the frozen `-5 mm`
inferred-contact threshold remains reachable across Elena's authored spread.
Stage 2 therefore applies two explicit bounds instead of treating every
negative signed distance as valid: outside gap is at most
`contactDistanceLimitM` (6 mm by default), and penetration is at most
`maxContactPenetrationM` (160 mm by default). Each selected finger's actual
signed distance is exported. This is a documented software-lab approximation,
not a claim of anatomically plausible interpenetration.

The requested palm-relative pose is submitted to
`PhysicalGraspExecutor.TryUpdateAuthorizedPalmRelativeTarget`. That method
accepts only a live binding with the matching canonical owner, epoch, monotonic
revision/timestamp, a binding-scoped one-use relative-target cursor, finite
caller poses and a finite live Rigidbody pose. Replaying one observation cannot
ratchet a target or rebase through the envelope. It bounds the target against both the
Attach/Transfer reference pose and the previous target. It updates the existing
constraint; it does not create ownership, infer contact or create a second
joint. The Stage 2 driver never writes an object's runtime `Transform`.

At each reference or contact-set boundary,
`TryRebaseAuthorizedPalmRelativeTarget` derives a new safety-envelope origin
from the live Rigidbody pose. It cannot accept a caller-authored object pose,
cannot change owner or joint, and refuses an already over-slip binding. This
prevents the active-finger target from being dominated by acquisition latency.

## Scenarios

| Scenario | Intent |
| --- | --- |
| `SphereTranslation` | Two-finger centroid translation while the palm is locked |
| `CylinderTranslation` | Three-finger centroid translation while the palm is locked |
| `CylinderRotationX` | Measured three-finger rotation magnitude/sign constrained to palm-local X |
| `CylinderRotationY` | Measured three-finger rotation magnitude/sign constrained to palm-local Y |
| `FingerTransferRegrasp` | Overlap, finger substitution and regrasp with explicit contact-set rebasing |
| `TrackingLossRecovery` | Loss terminal, separation, fresh source epoch, reacquisition and resumed finger motion |
| `WristDrivenNegativeControl` | Wrist-only object motion that must not be counted as in-hand manipulation |
| `SphereTranslationOutward` | Reverse palm-to-fingertip translation with radial direction checks |
| `SphereRotation` | Three-finger rotation with an explicit asymmetric visual marker |
| `BoxRotation` | Three-/four-finger rotation whose box geometry exposes full orientation |
| `FingerGaiting` | Two continuous overlap/release/recontact cycles while retaining one binding |
| `SlipDropRecovery` | Labelled Rigidbody impulse plus temporary slip-limit fault, one drop, fresh-epoch recovery |
| `PresetTrajectoryNegativeControl` | Authorized preset constraint motion that is executed but excluded from active-finger evidence |
| `GraspModeSwitch` | Canonical coordinator Pinch-to-Power update, partial release and regrasp on one joint |

Contact-set changes are never solved by matching array indices. A transfer
boundary invalidates the previous constellation and rebases once, after the new
required mask is confirmed, against the actual Rigidbody pose. Subsequent
samples retain that reference instead of erasing within-stage continuity.

Each positive translation/rotation scenario also contains an explicit
`*_zero_finger_motion` phase. The wrist stays locked, routed finger controls do
not change, no relative target update is submitted, and those rows are tagged
`FIXED_WRIST_ZERO_FINGER_NEGATIVE_CONTROL`. This is distinct from the separate
wrist-only negative-control scenario.

`PresetTrajectoryNegativeControl` is deliberately different: it sends a
scripted palm-local target through the same authorized executor and can move the
Rigidbody, but unchanged fingers and its
`PRESET_OBJECT_TRAJECTORY_NEGATIVE_CONTROL` provenance force
`manipulation_counted=false`. Preset success is never evidence of active
finger operation.

The X/Y cylinder policies do not play a time-indexed object orientation.
Actual Elena skin points produce the current tripod-frame rotation magnitude
and sign; the policy constrains that measured command to the declared
palm-local axis before submitting it through the same authorized executor. The
trace exports `rotation_axis_constraint_enabled` and
`rotation_axis_constraint_palm_local`, and tests recompute the realized
Rigidbody axis from manipulation-stage endpoints.

## Orientation observability

The sphere and cylinder carry one child `OrientationMarker` with a Renderer
and no Collider, Rigidbody or Joint. The marker is visualization/evidence only.
The trace records the Unity Rigidbody transform separately from the base
geometry:

- an ideal sphere has no geometry-only orientation; the asymmetric marker makes
  the authored Transform visually observable;
- a symmetric cylinder exposes its local axis but not axial spin; its off-axis
  marker makes axial spin observable;
- a non-cubic box exposes full orientation from its asymmetric shape and needs
  no marker.

Marker poses, object-local offsets, symmetry metadata and
`axial_spin_observable` are exported on every row. This does not claim a
vision algorithm recovered orientation from an unmarked symmetric surface.

## Failure and recovery

`SlipDropRecovery` is a declared software fault injection. It first applies a
small `Rigidbody.AddForce(..., VelocityChange)`, measures the resulting real
constraint error, then temporarily lowers only that object's positive
`maxSlipM` below the measured error. The existing executor emits exactly one
`SlipDropped`; the profile is restored before separation, and a fresh source
epoch must reacquire before active translation resumes. No object position or
Transform is assigned by the lab.

## Fixed-wrist evidence contract

The palm is locked when the reference constellation is captured. A manipulation
row is counted only when all of the following are observed in that same step:

- the stage is a finger translation or rotation stage;
- the canonical owner is the left hand and the original R19 binding is live;
- the authorized palm-relative target update was accepted;
- palm drift is at most 1 mm and 1 degree from the locked reference;
- routed 20-channel finger controls differ from the reference by at least 0.05
  in L2 norm.
- requested, replay-eligible and observed active finger masks agree exactly,
  and selected signed surface distances pass both explicit bounds.

The trace retains the requested and active finger masks, actual Elena
palm-local skin points, routed controls, wrist drift, source epoch/revision,
requested/desired/actual object pose, target clamp/refusal, constraint state and
terminal reason. A test must additionally assert a non-trivial observed
palm-relative displacement or rotation; `manipulation_counted` alone is not a
physics-success substitute. Both the fixed-wrist/zero-finger phase and the
wrist-only negative control must remain uncounted.

## Scope and limitations

- This is deterministic input replay over Unity simulation, not real tracking.
- Logical ordering, identities and authored inputs are deterministic. Raw
  PhysX trajectories are not promised to be byte-identical across Unity,
  platform or hardware changes.
- The experiment does not add an IK/FK solver, contact state machine, ownership
  policy, source authority, object-parenting path or Rigidbody-joint manager.
- It does not estimate grasp force, biological intent or clinical performance.
- Cylinder rotation magnitude/sign is driven from the tracked Elena finger
  constellation and constrained to the declared palm axis; the realized pose
  is the Unity Rigidbody pose. It is not a claim that axial spin of a perfectly
  symmetric cylinder can be recovered from geometry alone.
- The lab is an evidence and integration harness. Production manipulation
  policy remains outside this scene driver.

## Verification receipts

Verification is recorded by generated XML/NDJSON receipts and the delivery
evidence manifest, not asserted by this README. The committed delivery contains
26/26 focused EditMode tests, 12/12 Stage 2 PlayMode tests, the existing R19
physics 7/7 and scene 2/2 regressions, fourteen accepted scenario quartets, a
manifest and SHA-256 hashes. Exact commands, UTC timestamps and measurements
are in `evidence/R19-stage2/Results.md`.

`evidence/R19-stage2/verify_stage2_traces.ps1` independently recomputes
non-trivial translation/rotation from actual palm-relative poses, enforces the
1 mm / 1 degree wrist limits, the 0.05 routed-finger delta, one live non-zero
binding owned by the expected hand, the four-stream joins above, and the
negative-control/drop contracts. It does not accept the self-reported
`manipulation_counted` flag as sufficient evidence by itself.
