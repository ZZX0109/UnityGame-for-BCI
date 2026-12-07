# B1 synthetic OpenXR callback to routed hands

## Result

Unity 2022.3.62f3c1 PlayMode run passed: **1 test, 1 passed, 0 failed**. The test executes the OpenXR hand callback path with a synthetic `XRHandSubsystem`, then checks the existing bilateral upper-limb controller and `FirstPersonHands` host/router/provider against the saved Game03 body and hand prefabs.

This is software integration evidence. It does not verify a physical headset, live optical tracking, a patient, or clinical performance.

## Verified behavior

- The non-identity tracking origin drives left and right wrist targets independently through `StreetTrackedHands` into the shared `BilateralUpperLimbController` and saved body bones.
- Final body wrist residuals from the injected targets were 0.006745 m left and 0.006869 m right. Each stayed below the test's 0.012 m tolerance.
- The opposite wrist stayed within the 0.003 m independence tolerance during each one-sided target change.
- The existing hand host, router, and upper-limb provider remained singular (one of each); the router selected the shared provider on both sides.
- Routed wrist-to-body wrist residuals were 0 m on both sides in this run (test tolerance: 0.001 m).
- OpenXR finger samples produced fist curls of 1.0, then returned to open curls of 0.0 after recovery.
- The controller reported `SensorMeasured` provenance for `Neuralife.StreetTrackedHands.OpenXR` on each side.
- While left input was lost, the left side entered `NaturalRest`, right optical input continued, and fresh left input reclaimed control.
- The two embedded body hand renderers were hidden while the existing routed first-person hand renderers were active, matching the production visibility policy.

## Evidence files

| Artifact | SHA-256 |
| --- | --- |
| `StreetTrackedHandsOpticalCallbackPlayModeTests.cs` | `9CF97A9AD811992560A07356CB53114939E486936BB4ADA9EB752C9E878E1E6E` |
| `openxr-bilateral-e2e-playmode.xml` | `89E8DE027F18D21EE40C351F0FF6E17EB6AE9FA9E0654340DF66399BFB5FAFAE` |
| `openxr-bilateral-e2e.json` | `50505F01C4B88AD7625E65DA9F4EEF42461FA5436E8B4F08A51106C89A633523` |
| `openxr-bilateral-e2e.png` | `21EB2E228591E6D2EA4CF37DEAD79879E07371975B053C0C43CEE4AB015666E6` |

The evidence was generated on base commit `1f42e6dbbfd68eafffaa87a59e498e517ece7561`. Raw Unity editor logs remain local because they contain machine-specific paths and identifiers.

## Current-branch revalidation (R86)

The same end-to-end PlayMode test was rerun at Game03 commit `de237f8e967e2a8210c6327f3b289756ac465244` with Unity `2022.3.62f3c1` and Direct3D11. Result: **1/1 passed**. The earlier result and screenshot above are preserved; the revalidation artifacts are under [`R86`](R86/).

- A synthetic `XRHandSubsystem` callback drove each wrist through the existing `StreetTrackedHands` adapter, bilateral upper-limb controller, and the single existing `VirtualHandHost` / `HandInputRouter` / upper-limb provider.
- Each side selected the shared provider. Wrist position residuals were **6.745 mm left** and **6.869 mm right**, within the test's **12 mm** limit; one-sided changes kept opposite-side drift within **3 mm**.
- Routed wrist residuals were **0 mm** on both sides. Fist curl reached **1.0** and reopened to **0.0**; left-side loss entered natural rest while right tracking continued, then fresh left samples recovered.
- The saved Game03 body and hand prefabs rendered in the screenshot. This is a software callback simulation, not live headset or patient evidence. The capture is a composition view, not a check of the shipping first-person player camera.

See `R86/playmode-tests.xml`, `R86/openxr-bilateral-e2e.json`, `R86/openxr-bilateral-e2e.png`, and `R86/SHA256SUMS.txt`. The raw Unity log is excluded from the evidence commit.
