# R70 delivery report — reusable bilateral upper-limb runtime installer

## Baseline, authority, and scope

- Isolated worktree: `C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r70-reusable-runtime-20261207`
- Branch: `codex/upper-limb-game03-r70-reusable-runtime`
- Base SHA: `1e22a80d0888860feb28a563b17ef1190d93d2a5`
- Code and final evidence SHA: `b678eb45803572d791558203b8dc2f25ca69747a`
- This report is committed separately after the code/evidence SHA.
- Reference points retained: clean Game03 `50a69610f9e31c1f588e11db49360a1c883a38ef`; UnityGame R20 `a0fb6473cadd44de2255b57c502783893540dea2`; R69 integration `7dd44700cb63c0e55d3edd52bc792930e6674c32`.
- The live Blackboard was v3266 (SHA-256 `aaf5d22b126674c0f0179f255654135f4f0dc1dcc924f8af17e665632f295b78`); scheduler state was `SAFE_STOP`. No official cycle was claimed or activated, no Blackboard file was written, and no `REVIEW_PENDING` submission was made.
- The production checkout was only read: HEAD remained `b8fbd433c06519ba95c3847d489f25c5e634d4ac`, with 32 existing dirty paths.
- `Neuralife.VirtualHand.Runtime.asmdef`, existing controller/provider/pose code, hand prefabs, Host, Router, and scene were fingerprinted before edits. Nineteen protected file fingerprints were rechecked after the implementation with zero mismatches.

## Implementation

Added `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/BilateralUpperLimbRuntimeInstaller.cs` (Unity GUID `f794763630ed46abadf9a5fa038b0ffb`). Its public `TryInstall(bodyRoot, handRigRoot, trackingOrigin, out controller, out error)` API validates the composition before changing references:

- Exactly one existing `FullBodyPoseController`, `VirtualHandHost`, and `HandInputRouter` must be present in their supplied roots.
- The Host may reference only the unique Router in that hand rig. At most one `UpperLimbHandPoseProvider` may exist, and it must be on the existing Host.
- The tracking origin must have finite unit world scale.
- Existing bilateral controllers are reused only when unique and already compatible with the requested body, Host, body-space, and tracking-origin references. Otherwise the installer refuses the ambiguous rig.
- If no bilateral controller exists, it adds one to the body root. It never creates a Host, Router, hand rig, or skeleton writer. The controller continues to own registration/release of its existing provider through the public Router route.

`StreetCrossingFullBodyBinding.EnsureUpperLimbRuntime()` now calls this shared Runtime API, then applies Game03-specific source identity and optional torso-proxy policy. The existing `FirstPersonHands` prefab and single Host/Router remain the hand input source. The runtime assembly definition and saved scene were not changed.

Added the targeted scene test `Assets/StreetCrossing/Tests/PlayMode/UpperLimbR70ReusableRuntimeBindingPlayModeTests.cs` (Unity GUID `defdb6fb288c4858a261260d6e9c2225`). It validates a first install via the actual StreetCrossing scene binding, idempotent reuse, refusal of an incomplete hand rig without duplicate components, independent arm movement, provider selection on both sides, wrist-hand seams, and the actual player camera view.

## Runtime call chain

`StreetCrossingScene` → existing `StreetCrossingFullBodyBinding` instantiates its body/hand assets → `BilateralUpperLimbRuntimeInstaller.TryInstall` binds the unique body pose controller, Host, Router, and coordinate frames → `BilateralUpperLimbController` writes arm targets through `FullBodyPoseController` and publishes hand controls through its single `UpperLimbHandPoseProvider` → the existing `HandInputRouter` selects the provider independently per side.

## Targeted verification

Unity `2022.3.62f3c1`, PlayMode, software-simulated API input. Only this targeted test was run:

`StreetCrossing.Tests.PlayMode.UpperLimbR70ReusableRuntimeBindingPlayModeTests.ExistingSceneRigInstallsIdempotentlyAndRejectsInvalidHandRig`

Final XML: `evidence/R70/reusable-runtime-playmode-final.xml` — Passed, 1 total, 1 passed, 0 failed, 0 skipped (4.872 s).

Final metrics: `evidence/R70/reusable-runtime-final.json`.

- One controller, one Host, one Router, one provider; the controller reports ready.
- Repeated installation returned the same controller instance.
- An empty hand rig was refused before adding/replacing any component.
- Left wrist moved 0.192195 m; opposite right wrist drift was 0 m.
- Both per-side routes selected the same provider instance; four overlay renderers were enabled.
- Left and right wrist-to-hand residuals were both 0 m.
- Position tolerance was 0.001 m, referenced to the accepted R58 software integration tolerance. It is not a clinical threshold.

Actual player camera evidence: `evidence/R70/visuals/reusable-runtime-player-camera-routed-hands.png`. The image shows both existing virtual hands over the StreetCrossing scene.

## Failure history and evidence handling

A fresh worktree could not fetch the project's already-locked PICO OpenXR Git package while GitHub was unavailable. I reused its exact cached commit (`3aa3e62bff41df618529eeb60ff02c29a515dafe`) from R69 in the ignored Unity `Library/PackageCache`; package manifests and lock files were unchanged. An initial `-quit` invocation exited before tests and produced no XML. The first successful test omitted finger controls, so its screenshot had no hands; the final test publishes both controls and asserts both Router selections and wrist-hand seams. A test-only `FirstPersonWrist.position` compile error was corrected to `.transform.position`; the final targeted test then passed.

The first no-hands screenshot, earlier passing XML/metrics, and Unity diagnostic logs remain local and untracked in the isolated R70 worktree. They are not acceptance evidence. The final committed evidence is the manifest, attempt history, final XML, final metrics, and routed-hands screenshot above.

## Release decision and remaining work

R70 provides a public, game-agnostic composition API in the shared upper-limb runtime and proves its use through Game03 without duplicating hand input infrastructure. It advances A5 but does not complete A5/A6 or the full research matrix. Sensor adapters, runtime loss/recovery with live sources, complete posture/workspace/continuity verification, task/ADL/VR scene integration, and real hardware or human validation remain outside this increment.

**Decision: verified reusable runtime increment; not ready for unified production release or merge.** The upper-limb goal remains active. No formal paused cycle was started.
