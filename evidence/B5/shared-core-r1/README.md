# B5 OpenXR hand-routing validation on shared-core revision

Tested source revision: `17ebfed52a6cfdb2b7d78ee8607b2561108d9aed` (`codex/upper-limb-shared-core-r1-20261208`). Unity 2022.3.62f3c1, Direct3D11.

## Results

- `StreetTrackedHandsOpticalCallbackPlayModeTests`: passed 5/5. The test drives the saved full-body and Elena hand prefabs through the existing `StreetTrackedHands` callback, `BilateralUpperLimbController`, single `HandInputRouter`, and single `UpperLimbHandPoseProvider`.
- The test fixture reports one host, one router and one provider. Both sides selected the optical callback route; embedded body hands were hidden (2 renderers). Routed wrist residuals were 0 m. Callback-to-runtime wrist residuals were 6.74 mm left and 6.87 mm right.
- Open/fist and one-sided loss/recovery checks passed: both tracked fist curls reached 1; after recovery, both open curls returned to 0; right tracking continued during left loss and left tracking reclaimed its route after recovery.
- The XRHandSubsystem and its OpenXR HandTracking callback slot are synthetic software fixtures. This is routing and bone-response evidence, not a physical headset/optical-tracking measurement or patient result.

`openxr-bilateral-e2e.png` shows the saved avatar at the captured pose. `openxr-bilateral-e2e.json` contains the per-side targets, residuals, routing flags and software-fixture provenance.
