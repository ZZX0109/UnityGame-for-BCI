# JointCommandComposer Production-Path Review

## Conclusion

`JointCommandComposer` remains an independently validated capability module in R17. It is not inserted into the R13 production write path in this revision.

## Verified capability

- Frozen 20-channel count and ordering are preserved.
- Each layer carries an explicit mask, priority and source identity.
- ROM, velocity and acceleration limits are applied by the composer.
- Invalid dimensions, masks, non-finite values, unsupported degrees of freedom and invalid time steps return explicit rejection information.
- State belongs to one composer instance. Existing tests construct separate left and right instances and verify bilateral isolation.

## Current call graph

- Production hand tracking enters through `ControllerHandPair` and `HandInputRouter`.
- `HandInputRouter` owns the exclusive `HandRigDriver` writer claim and calls `ApplyRoutedControls` or `SmoothRoutedControls`.
- `JointCommandComposer` currently has no production call site. Its call sites are tests.
- Diagnostics, Editor tooling and legacy task/replay components still call `HandRigDriver.SetControls` directly. They are outside the R13 provider arbitration path and require an explicit migration plan before a composer can become a universal production stage.

## Why R17 does not insert it

Adding the composer inside `ControllerHandPair` would create a second decision point before the existing router. Adding it directly to `HandRigDriver` would mix arbitration with rig deformation and would affect diagnostics and saved replay. Adding an independent MonoBehaviour writer would violate the single-writer invariant.

The safe integration gate is therefore not met by the current public API.

## Required follow-up gate

1. Extend `HandInputRouter` with one per-hand composer state owned by the router.
2. Define the mapping from provider provenance, Source Epoch and assistance authority into `JointCommandLayer` without relabelling prediction as measurement.
3. Route only the final composed 20-channel vector through the existing exclusive writer claim.
4. Define reset behavior on source switch, Lost/Recovered and epoch change.
5. Migrate production runtime callers in a bounded change. Keep Editor diagnostics explicitly marked as direct diagnostic writes.
6. Re-run writer uniqueness, source switch, stale-frame, bilateral isolation and full EditMode/PlayMode suites.

Until these gates are met, retaining the composer as an isolated capability is the lower-risk production decision.
