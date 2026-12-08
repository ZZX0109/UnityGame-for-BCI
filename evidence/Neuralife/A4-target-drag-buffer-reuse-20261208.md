# A4 fingertip drag buffer reuse

## Change

The real interactive path calls the IK solver synchronously for each target-handle drag update. The drag path now reuses one `FingertipIkResult` per hand, its per-target result objects while the target count stays stable, and the latest target-status rows. It also passes the read-only `HandRigDriver.LastControls` array through directly; the solver validates and reads that array without modifying it.

The public `FingertipIkPoseProvider.SolveTargets` and `FingertipTargetLab.SetTarget` entry points continue to create independent solve-result objects. The new reuse path is limited to `FingertipTargetHandle.ApplyPosition`. `LastResult` and `LastStatuses` represent the current live state during dragging; callers that need historical values must copy the fields they retain.

## Verification

- Added a focused builder regression assertion that two handle updates reuse the solve result, tip row, and target-status row while updating the target position.
- `git diff --check`: passed.
- Unity EditMode/PlayMode, compilation, build, and XML: not run. The formal scheduler remains `SAFE_STOP`, and the current H02-110 task specification prohibits Unity verification until the gate is lifted.
- No Unity runtime, GC allocation, frame-time, or actual Elena bone measurements were made. Allocation reduction is established by source-path inspection only; no performance gain is claimed.
- Shared `VirtualHandHost`, `HandInputRouter`, and `HandRigDriver` files, production baseline, and other worktrees were not changed.
