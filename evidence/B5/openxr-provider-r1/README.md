# B5 OpenXR hand provider evidence — r1

Tested source commit: `83a7dfffc6ccaa13fac429493e601bd43d94284a`

Branch: `codex/upper-limb-shared-core-r1-20261208`

Unity: `2022.3.62f3c1`; XR Hands package: `1.4.0`.

## Results

- EditMode: `HandSystemModuleTests`, **25 passed, 0 failed**. Covers the official XR Hands Wrist/Palm ordering, remaining joint slots, and rejection of malformed valid poses without mutating the destination.
- PlayMode: `OpenXrWristAndJointsDriveTheSavedRigThroughTheExistingRuntime`, **1 passed, 0 failed**. Loads the saved Game03 full-body prefab and `FirstPersonHands` prefab, routes a left-only 26-joint frame, and verifies that the actual left wrist bone reaches the requested target while the right arm stays independent.
- The PlayMode test streams 90 frames and writes per-frame residuals and source metadata to `runtime-frame-metrics.json`.

Final left wrist residual was `0.000639 m` (0.639 mm); the first-frame transient was `0.017662 m` and fell to `0.000763 m` by frame 2. Maximum opposite-wrist drift was `0 m`. Maximum upper-arm and forearm length drift were `7.45e-8 m` and `5.96e-8 m`. The PlayMode assertions require final wrist residual below 15 mm, opposite-wrist drift below 1 mm, and each segment-length drift below 1 mm.

## Input scope

The test submits a synthetic XR Hands frame through the provider's OpenXR adapter seam. `inputSource` and routed source metadata are `OpenXR.Hands`; the stored provenance is the adapter's `SensorMeasured` classification. `actualHardwareUsed` is `false`. This validates the adapter, routing, and saved-rig response; it does not claim a PICO headset or patient run.

Game03 keeps `StreetTrackedHands` as its existing body-wrist owner. The generic routed-wrist bridge is disabled by the Game03 binding when that adapter is present, preventing two wrist sources from competing. Other hosts retain the generic bridge by default.

## Files

- `editmode-results.xml` — NUnit result XML.
- `playmode-results.xml` — saved-rig PlayMode result XML.
- `runtime-frame-metrics.json` — 90 frame residual and provenance records.
- [Existing first-person body/overlay runtime frame](../../R69/visuals/streetcrossing-first-person-overlay-hands.png) — visual context for the same saved rig; it is not a physical OpenXR device capture.
