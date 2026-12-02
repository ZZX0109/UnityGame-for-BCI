# ContactGraspLab

`ContactGraspLab.unity` is the R18 executable contact-to-grasp experiment. It
instantiates the production `FirstPersonHands.prefab`; the real Elena left and
right rigs, `VirtualHandHost`, `HandInputRouter`, `ControllerHandPair`, and both
`HandRigDriver` components remain in the route.

The lab intentionally does not create a second contact state machine, grasp
coordinator, authority source, constraint mapper, or physics owner. Its runtime
path is:

```
ElenaSkinContactSampler (one baked snapshot per hand/epoch/revision)
  -> GraspGeometryTarget analytic surface projection
  -> VirtualHandHost replay authorization and SubmitFingerContact
  -> FingerContactStateMachine
  -> BimanualGraspCoordinator
  -> GraspConstraintCommandMapper
  -> RecordingGraspPreviewCommandSink
```

## Run

1. Open `Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspLab.unity` in
   Unity 2022.3.62f3c1.
2. Enter Play Mode. `ContactGraspLabDriver` executes deterministic traces A, B,
   and C, updates the point/normal/status visualization, and writes both NDJSON
   files when complete.
3. Use **Neuralife > Virtual Hand > Build Contact Grasp Lab** to regenerate the
   scene from the standard production prefab. The builder never modifies the
   source prefab or Elena assets.

The generated traces are:

- `ContactGraspTrace.ndjson`: geometry, Host contact events, ownership
  transitions, and mapped `Attach`/`Update`/`Transfer`/`Release` commands.
- `PalmAcceptedRuntimeObservations.ndjson`: read-only palm/object poses bound to
  the exact routed hand `(hand, source_epoch, source_revision,
  source_timestamp)` identity.

Every synthetic sample declares `source_type=REPLAY` and `input_source=replay`.
Replay is explicitly opted in through an internal experiment-only Host seam and
cannot submit `ExternalTruth`. `source_timestamp` is source identity;
`decision_time` is the Host monotonic FSM clock. They are never substituted for
one another.

## Required scenarios

- A: left pinch on object 101, then live Tripod and Power upgrades, then
  release. The existing coordinator emits each mode change; the lab does not
  classify grasps itself.
- B: left ownership, right receiver grasp, pending handover, transfer, and right
  release.
- C: tracking loss, epoch restart, explicit separation, reacquisition, then
  object 101 -> 202 switch with `Cancel(ObjectSwitch)`.

There is no `Joint`, Rigidbody constraint, forced attachment, contact-force
estimate, device claim, or feedback from object motion into hand tracking.

