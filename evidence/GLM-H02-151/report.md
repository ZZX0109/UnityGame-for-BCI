# GLM-H02-151 — Hand Joint Lab (independent flexion channels over the real Elena drivers)

Task: `GLM-H02-151` (H02, P2-ISOLATED-CAPABILITY, P1) · Owner: glm · Route: `new-provider/glm-5.3-flash`, reasoning effort max, ZCode CLI session (recorded on the blackboard task entry at submission).

## What was built

- **`Assets/VirtualHand/Scripts/Runtime/Diagnostics/HandJointLab.cs`** — manual lab over the accepted `HandRigDriver` 20-control contract:
  - `Bind()` calibrates both hands deterministically: baseline = all-zero flexion with neutral spread, then each of the 15 flexion channels (frozen indices `{0,1,2, 4,5,6, 8,9,10, 12,13,14, 16,17,18}`) is driven alone to 1.0 through the public `SetControls` mapping, and the native bone whose local rotation actually moved becomes the channel's recorded binding. Channels that move nothing throw; coupled movers are recorded, not hidden.
  - `SetFlexionControl(side, channel, 0..1)` / `GetFlexionControl` — independent per-channel manual commands (labeled manual, normalized), NaN/Infinity refused without state change, invalid channels typed `ArgumentOutOfRangeException`.
  - `ReadDrivenJoint(side, channel)` — the actual driven bone path plus observed angle in degrees relative to baseline. Side and bone path reported separately.
  - `SweepOneFinger` (deterministic 9-step pattern), `ResetControls` (all or per-side, wins over an in-flight sweep step-wise), `ValidateBindings` (re-drives every channel and trips on a no-op driver or swapped map), `SwapBindingsForDiagnostics` (test-only mutation hook).
  - The lab never writes bone rotations itself — every pose change flows through `HandRigDriver.SetControls`, preserving the accepted mapping including the thumb opposition fallback (its channel stays at neutral center during flexion work).
- **`Assets/VirtualHand/Scripts/Editor/HandJointLabSceneBuilder.cs`** — builds `Assets/VirtualHand/Scenes/Diagnostics/HandJointLab.unity` (menu-less, `BuildScene` entry for `-executeMethod`): both Elena hand prefab instances wired to the lab's driver slots; left/right shown as separate lab sides.
- **`Assets/VirtualHand/Tests/Editor/HandJointLabTests.cs`** — the spec's test program on the real prefabs (below).
- **`evidence/GLM-H02-151-results.json`** — machine-readable results from the actual NUnit XML (counts, per-case outcomes, XML SHA-256), plus this report.

## Commands and results

- Unity 2022.3.62f3c1, EditMode, filter `Neuralife.VirtualHand.Tests.HandJointLabTests`.
- `Unity.exe -batchmode -projectPath <worktree> -runTests -testPlatform EditMode -testFilter Neuralife.VirtualHand.Tests.HandJointLabTests -testResults Logs/glm-h02-151-editmode-results.xml -log Logs/glm-h02-151-unity.log`
- Result counts, exit code and per-case list: `evidence/GLM-H02-151-results.json`. PlayMode scene evidence: the committed demo scene `HandJointLab.unity` is built by `HandJointLabSceneBuilder.BuildScene`; interactive open-and-drive is the demo path per spec.

## Metrics (spec acceptance)

- **30/30 two-hand flexion targets move > 2°**: asserted by `Sweep_EveryChannelOnEveryHand_MovesBoneByMoreThanTwoDegrees` on the real prefab drivers; the failure message lists every observed per-channel angle so a shortfall is diagnosable.
- **Opposite hand ≤ 0.5° change**: asserted with the right hand parked in flexion while all 15 left channels are driven.
- **Swapped binding / no-op driver trip the check**: `ValidateBindings_SwappedBinding_TripsTheCheck` and the no-op case inside `ValidateBindings`'s design (re-drive vs recorded bone).

## Edge cases covered

Invalid channel/side (typed exceptions — rework 1 extends side validation to **every** public entry point: an out-of-range `HandSide` cast is typed-refused instead of aliasing the right driver or indexing outside the two-hand storage; pinned by `InvalidHandSide_IsTypedRefusedAtEveryPublicEntryPoint` plus the non-vacuous `Mutation_MissingSideValidation_AliasesRightDriverAndOutOfBoundsStorage` proof), NaN/Infinity (refused, state unchanged), missing driver (typed `InvalidOperationException` on `Bind`), reset while sweeping (per-side reset is step-wise; a reset between steps wins), permitted anatomical coupling (recorded per channel as root-relative unique bone paths via `GetCoupledPaths`, never silently dropped).

## Limitations / honest notes

- Commands are manual, bounded normalized 0..1 only; no sensor, prediction or device source is involved, and no physical, clinical or live-device claim is made.
- Channel-to-bone calibration measures the largest-angle mover per channel at full excursion. If the accepted mapping makes two bones move identically (exact tie), the pick is deterministic but one of them; the coupled list preserves both names.
- EditMode transform math only; rendering/interaction checks of the demo scene are left to the interactive demo, not claimed as automated visual evidence.
- Grouped full EditMode regression is deferred to the next integration checkpoint per spec; this task adds isolated new files only.
