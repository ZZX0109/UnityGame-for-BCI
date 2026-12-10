# R19 Stage 2 In-Hand Manipulation Lab

`InHandManipulationLab.unity` is the software-only Stage 2 experiment built on
the accepted R19 contact, ownership, command-mapping and physical-execution
chain. Its purpose is to distinguish finger-driven motion relative to a fixed
palm from the older wrist-driven grasp demo.

The scene opens with a left-hand sphere translation task and a fixed close-up
camera. The replay positions the thumb and index around a 90 mm sphere,
records a fixed-wrist reference, follows the same skinned pad vertices during
translation, and holds the final position before release. The panel reports
the sphere displacement relative to the palm and the wrist displacement.
The other deterministic scenarios remain available to the test and Editor
controls through the existing left and right Elena rig and Rigidbody targets.

## Run and export

1. Open
   `Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationLab.unity`.
2. Enter Play Mode and click **播放**. Use **暂停**, **单步** or **重置** to inspect
   the approach, pinch, translation, hold and release.
3. Select another scenario through `InHandManipulationLabDriver.initialScenario`,
   or invoke `SelectScenario`, `StepDemo`, `StartAutoDemo` and `ResetLab` from a
   test or Editor control. `StepDemo` queues one tick for the next real
   `FixedUpdate`; repeated UI calls before that step coalesce.
4. Completion automatically writes the configured trace. The component context
   menu **Export Stage 2 In-Hand NDJSON** exports the current records on demand.

The scene writes new runs under
`Application.persistentDataPath/Neuralife/InHandLab/InHandManipulationTrace.ndjson`.
The scene-adjacent traces record the earlier R19 baseline.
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

The main schema is `neuralife.r19-inhand/1.2.0`. Every row declares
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

Stage 2 enables the sampler's preferred-depth selection only for its
deterministic replay acquisition. The selected point is still an actual Elena
skinned-mesh vertex; the preference chooses the finite vertex nearest the
configured `-5.5 mm` contact depth instead of inventing an offset point. The
sampler's pre-existing closest-surface behavior remains the default for every
other consumer.

Acquisition fits the routed wrist from actual Elena surface samples. The
initial transfer `power_acquire`, gait `gait_acquire` and mode-switch
`mode_switch_acquire` phases use a larger finger superset only to make that
rigid wrist fit observable: all five fingers for transfer/gaiting and Thumb
through Ring for mode switching. The canonical
contact-eligibility mask remains the stage's original requested mask, so the
extra fit samples cannot create contacts, ownership or evidence. These three
families target `-6.5 mm`; the tracking-loss fresh-epoch recovery targets
`-7 mm`; ordinary acquisition retains `-5.5 mm`. Every target remains inside
the same final `[-8 mm, +6 mm]` acceptance band.

When a released target retains finite Rigidbody velocity, fresh reacquisition
adds the observed one-step body displacement as feed-forward to the damped
wrist correction. That correction still travels through replay provider,
router and rig. The lab never assigns the target Transform or Rigidbody
velocity, so this is pursuit of a dynamic object rather than object motion
injection.

The deterministic lab also declares a per-step contact-eligibility mask. A
disabled replay finger submits an explicit finite +20 mm separation sample
through the same Host/FSM; it does not edit FSM or ownership state. The requested,
eligibility and observed active masks must match exactly before a constellation
can be captured or applied.

Stage 2 does not accept deep penetration as contact evidence. A counted finger
must be inside the hard-coded review band `[-8 mm, +6 mm]` in both the existing
analytic target calculation and an independent Unity Collider calculation.
The analytic surface point and Collider closest point must agree within 3 mm.
Every row exports the hand surface points, analytic and Collider surface
points, both signed-distance arrays and their surface-error array. Missing,
non-finite or disagreeing geometry is explicitly invalid and cannot make a row
count. The frozen FSM still receives its canonical signed distance and retains
its unchanged `-5 mm` inferred-contact threshold.

The authored cylinder now uses a deterministic 120-segment convex
`MeshCollider` (`Stage2CylinderCollider.asset`) rather than the capsule
approximation created by `GameObject.CreatePrimitive`. Sphere and box retain
their native colliders. This gives the independent gate a collider surface
that represents the visible cylinder rather than rounded capsule caps.

The requested palm-relative pose is submitted to
`PhysicalGraspExecutor.TryUpdateAuthorizedPalmRelativeTarget`. That method
accepts only a live binding with the matching canonical owner, epoch, monotonic
revision/timestamp, finite caller poses and a finite live Rigidbody pose. The
absolute request is queued against the current binding generation; a newer
revision replaces it, an exact identity/payload replay is idempotent and an
equal-identity conflict is refused. Only the next distinct Host physics step
can commit it, once per object, with one clamp against both the Attach/Transfer
reference pose and the previous committed target using the actual step `dt`.
An authorized newer palm observation expires an older pending request instead
of allowing its palm pose, timestamp or evidence identity to roll backward.
It updates the existing constraint; it does not create ownership, infer contact
or create a second joint. The Stage 2 driver never writes an object's runtime
`Transform`.

At each reference or contact-set boundary,
`TryRebaseAuthorizedPalmRelativeTarget` derives a new safety-envelope origin
from the live Rigidbody pose. It cannot accept a caller-authored object pose,
cannot change owner or joint, and refuses an already over-slip binding. This
prevents the active-finger target from being dominated by acquisition latency.

## Scenarios

| Scenario | Intent |
| --- | --- |
| `SphereTranslation` | Two-finger centroid translation while the palm is locked |
| `CylinderTranslation` | Thumb+Index translate while Middle remains at curl `0.34` as a stable third support, with the palm locked |
| `CylinderRotationX` | Measured three-finger rotation magnitude/sign constrained to palm-local X |
| `CylinderRotationY` | Measured three-finger rotation magnitude/sign constrained to palm-local Y |
| `FingerTransferRegrasp` | Continuous Ring/Little substitution, Thumb-to-four-finger-cage transfer and active motion on the same binding, Thumb return, then a separate fresh-epoch reacquisition case |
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
`ContactSetRebase` requires the exact new mask for two consecutive frames. The
first stable frame captures/rebases the immutable reference; later frames only
hold it. It never keeps submitting a changing manipulation target while a
finger is entering or leaving. Translation and rotation occur only in the
dedicated manipulation stages that follow.

The single production coordinator now has one additive `FingerCage` policy for
Index+Middle+Ring+Little. It is evaluated after the historical Thumb-backed
Power/Tripod/Pinch policies, so existing all-finger and Thumb grasps keep their
original labels. It is continuation-only: four non-Thumb contacts cannot cold
acquire or become a handover receiver, and an already-pending receiver takes
priority over cage continuation. During the explicit Thumb-to-other-fingers
transfer the same uncontested owner, runtime Joint and binding remain live
while those four fingers produce admitted active motion; Thumb then returns
before the other fingers release.
The later fresh-epoch separation/reacquisition remains a distinct regrasp case
and is not used to claim continuity.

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
`rotation_axis_constraint_palm_local`. Tests require the requested solver delta
to align with the declared axis and independently require non-trivial realized
Rigidbody rotation. They do not claim that intermittent contact and PhysX make
the realized endpoint axis exactly equal to the requested axis.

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
- the authorized absolute palm-relative request was accepted and exactly one
  `relative_target_commit` consumed it in that Host physics step;
- palm drift is at most 1 mm and 1 degree from the locked reference;
- routed 20-channel finger controls differ from the reference by at least 0.05
  in L2 norm.
- requested, replay-eligible and observed active finger masks agree exactly,
  selected analytic and Collider signed distances both lie in
  `[-8 mm, +6 mm]`, and their surface points agree within 3 mm.

The main trace deliberately distinguishes request admission from execution:
`target_request_accepted` is the queue result, while
`target_update_accepted`, `target_commit_count`,
`target_commit_host_physics_step` and `target_clamped` come from the matching
executor commit after `PhysicsStep`. Queue preview clamp metadata is kept only
as `target_request_preview_clamped`. Executor traces use
`neuralife.physical_grasp.v1.1.0`; v1 consumers must migrate from the old
`relative_target` event to `relative_target_commit` before treating a request
as applied motion.

The trace retains the requested and active finger masks, actual Elena
palm-local skin points, routed controls, wrist drift, source epoch/revision,
requested/desired/actual object pose, target clamp/refusal, constraint state and
terminal reason. It also records whether gravity compensation and support-table
collision isolation are active. The Stage 2 scene uses that free-space
configuration so table friction cannot masquerade as, or suppress, active
finger-driven motion; it still moves the same Rigidbody only through the same
authorized soft joint. A test must additionally assert a non-trivial observed
palm-relative displacement or rotation; `manipulation_counted` alone is not a
physics-success substitute. Because the constraint response is asynchronous,
contact validity and accepted command are checked on the counted command rows,
while the realized Rigidbody result is measured from the later settle row in
the same stage/binding. Both the fixed-wrist/zero-finger phase and the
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
  constellation and its requested solver delta is constrained to the declared
  palm axis; the realized pose is independently read from the Unity Rigidbody
  and is not asserted to have an exact endpoint axis. It is not a claim that
  axial spin of a perfectly symmetric cylinder can be recovered from geometry
  alone.
- The lab is an evidence and integration harness. Production manipulation
  policy remains outside this scene driver.

## Verification receipts

Verification is recorded by generated XML/NDJSON receipts and the delivery
evidence manifest, not asserted by this README. Receipts generated before the
pending-target and continuous `FingerCage` transfer revision are superseded;
their XML, NDJSON, manifest and hashes must not be cited for this source tree.
After code freeze, the focused Stage 2 and affected R19 suites, fourteen
scenario quartets and offline verifier are regenerated once. Exact commands,
UTC timestamps and final measurements belong in
`evidence/R19-stage2/Results.md`.

`evidence/R19-stage2/verify_stage2_traces.ps1` independently recomputes
non-trivial translation/rotation from actual palm-relative poses, enforces the
1 mm / 1 degree wrist limits, the 0.05 routed-finger delta, one live non-zero
binding owned by the expected hand, the hard-coded `[-8 mm, +6 mm]` analytic
and Collider bands, the 3 mm surface agreement, the four-stream joins above,
and the negative-control/drop contracts. It reconstructs each selected hand
point from the recorded rigid palm pose plus palm-local point and checks the
exported Collider relation. It does not read the scene's configured gate as
its acceptance threshold and does not accept the self-reported
`manipulation_counted` flag as sufficient evidence by itself.
