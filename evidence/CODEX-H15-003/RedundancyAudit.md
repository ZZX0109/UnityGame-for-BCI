# CODEX-H15-003 redundancy audit

## Result

The change extends the existing `VirtualHandHost` → `HandInputRouter` →
`HandRigDriver.ApplyRoutedControls` chain. It adds no Manager, second router,
second rig writer, second contact state machine, grasp coordinator, source
authority service, IK/FK path, ownership path, or physics executor.

`JointCommandComposer` remains the one existing composition implementation.
The router owns one composer state per hand because velocity/acceleration and
source-switch history must be bilateral and independent.

## Removed during strict review

- Replaced the per-grant GUID dictionary with one router generation carried by
  an unforgeable Host-issued grant. Disable/re-enable invalidates all old grants
  without a second capability registry.
- Made the `FINAL_OUTPUT` lane the sole stored composed-controls/wrist payload;
  removed duplicate final controls, wrist pose, output revision and active
  state from `IngressState`.
- Removed aggregate accepted/rejected counters, per-channel winner arrays,
  duplicated mutable authority, decision identity copies, source-category
  strings, and separate finger/wrist publication counters. The six lanes,
  `ControlWrites`, and FINAL revision retain the required diagnostics.
- Stored the synergy final pose once per hand instead of cloning it into both
  INFERENCE and ASSISTANCE lanes. Those lanes still retain their distinct raw
  contributions and shared-control authority.
- Coalesced bilateral grant loss so composer reset/final invalidation happens
  once per hand, not once per cleared lane.
- Kept the explicit-tick seam internal to test assemblies. Production callers
  use Unity `Time.frameCount`; no public caller can invent a route tick.
- Deleted the temporary zero-consumer `IHostFrameTick` compile shim and all
  temporary response-file support files before delivery.

## New API consumers

- `AuthorizedHandInputGrant`, `Frame`, and `Decision`: consumed by the public
  Host authorization/submission/loss lifecycle.
- `AuthorizedHandInputSnapshot` and its six lane snapshots: consumed by the
  FreeHandSandbox-facing diagnostic API and targeted tests/evidence.
- `AuthorizedIngressProvider`: consumed by existing `ActiveProviderLeft/Right`
  and the established `TryGetTrackedWrist`/`ControllerHandPair` wrist path.
- `HandSynergyInputProvider.TryGetSeparatedLanes`: consumed only by the existing
  router to audit INFERENCE, ASSISTANCE, and their already-arbitrated final pose.

## Line accounting

Compared with baseline `885f5a78`, tracked production files currently contain
1,342 additions and 17 deletions: net +1,325 lines. `HandInputRouter.cs` is
1,193 additions and 15 deletions: net +1,178 lines. The first strict draft was
1,508 additions and 17 deletions, so the subtractive pass removed 166 added
production lines while preserving the required six-lane and safety semantics.

The complete scoped working tree, including 1,359 lines of targeted tests,
metadata and evidence, is 2,701 additions and 17 deletions: net +2,684 lines.
No Unity result XML or fabricated execution receipt is included.
