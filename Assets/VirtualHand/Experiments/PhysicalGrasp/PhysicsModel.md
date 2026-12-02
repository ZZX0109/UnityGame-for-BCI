# R19 Physics Model

## Scope and truth labels

R19 is a deterministic Unity 2022.3 software simulation. The source is always
`REPLAY`, and physics observations are labelled `UNITY_SIMULATION`. They are not
human, device, force-sensor, clinical, or biomechanical measurements.

The production contact and ownership chain remains:

`Elena Transform -> ElenaSkinContactSampler -> VirtualHandHost -> FingerContactStateMachine -> BimanualGraspCoordinator -> GraspConstraintCommandMapper`

Only an accepted mapper command reaches `PhysicalGraspExecutor`. Collider
overlap, distance, a UI selection, and a replay pose cannot create ownership.

## Constraint

Each authorized object has at most one `ConfigurableJoint`. The joint is on the
object Rigidbody and connects to one private kinematic anchor Rigidbody. The
anchor is not a hand child. It represents the accepted palm pose plus the
object-to-palm relative pose captured by the Attach or Transfer command.

The joint uses finite linear and angular drives instead of a locked or infinite
constraint. The target equations are conceptually:

```
x_target = T_world_anchor * x_object_in_anchor
q_target = q_world_anchor * q_object_in_anchor
F = clamp(k_x * position_error - c_x * linear_velocity, max_force)
tau = clamp(k_q * rotation_error - c_q * angular_velocity, max_torque)
```

Unity integrates the final motion and collision response. No runtime object
`Transform` assignment, hand parenting, or kinematic carry is used.

## Default authored parameters

| Parameter | Default |
| --- | ---: |
| linear spring | 850 N/m |
| linear damper | 58 N*s/m |
| angular spring | 95 |
| angular damper | 12 |
| maximum drive force | 32 N |
| maximum drive torque | 4.5 N*m |
| maximum tolerated slip | 0.14 m |
| solver iterations | 12 |
| solver velocity iterations | 8 |

The authored sphere, cube and cylinder masses are 0.18 kg, 0.32 kg and 0.24 kg.
Static/dynamic friction is set per body and can be varied by the lab driver.
These parameters make mass and friction changes observable without claiming a
calibrated hand-force model.

## Lifecycle invariants

- `Attach`: validate object identity, owner, observation, object pose and body;
  create exactly one anchor and one joint.
- `Update`: keep the existing joint; update mode/profile and accepted anchor.
- `Transfer`: atomically replace owner/relative anchor data while retaining one
  physical constraint. There is never a dual-owner interval in the executor.
- A discontinuous authorized palm update that would place the desired object
  farther than the profile's maximum tolerated slip is refused before mutating
  the anchor. This preserves the last safe joint while the existing coordinator
  completes a pending Transfer or Release; it does not create ownership.
- `Release` / coordinator cancellation: destroy the joint and private anchor;
  leave the object dynamic under gravity and collision.
- tracking loss, epoch reset and `ReleaseAll`: follow the same terminal cleanup.

## Reproducibility

The driver trace records scenario-relative fixed-step time, source
epoch/revision, palm-relative pose, desired and actual Rigidbody pose/velocity,
constraint error, slip, mass, friction, primitive overlap, goal-center
containment, validity and anchor-update refusal. Its sibling executor trace
records every accepted/refused command, transition/command sequence, physics
step and terminal reason.
Pairing uses object ID plus source identity, never array index. Quaternion
comparison uses `abs(dot(q1,q2))`, preserving the global `q/-q` equivalence.
