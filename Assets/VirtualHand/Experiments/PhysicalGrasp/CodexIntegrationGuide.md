# R19 Integration Guide

## Production seam

R19 extends the accepted R18 scene graph at one narrow seam:

1. `ContactGraspLabDriver` remains the sole consumer of Host contact events and
   coordinator transitions.
2. The existing `GraspConstraintCommandMapper` validates and orders each
   transition once.
3. `CompositeGraspPreviewCommandSink` sends that exact immutable command to the
   existing trace sink and the new `PhysicalGraspExecutor`.
4. `PhysicalGraspLabDriver` may update an existing binding only with the latest
   palm pose returned by `TryGetLatestAuthorizedPalm`; it does not infer an
   owner or drain Host queues.

Do not connect the executor to raw collision callbacks, hand gestures, control
channels, or another coordinator.

## Scene authoring

Run **Neuralife > Virtual Hand > Build R19 Physical Grasp Lab**, or call:

```
Neuralife.VirtualHand.Editor.PhysicalGraspLabBuilder.BuildSceneFromCommandLine
```

The builder first calls `ContactGraspLabBuilder.CreateSceneContents`, so the
R18 and R19 labs share the same real Elena prefab, Host, router, samplers,
analytic geometry targets, contact FSM and grasp coordinator. It then adds one
Rigidbody/profile per target, one executor, static environment, trigger goals,
visual markers and the R19 driver. No Joint is serialized in the scene; one can
exist only after an authorized runtime Attach.

## Merge order

The R19 branch is based on the centralized R18 integration commit. Preserve
these dependencies when integrating:

1. R18 integration registry and ContactGrasp production-chain scene.
2. Runtime physical executor and the minimal authorized-command fan-out seam.
3. PhysicalGrasp experiment assembly, builder, generated scene and evidence.
4. EditMode and PlayMode tests.

The review evidence has three complementary streams per scenario:

- `<Scenario>.contacts.ndjson`: Elena geometry, Host/FSM/coordinator/mapper.
- `<Scenario>.ndjson`: scenario-relative Rigidbody and goal observations.
- `<Scenario>.executor.ndjson`: commands, soft-joint steps and terminals.

Do not infer a physical pass from mapper acceptance alone. The executor stream
and the scene behavior assertions are the physical source of truth.

Do not raw-merge isolated branches that introduce another contact FSM, router,
20-channel mapping, filter, source authority, ownership coordinator or
hand-parented carry implementation. Selectively port only unique behavior
through the owners listed in `RedundancyAudit.md`.

## Downstream use

Downstream physical tasks should read `PhysicalGraspBindingSnapshot` and trace
records. They must not mutate executor binding tables or treat an anchor pose as
new tracking input. H10 palm-relative translation/rotation remains a read-only
measurement seam; R19 does not feed object motion back into `HandRigDriver`.
