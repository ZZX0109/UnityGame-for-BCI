# R69 delivery report — StreetCrossing upper-limb runtime binding

## Baseline and governance

- Isolated worktree: `C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r69-runtime-binding-20261207`
- R69 base: `6a0d1507e856923a34f040dc2c90af51588265b0` (R68 delivery report commit)
- Authorized clean Game03 baseline: `50a69610f9e31c1f588e11db49360a1c883a38ef`
- UnityGame R20 reference: `a0fb6473cadd44de2255b57c502783893540dea2`
- Code and final evidence commit: `7dd44700cb63c0e55d3edd52bc792930e6674c32`
- This report is committed separately after the code/evidence commit.
- Blackboard v3259 SHA-256: `4b3fa39cf7e0d4d35d66e515fdf7fa397255b2eb75ae75e12e8fe7c1110d5212`; scheduler was `SAFE_STOP`. No formal cycle was started.
- The dirty production worktree was read only: HEAD stayed `b8fbd433c06519ba95c3847d489f25c5e634d4ac`; its 32 dirty paths were preserved.

## Changes

- `Assets/StreetCrossing/Integration/StreetCrossingFullBodyBinding.cs`: scene-authored binding can load the existing `FirstPersonHands` asset, reuse its one `VirtualHandHost` and `HandInputRouter`, attach the existing `BilateralUpperLimbController` to the instantiated body, and connect the current pose controller, tracking origin, and body space. Gesture whole-body pose mapping is disabled while the arm controller owns arm motion. The current visible hand layer follows first-person/external mode; the desktop showcase rebinds to that layer and yields while the shared router owns input.
- `Assets/StreetCrossing/Scenes/StreetCrossingScene.unity`: serializes one binding component and reference to the existing hand prefab. No prefab, skin, bind pose, Host, Router, or production checkout asset was changed.
- `Assets/StreetCrossing/Tests/PlayMode/UpperLimbR69RuntimeBindingPlayModeTests.cs` and `.meta`: loads the shipping scene and checks the existing single Host/Router, bilateral arm movement, independence, segment lengths, wrist-hand seams, visible-hand mode switching, router provider selection, motion-frame provenance, and runtime screenshots.
- Added the baseline/ownership manifest, final test receipt, metrics JSON, attempt history, and three final runtime screenshots under `evidence/R69`.

## Runtime call chain

`StreetCrossingScene` serialized `StreetCrossingFullBodyBinding` → `EnsureWiring()` creates the existing full-body instance and `GameIntegrationAdapter` → `EnsureUpperLimbRuntime()` instantiates the existing `FirstPersonHands` prefab → binds its serialized Host/Router to the existing `BilateralUpperLimbController` on the body → the controller writes bilateral joint poses and publishes hand controls through the existing `UpperLimbHandPoseProvider` → the existing `HandInputRouter` selects each side independently. No parallel Host, Router, shared hand state machine, or finger bone writer was added.

## Targeted verification

Unity `2022.3.62f3c1`, Direct3D11, software-simulated input only. Ran only:

`StreetCrossing.Tests.PlayMode.UpperLimbR69RuntimeBindingPlayModeTests.ShippingSceneUsesOneExistingHostRouterAndDrivesBothBodyArms`

Receipt: `evidence/R69/runtime-binding-playmode.xml` — Passed, 1 total, 1 passed, 0 failed, 0 skipped (6.218 s).

Measured in the actual StreetCrossing runtime scene:

- Existing Host / Router / binding: 1 / 1 / 1; controller ready.
- Left and right wrist displacement during independent arm targets: 0.240899 m / 0.202405 m.
- Opposite-side wrist drift: 0 m in both tests.
- Upper-arm and forearm length errors: left 0 m / 2.83e-7 m; right 1.34e-7 m / 4.47e-8 m.
- Wrist-to-overlay-hand residual: 0 m on both sides.
- Engineering position tolerance: 0.001 m, based on the accepted R58 software integration reference. This is not a clinical threshold.
- First-person mode enabled 4 overlay renderers and 0 embedded hand renderers; external mode restored the embedded body hands. When routed input was accepted, the direct Showcase writer was disabled.

Screenshots: `evidence/R69/visuals/streetcrossing-player-camera-hands.png` is the actual player camera; `streetcrossing-external-body-hands.png` and `streetcrossing-first-person-overlay-hands.png` are runtime diagnostic compositions showing the two render layers.

## Failure cases and corrections

- The first compile used an NUnit attribute unavailable in this project version; removed it, and the final targeted test compiled.
- The first scene load used the wrong prefab serialized object ID and raised `InvalidCastException`; corrected it to the existing prefab root GameObject fileID.
- An early wrist seam sample happened before the input provider was accepted and read 1.0796622 m; moved the sample after provider activation. Both final seam residuals are 0 m.
- An early screenshot had one overlay hand because only the left provider was active; the final test activates and verifies both sides.
- Early camera framing at 55° exposed only fingertips and 100° placed a hand too close; final screenshots use a 75° shoulder flexion target.

Intermediate run logs and screenshots remain untracked in this isolated worktree because the execution policy rejected file-removal operations. They are not included in the code/evidence commit and are not used as acceptance evidence. Final acceptance evidence is the passing XML, metrics JSON, and three screenshots listed above.

## Limits and release decision

This proves software scene binding and bilateral pose routing in Unity. It does not validate real human movement, clinical outcomes, EEG/EMG/IMU, PICO/OpenXR, HID, visual motion capture, or loss/recovery behavior with live hardware. It does not complete the broader posture, workspace, singularity, continuity, and sensor-source test matrix; nor the reusable runtime and ADL/VR task stages A5/A6. The external view screenshot is a diagnostic camera composition, not a shipped spectator camera.

**Decision: R69 is a verified Game03 runtime integration increment, but it is not ready for a unified production release or merge.** The full upper-limb baseline remains active. No formal cycle was started and no `REVIEW_PENDING` gateway submission was made while the Blackboard scheduler was `SAFE_STOP`.
