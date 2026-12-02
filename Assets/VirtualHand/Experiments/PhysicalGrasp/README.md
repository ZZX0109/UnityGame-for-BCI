# R19 Physical Grasp Lab

`PhysicalGraspLab.unity` is the software-only Unity physics experiment for the
authorized virtual-hand grasp chain. It instantiates the real Elena left and
right hands, reuses the R18 contact/ownership/command path, and applies only
mapper-authorized commands to Rigidbody constraints.

## Run

1. Open `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity`.
2. Enter Play Mode.
3. Use the on-screen panel to choose an object and grasp mode, run one
   deterministic stage, start the automatic scenario sequence, or reset.
4. Use **Export physical trace** to write `PhysicalGraspTrace.ndjson` and its
   sibling `PhysicalGraspTrace.executor.ndjson`.

The automatic input is marked `REPLAY`. It is not device, human, force-sensor,
or clinical evidence. Object poses and velocities in the trace are Unity
Rigidbody observations. Diagnostic force/slip estimates from earlier tasks are
not relabelled as physical measurements.

## Runtime contract

- `VirtualHandHost`, `FingerContactStateMachine` and
  `BimanualGraspCoordinator` remain the only contact and ownership authority.
- `GraspConstraintCommandMapper` is the only transition-to-command mapper.
- `PhysicalGraspExecutor` consumes the mapper's already validated command and
  never infers ownership from a pose, gesture name, or collider overlap.
- Physical objects are never parented to a hand and are not moved through
  `Transform` during a running experiment.
- Reset and initial scene construction may assign Rigidbody position and
  rotation while no binding is active.

## Controls

The lab driver exposes `StartAutoDemo`, `StepDemo`, `ResetLab`, `SelectObject`,
`SelectGraspMode`, `SetMass`, `SetFriction`, and `Export`. The same operations
are available in its compact IMGUI panel for manual inspection.

The 12 scenario identifiers cover left cube placement, right sphere rotation,
cylinder transport, fine pinch, both transfer directions, independent objects,
one loss-and-new-epoch recovery sequence, stale/duplicate protection, release
independence, insufficient-contact refusal, and mass/friction comparison.
Completion is derived from actual constraints, Rigidbody state, primitive
collider overlap and Rigidbody-center containment in the authored goal zone. A
stage that does not obtain the required authorized contact is recorded as
incomplete and is never promoted to a synthetic success. The production-scene
PlayMode gate asserts the behavior of every scenario; merely reaching the last
stage is not a pass.

Every driver row declares `source_type=REPLAY` and
`physics_source=UNITY_SIMULATION`. It stores the Rigidbody world pose, linear
and angular velocity, canonical coordinator owner, live-constraint state, goal
overlap, mass/friction parameters, source epoch/revision, and any authorized
anchor-update refusal. `validity` describes whether the observed data are
finite and structurally valid; `expectation_met` is a separate observed test
outcome and is never used to relabel failed behavior as valid.

`fixed_step_index` and `fixed_time_s` are scenario-relative, so they remain
stable when scenarios are run alone or in a different suite order. The sibling
executor trace contains the accepted command/transition sequences, desired and
actual poses, soft-constraint error, slip, force/torque limits and terminal
reason. Contact geometry remains in the separately exported `.contacts.ndjson`.

The builder sizes the reusable analytic targets from real Elena tip
Transforms plus a documented replay-envelope margin. That margin is a
deterministic lab accommodation, not an estimate of a physical object, hand
size, force or anatomical measurement.
