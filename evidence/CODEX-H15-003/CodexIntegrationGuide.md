# CODEX-H15-003 integration guide

This seam is the production entry for FreeHandSandbox software controls. It
does not add a second writer, driver, source arbitrator, contact state machine,
or physics executor.

## Lifecycle

1. Use the existing `VirtualHandHost` and `HandInputRouter` on the production
   hands prefab.
2. Request one capability for each stable software producer:

   ```csharp
   host.TryAuthorizeSoftwareInput(
       AuthorizedHandInputSource.Manual,
       "free-hand-sandbox.keyboard-v1",
       out AuthorizedHandInputGrant grant,
       out AuthorizedHandInputDecision authorization);
   ```

   Only `Manual` and `Replay` are permitted. A DEVICE producer must continue
   through `SetTrackedSource(source, trustedDevice: true)`. Inference and
   assistance remain on the existing intent/composer lane.

3. Submit one immutable logical sample per hand. The caller owns the source
   identity and supplies a positive epoch/revision and a finite monotone
   `timestampS`. Authorization, submission, loss and revocation are Unity
   main-thread calls:

   ```csharp
   var frame = new AuthorizedHandInputFrame(
       SeatedHandSide.Left,
       AuthorizedHandInputSource.Manual,
       "free-hand-sandbox.keyboard-v1",
       epoch: 4,
       revision: 18,
       timestampS: 12.375,
       controls20: leftControls,
       hasWrist: true,
       wristPositionM: leftWristInTrackingOrigin,
       wristRotationXyzw: leftWristInTrackingOriginRotation);

   if (!host.TrySubmitAuthorizedInput(grant, frame, out var decision))
       Debug.LogWarning($"Ingress refused: {decision.Refusal}: {decision.Detail}");
   ```

4. Do not call `HandRigDriver.SetControls`, alter bones, or assign a wrist
   Transform. The next normal `HandInputRouter` tick composes the accepted
   target and calls the already claimed `ApplyRoutedControls` writer at most
   once per hand/update tick. The existing `ControllerHandPair` consumes the
   routed wrist through its established wrist path.
   Production adapters cannot supply an arbitrary route tick: measured Unity
   time is owned inside the runtime assembly. `RouteInputForTesting` is
   internal and visible only to the two declared test assemblies.
5. Call `EndAuthorizedInput(grant, side)` for temporary loss. Recovery for that
   side requires a strictly newer epoch. Call `RevokeAuthorizedInput(grant)`
   when the producer is destroyed; the grant can never be reused.

## Input contract

- `controls20`: exactly 20 finite normalized control values in `[0,1]`.
- wrist position: finite metres in the existing tracking-origin coordinate
  context consumed by `ControllerHandPair` / `FirstPersonWrist`.
- wrist rotation: finite, non-zero XYZW quaternion. It is normalized as a
  whole quaternion; `q` and `-q` remain equivalent.
- epoch and revision: positive integers. Revision strictly increases within an
  epoch. Loss, same-lane source-id switch, or recovery requires a newer epoch.
  MANUAL and REPLAY hold independent epoch domains.
- time: finite, non-negative seconds and strictly monotone per hand and
  provenance lane. A REPLAY timestamp cannot advance or replace MANUAL.
- left and right hold separate composers, counters, targets, wrist poses, and
  temporal histories.

## Authority and priority

Existing accepted tracked input retains first priority. If a qualified tracked
frame arrives, the software lanes are cleared and must recover with new epochs.
The composer uses explicit fixed priority: qualified DEVICE 1000, MANUAL 800,
REPLAY 700, the existing assistance-arbitrated intent candidate 600, and pure
INFERENCE 500. Thus REPLAY cannot replace MANUAL by claiming a larger epoch;
after MANUAL loss, the still-live REPLAY lane can take over with its own
unchanged epoch.

The snapshot always carries six separate audit lanes: MANUAL, REPLAY, DEVICE,
INFERENCE, ASSISTANCE and FINAL_OUTPUT. Signed assistance contribution remains
diagnostic and is never misrepresented as an absolute `[0,1]` command; only
the existing `HandSynergyDecodeResult.FinalOutput` is a drivable lower-priority
candidate. Each lane exposes its own fixed authority, accepted/rejected counters
and pending/routed `(epoch, revision)` identity.

`TryGetAuthorizedInputSnapshot` is safe for UI/diagnostics and returns defensive
copies. Pending and routed `(epoch, revision)` are distinct, so admission never
exposes an old composed pose or wrist under a new identity. `ProductionWrites`
counts logical output publications, including wrist-only publications;
actual finger-writer calls remain available from `HandInputRouter.ControlWrites`,
while wrist lineage is the routed wrist source/epoch/revision plus the
`FINAL_OUTPUT` lane revision.

## Contact and physics boundary

This API never makes a software pose measured. `TryGetContactFrame` still
depends on the existing accepted `XRHandsPoseProvider` identity and Host
contact authorization. Manual/replay finger or wrist frames therefore cannot
forge DEVICE contact, ownership, a grasp edge, or a physical constraint.

The downstream FreeHandSandbox UI should consume the decision/snapshot APIs
and the existing contact/ownership/executor diagnostics. It must not infer
contact eligibility from `ActiveProviderLeft/Right`.

## Targeted verification

`Assets/VirtualHand/Tests/Editor/AuthorizedManualIngressTests.cs` covers actual
Elena left/right prefabs, all 20 channels, multi-lane arbitration, pending/
routed identity, wrist-only lineage, boundary refusals, capability binding and
disable/recovery. `AuthorizedManualIngressPlayModeTests.cs` adds real-frame
single-writer checks, bound Elena bone changes, bilateral non-crosstalk,
mirror-display isolation and trusted DEVICE preemption/contact loss/recovery.

No XML receipt is committed by this development-only change. A reviewer should
run the focused Unity test after the scoped diff is complete and place the real
runner output beside the evidence README.
