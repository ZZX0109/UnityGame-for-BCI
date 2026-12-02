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
  -> authorized live-pose rebase / bounded palm-relative target
  -> same PhysicalGraspExecutor binding
```

The Stage 2 driver is the only experiment orchestrator. It does not own
contact, grasp mode, object ownership, source authority or a Joint.

## Shared-file changes to review

| File | Narrow reason |
| --- | --- |
| `ContactGraspLabDriver.cs` | Deterministic per-finger replay seam, normalized joint quaternions, latest-step read-only snapshots |
| `PhysicalGraspLabDriver.cs` | Opt-in external experiment control; legacy default remains false; existing mass/friction acquire windows gain a symmetric two-sample debounce margin |
| `PhysicalGraspExecutor.cs` | Bounded target update plus live-Rigidbody reference rebase on an already-authorized binding |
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
6. Verify `ContactGraspTrace.ndjson` is byte-identical to the baseline; test
   runs must not replace the committed R18 fixture.

## Downstream interface

Downstream H10 evaluation and the future FreeHandSandbox should consume:

- `object_id`, `target_id`, `hand`, `source_epoch`,
  `source_revision`, `sample_id` and timestamps;
- actual/requested/desired palm-relative pose;
- requested and active finger masks plus actual Elena palm-local skin points;
- owner, grasp mode, binding joint id, slip/limit and terminal fields;
- explicit actuation/provenance and orientation-observability metadata.

They must not call the Stage 2 scenario builder as a production controller.
FreeHandSandbox manual input must enter the existing router/Host authority path;
it cannot copy this deterministic replay source or directly write a rig or
object Transform.

## Rollback

Revert only the Stage 2 delivery commit(s). The accepted R19 corrective
baseline, original R19 scene/evidence and R18 integration history remain
unchanged.
