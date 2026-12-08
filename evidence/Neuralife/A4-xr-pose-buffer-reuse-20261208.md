# A4 optical-pose conversion buffer reuse

## Baseline and scope

- Branch: `codex/neuralife-a4-h05-ik-integration-20261208`
- Base HEAD: `a160aaec40e993b5bd760ee5e7be39a35ee82ed0`
- Production baseline: `a0fb6473cadd44de2255b57c502783893540dea2`
- Existing source owner: accepted `GLM-H03-011`; its injectable-source task is complete. This change stays in the isolated A4 branch and does not touch the active H02 worktree or its exact accepted H05/H15 imports.
- Scope: remove short-lived arrays and redundant intermediate samples from the existing `XRHandsPoseProvider` typed-frame filtering and retarget path. Add only an internal pose-override overload to the existing `JointLayoutBridge` copy path so validation and snapshot semantics stay centralized. No new provider, router, or bone writer.

## Change

Each hand's existing `StreamSide` now owns reusable position, rotation, retarget-pose, retarget-validity, and 20-channel buffers. On each accepted typed frame, the provider reuses those buffers instead of allocating `Vector3[26]`, `Quaternion[26]`, `Pose[27]`, `bool[27]`, and `float[20]`.

The filtered path no longer creates a temporary `PublicJointSample[26]` and 26 temporary sample objects before calling the legacy bridge. It builds filtered poses in the reusable ID-indexed pose buffer and calls a new internal bridge overload. The overload shares the existing payload validation, alias refusal, slot clearing, and deep-copy implementation, creating one fresh immutable `PublicJointSample` per legacy slot directly from filtered values. This preserves the snapshot visible through `GetLegacySlots`, slot-zero behavior, and rejection behavior. Direct `SubmitTypedJointPayload` continues through the standard `JointLayoutBridge.ToLegacySlots` path and uses the same reusable retarget buffers.

Invalid joints explicitly reset position to zero and rotation to identity, matching the default values of the former new arrays. Left and right scratch buffers remain separate. `TrackedJointSourceSeam.BuildFrame` still creates a fresh public frame snapshot and is outside this change.

## Verification and limits

- `git diff --check`: passed.
- Static source review: traced direct typed submission and polled frame conversion, verified all reused buffer slots are overwritten, and verified that each exposed legacy snapshot still receives new immutable sample instances.
- Unity compile, EditMode/PlayMode tests, build, runtime scene, and XML: not run or produced while the formal scheduler is `SAFE_STOP`.
- No Profiler capture or measured frame-time result was collected. This documents fewer source-level per-frame allocations, not a measured performance gain.
- No change to `VirtualHandHost`, `HandInputRouter`, `JointCommandComposer`, or `HandRigDriver`; no actual Elena Transform or optical-device run was produced.
