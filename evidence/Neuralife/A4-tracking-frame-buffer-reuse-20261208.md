# A4 tracked-frame buffer reuse

## Source identity

- Production R20 baseline: `a0fb6473cadd44de2255b57c502783893540dea2`
- A2 remote HEAD at start: `48cbfc1a76da440c8b58ec41e2a9e7c8106bf73c`
- A4 parent before changes: `4dd1fa9320ee5cecee02ffb60301293361c45115`
- A6 remote HEAD at start: `39d722e28f55e9ae4a1c9340ba16af35fc952a7b`

## Change

`TrackedJointSourceSeam.BuildFrameInto` clears and reuses correctly sized `jointPoses`, `jointValidity`, and `declaredTypedPayload` arrays supplied through the frame. The package-free `BuildFrame` API still creates a fresh independent snapshot. `XRHandsPoseProvider.ReadSide` uses the reusable path for its per-side internal frame.

`XRHandsPoseProvider.GetFrame` clones its arrays so callers retaining an earlier frame do not observe later polling mutate it. `PublicJointSample` values are immutable, so the typed array clone preserves those values while isolating the array. The motion trace is the only runtime `GetFrame` caller; it samples only while explicitly recording.

`ITrackedJointSource.TryGetJoints` now asks implementations to reuse a fixed array per hand. The test fake follows that contract with separate left and right buffers.

## Focused coverage added

- `Provider_GetFrameKeepsSnapshotAcrossLaterPolls`
- `BuildFrameInto_ReusesBuffers_WhileBuildFrameReturnsFreshSnapshot`

The latter also checks that a rejected joint ID cannot leave a valid sample from the preceding buffered frame.

## Verification limits

- `git diff --check`: passed.
- Unity compilation, EditMode/PlayMode, build, runtime capture, and profiler: not run because the formal scheduler is `SAFE_STOP`.
- No current-branch XML, GC allocation count, frame-time measurement, or real optical-device input was produced.
- Per-frame immutable `PublicJointSample` object creation and the downstream deep copy remain. This change removes three frame arrays per accepted hand frame after the provider's first buffer setup; it does not claim total zero-allocation input processing.
