# R19 Stage 2 Codex Integration Guide

## Baseline and scope

- Branch: `codex/virtual-hand-stage2-inhand-r19`
- Accepted corrective baseline:
  `885f5a78d4a706ed5f7273a0da03e4af5cdc6223`
- Scene:
  `Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationLab.unity`
- Evidence root: `evidence/R19-stage2`

The delivery extends the accepted R19 physical-grasp branch. It is not a
replacement Host, contact system, ownership ledger or physics executor, and it
must not be merged directly to `main` before the registered R19 integration
gate.

## Reuse call graph

```text
REPLAY 26-joint frame
  -> XRHandsPoseProvider
  -> single HandInputRouter
  -> existing HandRigDriver / real Elena L+R
  -> ElenaSkinContactSampler
  -> VirtualHandHost / FingerContactStateMachine
  -> BimanualGraspCoordinator
  -> GraspConstraintCommandMapper
  -> single PhysicalGraspExecutor / existing ConfigurableJoint
  -> Rigidbody state

Elena skin constellation + authorized palm observation
  -> InHandManipulationMath
  -> authorized live-pose rebase / pending absolute palm-relative target
  -> one bounded commit per object and explicit Host physics-step identity
  -> same PhysicalGraspExecutor binding
```

The Stage 2 driver is the only experiment orchestrator. It does not own
contact, grasp mode, object ownership, source authority or a Joint.
During acquisition it may fit the authorized wrist pose from a superset of
actual Elena finger samples, but it still submits only the stage's original
contact-eligibility mask. The fitting superset must never be interpreted as an
active-contact, grasp-mode or ownership mask.

## Shared-file changes to review

| File | Narrow reason |
| --- | --- |
| `ContactGraspLabDriver.cs` | Deterministic per-finger replay seam, normalized joint quaternions, latest-step read-only snapshots, and opt-in preferred-depth/stable-object filters whose defaults preserve R19 behavior |
| `ElenaSkinContactSampler.cs` | Opt-in selection of the real Elena skin vertex nearest a preferred signed depth; existing mesh readback and default closest-surface selection are retained |
| `PhysicalGraspLabDriver.cs` | Opt-in external experiment control; manual stepping is queued to the next real FixedUpdate; legacy defaults and the existing mass/friction behavior remain otherwise intact |
| `BimanualGraspCoordinator.cs` | One continuation-only four-non-thumb `FingerCage` policy; cold acquisition, receiver candidacy and pending-handover interception are forbidden |
| `PhysicalGraspExecutor.cs` | Binding-generation-scoped pending target, newer-anchor expiry and one bounded commit per Host physics step; commit records carry the actual identity and clamp |
| `PhysicalGraspExecutorTests.cs` | Owner/epoch/time/finite/envelope/rebase/refusal tests |

All other runtime, scene and test additions are under the Stage 2 experiment,
manipulation math or evidence paths.

## Integration checks

1. Confirm the target branch contains baseline `885f5a7` and no alternate
   Host, Router, FSM, coordinator or physical executor.
2. Run the focused EditMode and PlayMode receipts listed in
   `evidence/R19-stage2/Results.md`.
3. Run `evidence/R19-stage2/verify_stage2_traces.ps1`.
4. Re-run the accepted R19 physical-grasp and R18 contact-seam regressions.
5. Check scene uniqueness: one Host, one Router, one executor and zero
   serialized Joint instances.
6. Confirm the Stage 2 scene references the deterministic 120-segment convex
   `Stage2CylinderCollider.asset`; it must not fall back to the primitive
   capsule collider.
7. Confirm the Thumb-open transfer interval reports `FingerCage`, retains one
   canonical owner and one original runtime Joint, and includes admitted
   non-Thumb finger-driven motion before Thumb returns.
   Also confirm four non-Thumb contacts cannot cold-acquire or receive a
   handover and that an existing receiver still completes on owner release.
8. For every counted row, independently reconstruct each hand surface point
   from the recorded rigid palm pose and palm-local point. Require both
   analytic and Collider signed distances in `[-0.008, +0.006] m` and at most
   `0.003 m` separation between their surface points. These review constants
   must not be read from the scene's serialized gate.
9. Check contact/authorization on counted command rows, but evaluate the
   realized Rigidbody displacement/rotation on the subsequent settle row in
   the same stage and binding. The soft joint response is asynchronous.
10. Confirm `gravity_compensated=true` and
   `support_collision_ignored=true` are exported for this free-space lab, and
   that object motion still goes only through the existing executor/joint.
11. For every `ContactSetRebase`, require two consecutive exact-mask frames,
    one reference capture/rebase, and only held-reference rows afterward. No
    changing relative target may be submitted until the dedicated manipulation
    stage.
12. Confirm dynamic fresh reacquisition uses observed Rigidbody velocity only
    as feed-forward in the routed wrist command. There must be no target
    Transform or Rigidbody-velocity assignment.
13. Confirm acquisition fitting and eligibility remain distinct: all-five
    fitting for initial transfer/gait acquisition, Thumb-through-Ring fitting
    for initial mode-switch acquisition, and the original requested mask for
    FSM eligibility. Depth targets are
    `-6.5 mm` for those scenarios and `-7 mm` for tracking-loss fresh-epoch
    recovery, all under the same `[-8 mm, +6 mm]` final gate.
14. In `CylinderTranslation`, confirm Middle stays at curl `0.34` from
    reference through the translation while Thumb and Index change.
15. Verify `ContactGraspTrace.ndjson` is byte-identical to the baseline; test
   runs must not replace the committed R18 fixture.

## Downstream interface

Downstream H10 evaluation and the future FreeHandSandbox should consume:

- `object_id`, `target_id`, `hand`, `source_epoch`,
  `source_revision`, `sample_id` and timestamps;
- actual/requested/desired palm-relative pose;
- requested and active finger masks plus actual Elena palm-local skin points;
- owner, grasp mode, binding joint id, slip/limit and terminal fields;
- explicit actuation/provenance and orientation-observability metadata.

For cylinder X/Y trials, downstream acceptance may assert the requested solver
delta aligns with the declared palm-local axis and separately assert
non-trivial realized Rigidbody rotation. It must not reinterpret those two
facts as proof that the realized endpoint axis exactly equals the request.

They must not call the Stage 2 scenario builder as a production controller.
FreeHandSandbox manual input must enter the existing router/Host authority path;
it cannot copy this deterministic replay source or directly write a rig or
object Transform.

The explicit Thumb-to-other-fingers phase uses the additive four-non-thumb
`FingerCage` mode. It is legal only as continuation of an uncontested existing
grasp. It must preserve the canonical owner, original runtime Joint and one
binding while Thumb is open, admit non-Thumb finger-driven Rigidbody motion,
then overlap Thumb before the other fingers release. A later separation, source
epoch advance and Thumb+Index reacquisition deliberately exercises the distinct
fresh-binding regrasp path; it is not evidence for the continuous transfer.

Consumers must treat `contact_set_rebase_held` as a lifecycle/reference row,
not as manipulation actuation. Realized manipulation evidence begins only in a
following translation or rotation stage. Likewise, acquisition velocity
feed-forward describes routed-hand pursuit of a moving target; it is not an
authored object trajectory or physical-result sample.

Executor schema `neuralife.physical_grasp.v1.1.0` splits request events
(`relative_target_queued`, `relative_target_replaced`,
`relative_target_duplicate`) from physical application
(`relative_target_commit`/`relative_target_commit_refused`). Integrators must
join a commit by object, observation identity, binding generation and Host step;
queue acceptance alone is never an applied-motion result.

## Rollback

Revert only the Stage 2 delivery commit(s). The accepted R19 corrective
baseline, original R19 scene/evidence and R18 integration history remain
unchanged.
