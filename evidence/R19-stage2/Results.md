# R19 Stage 2 In-Hand Manipulation Results

## Delivery identity

- Unity: `2022.3.62f3c1`
- Baseline: `885f5a78d4a706ed5f7273a0da03e4af5cdc6223`
- Branch: `codex/virtual-hand-stage2-inhand-r19`
- Data source: deterministic `REPLAY` over `UNITY_SIMULATION`
- Main trace schema: `neuralife.r19-inhand/1.2.0`
- Coordinate units: metres, radians, seconds; quaternions are XYZW
- Acceptance corpus: 14 scenarios and 56 joined NDJSON streams

This is software/physics evidence. It is not device, human, clinical or force
measurement data.

## Executed verification

| Receipt | Result | UTC interval | Duration |
| --- | --- | --- | ---: |
| `editmode-stage2-final.xml` | 26/26 passed | 13:31:38–13:31:40 | 2.201 s |
| `playmode-stage2-final.xml` | 12/12 passed | 13:48:39–13:53:13 | 273.869 s |
| `playmode-r19-physics-regression.xml` | 7/7 passed | 13:32:09 | 0.221 s |
| `playmode-r19-scene-regression.xml` | 2/2 passed | 13:32:38–13:33:21 | 43.256 s |

`verify_stage2_traces.ps1` returned
`STAGE2_TRACE_VERIFICATION_PASS scenarios=14` after the final PlayMode run.
It independently joins the main, contact, executor and palm streams, then
recomputes physical motion and enforces wrist, finger, ownership, binding,
contact-set, terminal and recovery invariants. The independent geometry gate
uses review-owned constants, not the scene configuration: both analytic and
Unity Collider signed distances must lie in `[-0.008, +0.006] m`, and their
surface points must agree within `0.003 m`.

## Evidence corpus

- Main manipulation stream: 2,894 rows
- Canonical contact stream: 35,444 rows
- Existing executor stream: 1,271 rows
- Accepted palm observation stream: 5,780 rows
- Total acceptance data: 63,633,236 bytes
- Palm observations: all valid; maximum pose-pair skew is 0 s
- Executor commands: 17 accepted Attach, 26 accepted Update and 16 accepted
  Release; exactly 1 stale Release is refused with `MissingBinding`
- Coordinator transitions: 17 GraspAcquired, 26 GraspMaintained,
  2 GraspCancelled and 15 GraspReleased
- Physical terminals: 15 Released, 1 Cancelled and exactly 1 SlipDropped

All files are enumerated in `manifest.tsv`; `SHA256SUMS.txt` is the immutable
content receipt. The four scene-adjacent `InHandManipulationTrace*.ndjson`
files are byte-identical copies of the accepted `SphereTranslation` quartet,
not stale builder placeholders.

## Scenario results

| Scenario | Rows / span | Acceptance evidence |
| --- | --- | --- |
| SphereTranslation | 201 / 3.333334 s | Fixed-wrist finger-driven displacement 0.007009 m; exact mask 3 |
| SphereTranslationOutward | 191 / 3.166667 s | Outward displacement 0.018467 m; exact mask 3 |
| CylinderTranslation | 196 / 3.250000 s | Displacement 0.011249 m; exact mask 7 |
| SphereRotation | 253 / 4.200000 s | Rigidbody relative rotation 0.204428 rad; exact mask 7; marker-backed orientation |
| CylinderRotationX | 260 / 4.316667 s | Rigidbody relative rotation 0.062496 rad; requested solver delta constrained to palm-local X; 6 counted rows |
| CylinderRotationY | 231 / 3.833334 s | Rigidbody relative rotation 0.244091 rad; requested solver delta constrained to palm-local Y; 41 counted rows |
| BoxRotation | 238 / 3.950000 s | Relative rotation 0.345580 rad; exact mask 15 |
| FingerGaiting | 180 / 2.983333 s | Two `15→31→23→31` gait cycles with continuous owner and binding |
| FingerTransferRegrasp | 250 / 4.150000 s | `15→31→23→31`, explicit Thumb release to other fingers, canonical terminal, fresh-epoch Thumb+Index reacquisition and a new binding |
| GraspModeSwitch | 141 / 2.333333 s | `Pinch/3→Power/15→Tripod/7→Pinch/3→Power/15` on one physical chain |
| SlipDropRecovery | 251 / 4.166667 s | Exactly one SlipDropped; epoch 5 binding replaced by fresh epoch 6 binding; recovered motion 0.010374 m |
| TrackingLossRecovery | 244 / 4.050000 s | Epoch 5 binding cancelled, epoch 6 creates a new binding; recovered motion 0.021940 m |
| WristDrivenNegativeControl | 130 / 2.150000 s | Wrist moves 0.018462 m while maximum palm-relative drift is 0.001615 m; zero counted manipulation rows |
| PresetTrajectoryNegativeControl | 128 / 2.116667 s | Zero direct object Transform writes and zero counted manipulation rows |

`manipulation_counted=true` rows establish command admission. They must be
`FINGER_REPLAY`, remain within the 1 mm / 1 degree locked-wrist limit, retain
owner plus a live non-zero binding, and match requested/eligible/observed
contact masks exactly. Physical displacement/rotation maxima are independently
recomputed from the action and later settle rows against the immutable initial
palm-relative pose; they are not limited to the command-admission rows.

Contact validity and target acceptance are evaluated on the counted command
rows. Realized translation/rotation is evaluated at the later settle row of
the same stage and binding because a soft `ConfigurableJoint` responds
asynchronously. This timing distinction prevents an accepted target from being
reported as realized motion before the Rigidbody has completed its response.

Contact-set changes use a two-frame exact-mask stability gate. The first stable
row captures/rebases the immutable constellation and subsequent rebase rows
hold it; they do not continue driving the target. Only the following dedicated
translation/rotation stage may count as manipulation.

Acquisition wrist fitting and FSM eligibility are intentionally separate. The
initial transfer/gait acquisition uses all five actual Elena finger samples
for the overdetermined rigid fit, and initial mode-switch acquisition uses
Thumb through Ring, while the original stage mask remains the only
eligibility/contact mask. Their desired depth is
`-6.5 mm`; tracking-loss fresh-epoch recovery uses `-7 mm`; every sample still
must pass the unchanged `[-8 mm, +6 mm]` independent gate. A moving released
body is pursued with observed Rigidbody-velocity feed-forward in the routed
wrist command, never by assigning the body Transform or velocity.

`CylinderTranslation` keeps Middle curl fixed at `0.34` as third-finger
support while Thumb and Index provide the translation change. The result is
still measured from the real routed Elena pose and settled Rigidbody state.

## Failure and recovery semantics

The single slip fault is explicitly labelled software fault injection. The
existing executor emits `SlipExceeded / SlipDropped`, deletes its binding, and
rejects the later stale Release with `MissingBinding`. Recovery requires a new
source epoch and a different runtime Joint instance before motion can count.
Tracking-loss recovery follows the same fresh-epoch/no-old-binding rule.

## R19 regression correction

The first final scene-regression run exposed a boundary-only timing defect in
`MassFrictionComparison`: the low-profile `GraspAcquired` transition landed in
the first motion frame although the executor still produced exactly two Attach
and two Release commands. The acquire window was increased symmetrically from
7 to 9 samples, leaving one full debounce sample of margin without changing
contact policy, ownership or constraint behavior. The unchanged strict test
then passed 2/2.

## Limitations

- PhysX trajectories are not claimed byte-identical across Unity/platform/
  hardware changes; logical replay identities, ordering and acceptance inputs
  are deterministic.
- Counted Stage 2 geometry is restricted to `[-8 mm, +6 mm]` by both the
  analytic target and an independent Unity Collider query; analytic and
  Collider surface points must agree within 3 mm. Deep penetration is rejected,
  not treated as a lab allowance.
- Preferred-depth replay sampling chooses a real Elena skinned-mesh vertex
  nearest the `-5.5 mm` acquisition target. It does not synthesize a contact
  point and does not change the sampler's default closest-surface behavior.
- The cylinder uses a deterministic 120-segment, 242-vertex convex
  MeshCollider. Stage 2
  runs with gravity compensation and the support-table collision ignored so
  table contact cannot dominate finger-driven free-space manipulation.
- Cylinder X/Y acceptance proves declared-axis alignment of the requested
  solver delta plus separately observed non-trivial Rigidbody rotation. It
  does not claim the realized physical endpoint axis exactly matches the
  requested axis.
- Sphere surface geometry is orientation-unobservable; its Transform rotation
  is reported only with an explicit asymmetric marker. A symmetric cylinder's
  axial spin likewise needs its marker.
- The lab is an integration/evidence harness, not a production autonomous
  manipulation policy and not FreeHandSandbox.
