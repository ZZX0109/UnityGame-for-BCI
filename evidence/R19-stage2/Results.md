# R19 Stage 2 In-Hand Manipulation Results

## Delivery identity

- Unity: `2022.3.62f3c1`
- Baseline: `885f5a78d4a706ed5f7273a0da03e4af5cdc6223`
- Branch: `codex/virtual-hand-stage2-inhand-r19`
- Data source: deterministic `REPLAY` over `UNITY_SIMULATION`
- Coordinate units: metres, radians, seconds; quaternions are XYZW
- Acceptance corpus: 14 scenarios and 56 joined NDJSON streams

This is software/physics evidence. It is not device, human, clinical or force
measurement data.

## Executed verification

| Receipt | Result | UTC interval | Duration |
| --- | --- | --- | ---: |
| `editmode-stage2-final.xml` | 26/26 passed | 10:36:05–10:36:07 | 2.240 s |
| `playmode-stage2-final.xml` | 12/12 passed | 10:53:16–10:55:39 | 142.738 s |
| `playmode-r19-physics-regression.xml` | 7/7 passed | 10:36:41 | 0.214 s |
| `playmode-r19-scene-regression.xml` | 2/2 passed | 10:41:10–10:41:53 | 43.316 s |

`verify_stage2_traces.ps1` returned
`STAGE2_TRACE_VERIFICATION_PASS scenarios=14` after the final PlayMode run.
It independently joins the main, contact, executor and palm streams, then
recomputes physical motion and enforces wrist, finger, ownership, binding,
contact-set, terminal and recovery invariants.

## Evidence corpus

- Main manipulation stream: 1,436 rows
- Canonical contact stream: 19,285 rows
- Existing executor stream: 1,055 rows
- Accepted palm observation stream: 2,864 rows
- Total acceptance data: 33,050,581 bytes
- Palm observations: all valid; maximum pose-pair skew is 0 s
- Executor commands: 16 Attach, 19 Update and 16 Release
- Coordinator transitions: 16 GraspAcquired, 19 GraspMaintained,
  8 GraspCancelled and 8 GraspReleased
- Physical terminals: 8 Released, 7 Cancelled and exactly 1 SlipDropped

All files are enumerated in `manifest.tsv`; `SHA256SUMS.txt` is the immutable
content receipt. The four scene-adjacent `InHandManipulationTrace*.ndjson`
files are byte-identical copies of the accepted `SphereTranslation` quartet,
not stale builder placeholders.

## Scenario results

| Scenario | Rows / span | Acceptance evidence |
| --- | --- | --- |
| SphereTranslation | 86 / 1.416667 s | Fixed-wrist finger-driven displacement 0.007626 m; exact mask 3 |
| SphereTranslationOutward | 86 / 1.416667 s | Outward displacement 0.014457 m; exact mask 3 |
| CylinderTranslation | 126 / 2.083333 s | Displacement 0.016232 m; exact mask 7 |
| SphereRotation | 96 / 1.583333 s | Rigidbody relative rotation 0.536377 rad; exact mask 7; marker-backed orientation |
| CylinderRotationX | 136 / 2.250000 s | Relative rotation 0.166375 rad; realized endpoint axis `abs(dot(X))=0.882911` |
| CylinderRotationY | 136 / 2.250000 s | Relative rotation 0.127031 rad; realized endpoint axis `abs(dot(Y))=0.964328` |
| BoxRotation | 116 / 1.916667 s | Relative rotation 0.042580 rad; exact mask 15 |
| FingerGaiting | 133 / 2.200000 s | Two `15→31→23→31` gait cycles with continuous owner and binding |
| FingerTransferRegrasp | 93 / 1.533333 s | `15→31→23→31`, then release; transfer/regrasp keeps the canonical binding |
| GraspModeSwitch | 73 / 1.200000 s | `Pinch/3→Power/15→Tripod/7→Pinch/3→Power/15` on one physical chain |
| SlipDropRecovery | 117 / 1.933333 s | Exactly one SlipDropped; epoch 5 binding replaced by fresh epoch 6 binding; recovered motion 0.031319 m |
| TrackingLossRecovery | 114 / 1.883333 s | Epoch 5 binding cancelled, epoch 6 creates a new binding; recovered motion 0.032102 m |
| WristDrivenNegativeControl | 63 / 1.033333 s | Wrist moves 0.018462 m while palm-relative drift is 0.003014 m; zero counted manipulation rows |
| PresetTrajectoryNegativeControl | 61 / 1.000000 s | Zero direct object Transform writes and zero counted manipulation rows |

Positive displacement/rotation maxima include only rows where
`manipulation_counted=true`. Positive rows must also be `FINGER_REPLAY`, remain
within the 1 mm / 1 degree locked-wrist limit, retain owner plus live non-zero
binding, and match requested/eligible/observed contact masks exactly.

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
- The accepted R19 analytic contact volumes include a bounded penetration
  allowance of 0.16 m and outside distance limit of 0.006 m. These are explicit
  lab validity gates, not anatomical penetration or force claims.
- Sphere surface geometry is orientation-unobservable; its Transform rotation
  is reported only with an explicit asymmetric marker. A symmetric cylinder's
  axial spin likewise needs its marker.
- The lab is an integration/evidence harness, not a production autonomous
  manipulation policy and not FreeHandSandbox.
