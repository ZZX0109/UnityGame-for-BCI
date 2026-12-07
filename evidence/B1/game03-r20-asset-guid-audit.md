# B1 audit: Game03 Repair and R20 asset/GUID comparison

Audit date: 2026-12-07 (Asia/Shanghai)

## Compared revisions

- Game03 full-body reference: `Game03-Repair@50a69610f9e31c1f588e11db49360a1c883a38ef`.
- Production reference: `Game04-VirtualHand@a0fb6473cadd44de2255b57c502783893540dea2` (`codex/virtual-hand-r20-demo-integration`).
- Dirty Game03 integration checkout: `Game03-Integration@b8fbd433c06519ba95c3847d489f25c5e634d4ac`; read only.

`Game03-Integration` is an ancestor of the pinned Game03-Repair commit by 27 commits (0 commits unique to Integration, 27 unique to Repair). R20 and Game03-Repair are separate histories at these pins (88 commits unique to R20, 70 unique to Game03-Repair); they must be reconciled deliberately. No files in the dirty Integration checkout were changed.

## Findings

All inspected paired Unity `.meta` files retained the same GUID and importer metadata. Selected paired assets:

| Asset/source | GUID mapping | Content at Game03 Repair vs R20 |
|---|---|---|
| `FullBodyPoseController.cs` | Same GUID `b2c3d4e5f6a74890b1c2d3e4f5a6b708` | Different; Repair adds tracked-wrist continuity and pose support |
| `SeatedArmSolver.cs` | Same GUID `902c64e6058cc9446ab581d98ffe310d` | Byte-identical |
| `AvatarBodyCalibration.cs` | Same GUID `20ba16e1f8f9e0749951b2f60863f28f` | Byte-identical |
| `FirstPersonWrist.cs` | Same GUID `976520410488d8f4c9554400c8862d32` | Different; method/API and software-lane visibility behavior differ |
| `ElenaWristAligner.cs` | Same GUID `f3d1fef9062507f44a646d1923d1bb8f` | Byte-identical |
| `HandJointRetargeter.cs` | Same GUID `bb12176604b981343922f93a05647aa9` | Different numeric joint contract; see risk below |
| `ElenaNativeRigProfile.cs` | Same GUID `400f8c8a0ec78c742aae78a0d78820c6` | Byte-identical |
| `FirstPersonFullBody.prefab` | Same GUID `a48935113e7af7840b0d62fac438835e` | Different serialized content, hierarchy, generated model references, renderer assignments, bounds, and gait parameters; both contain the same set of six MonoBehaviour script GUIDs |
| `neutral_adult_avatar.fbx` | Same GUID `bc0657080d058d74da38d7d00f7cb258` | Byte-identical, including FBX bytes and importer `.meta` |
| `ElenaHand_R.glb` | Same GUID `d408a0916afd87c4ab831e603864d54e` | Byte-identical, including GLB bytes and importer `.meta` |
| Elena left/right hand prefabs | Same paired GUIDs | Byte-identical |
| `ElenaFF/FirstPersonHands.prefab` | Same GUID `aa867d323980c1349a248d1d48339d3f` | Different; Game03 Repair has 9 MonoBehaviour components, R20 has 10 and adds `XRHandsPoseProvider` (`3fd4acdc56b0fa04281dc81805948194`) |

`StreetTrackedHands.cs` exists in Game03-Repair but is absent from the pinned R20 tree. It is a Game03 integration addition, not a matched source file in R20.

## Exact Git blob SHA-256

The hashes below are taken from the pinned Git commits, so checkout line-ending conversion does not affect them.

| File | Game03 Repair `50a6961` | R20 `a0fb647` |
|---|---|---|
| `FullBodyPoseController.cs` | `CDDB0F88C431C2DB18BD21A7B36D67004355B6B166BC33A34F32D2AE04552611` | `ED7735888CC2BE097C3531A45E923ECEA6B8E0526F4481FAFEA4A047C90DF565` |
| `SeatedArmSolver.cs` | `814C17423CA247FE29B5ABF1A1CE1AD12FC45578A2E2A260EFD9DB9D7A66F20E` | same |
| `AvatarBodyCalibration.cs` | `D110607729598D90A8C48B4829CFD92F71D1CDB2935B8896B41F7CE06BC6EA26` | same |
| `FirstPersonWrist.cs` | `0B22D9857E7D2FC20F87A5E1E8A1A37A8B56248C328163D88CC6A6D9C551BF4E` | `C8411B2A59E7DB0FE9A247633B6AD529F07D4110E6C891E135F26AA80184290A` |
| `ElenaWristAligner.cs` | `09B68B0001CBD82B3603B6BEA6A19E69ED3CA2C19F471CF433CB546919CD8E33` | same |
| `HandJointRetargeter.cs` | `C57EB09E9C0B6962D1F2B6797392F18FC0EBD97ABEF8A9B5A533B5F308C379B9` | `A832864CF76C84B10BB8E09984330BB65D2E7C4477A5BCEC9918054AB94236FB` |
| `ElenaNativeRigProfile.cs` | `37D962C2DDD9F6EC09CC7CBF7E597953397A4CB1C3F49E38C601783C45F3EE83` | same |
| Game03 / R20 `FirstPersonFullBody.prefab` | `C891D5049174726D9404972FAEC8E3F7FA11DE485AC72BE5C3C196ACF51507DC` | `F57A0977AEB57151AFD55E6CFD3445302561DD1E853CFF5253B0798B7F0C91CC` |
| `neutral_adult_avatar.fbx` | `96F985BC1E4597F4437802A3629A4FEEA9511B2035A23AD29E4576743BAB870A` | same |
| `ElenaHand_R.glb` | `3EB51D0B612FB4B5F3B63C9E32AC145BE191ABCFD38CA7D3C5CF4FE0A7EE2D58` | same |
| Elena left-hand prefab | `5FC52C133B72EC7695EF59C9D4166F39D152A9CF84B0A6615EB94AAA172351E6` | same |
| Elena right-hand prefab | `7F68D05E21CC7328574F220DE51426C69F6E9BE1340DA19D6758CCEAF36F7DBB` | same |
| `ElenaFF/FirstPersonHands.prefab` | `52A339AD6D84186FDE728AB7D48C05848110716C4375BA7A10E444C9AE3A9905` | `102241BDF56BB22C274E693AFFF45B7DDF3915730F4A8BA4B02D9FF7811DC349` |

### Material code differences

- `FullBodyPoseController.cs`: Repair adds `ApplyTrackedWrist`, tracked-elbow history and `DesktopHandsVisible`; do not replace it with the shorter R20 copy.
- `FirstPersonWrist.cs`: Repair exposes `ApplyMirroredWristPose`; R20 instead has `ApplyCalibratedWristPose` and `ShowVisualsForSoftwareLane`. Call sites need an explicit API migration check.
- `HandJointRetargeter.cs`: Repair has `Palm=1`, `Wrist=2`, `EndMarker=26`; R20 mirrors XR Hands with `Wrist=1`, `Palm=2`, `EndMarker=27`. This is a data-contract divergence that needs versioned conversion tests before cross-branch retargeting.
- `ElenaFF/FirstPersonHands.prefab`: both branches retain the same prefab GUID, but R20 adds an `XRHandsPoseProvider` component and one script reference. The current Game03 scene instead uses `StreetTrackedHands` for OpenXR wrist/hand samples and the upper-limb provider for routed finger controls. Preserve this adapter boundary; the shared GUID alone does not make the prefab input paths equivalent.
- The two full-body prefabs retain the same six component script GUIDs, but their YAML contains 21 external GUID references apiece, with only 9 shared. The 12 branch-specific references on each side map to their own `Human_*` generated body/head assets and materials. The serialized renderer mesh/material assignments and mesh bounds differ, so the matching prefab GUID does not imply the same visual rig configuration.
- The Game03 Repair prefab has 12 local Transform nodes and adds `FirstPersonFullBody/BodyRoot/EyeCenter` at local position approximately `(-0.00000000283, 1.5911671, 0.12692468)`; R20 has 11. Shared transform hierarchy paths have matching local positions.
- Static skeleton bindings match across both prefabs: `bodySpace`, left/right upper-arm, elbow, and wrist references resolve to the same source fileIDs under the shared `neutral_adult_avatar.fbx` GUID. Each of the 8 SkinnedMeshRenderers has the same root-bone reference and the same 53 bone fileIDs in the same order; all referenced bones resolve to that same FBX GUID. This verifies serialized reference parity, not runtime scene loading or avatar motion.
- Serialized `FullBodyPoseController` gait parameters differ: Game03 Repair uses `thighAmplitudeDegrees=15` and `kneeAmplitudeDegrees=30`; R20 uses `25` and `45`. Other serialized renderer lists differ as well.

## Runtime wiring check on the active Game03 worktree

The runtime test below ran against the active isolated worktree, whose clean base is `7e5dbfd35a53f3d6d1bf0df049683b2277a73c00`. This commit is 32 commits after the pinned Game03 Repair commit; the working tree also contains the listed R75–R83 runtime-metrics changes. It is therefore a follow-up integration check, not a PlayMode run of the exact `50a6961` tree.

- `Assets/StreetCrossing/Scenes/StreetCrossingScene.unity` serializes `StreetCrossingFullBodyBinding` (`enableUpperLimbRuntime=1`) and references `FirstPersonHands` by GUID `aa867d323980c1349a248d1d48339d3f`.
- Unity PlayMode test `UpperLimbR69RuntimeBindingPlayModeTests.ShippingSceneUsesOneExistingHostRouterAndDrivesBothBodyArms`: **Passed 1/1**, 6.551 seconds, Unity `2022.3.62f3c1`, Direct3D11. It verifies one `VirtualHandHost`, one router, a ready bilateral controller, actual left/right body-arm transform motion, no opposite-arm drift in the tested motions, preserved bone lengths, wrist/hand residuals, and the single existing visible hand layer. Inputs are software simulated; no live XR device or patient data was used.
- Measured values from `evidence/R69/runtime-binding.json`: left/right wrist travel `0.23623/0.21096 m`; opposite-side wrist drift `0/0 m`; upper-arm/forearm length errors under `0.00000030 m`; wrist-to-hand residual `0 m` on both sides. These are test-frame measurements, not clinical performance claims.
- The diagnostic composition screenshots show the full-body pose and overlay hands. The test's separate player-camera capture shows the street view without visible arms at the captured overhead pose, so first-person camera visibility still needs a targeted visual check. Submitted Unity XML results normalize the local worktree path to `WORKTREE`; test counts and outcomes are unchanged. Raw Unity `.log` files are excluded from the GitHub evidence.
- The separate `StreetTrackedHandsOpticalCallbackPlayModeTests.OpticalCallbackKeepsSidePlacementAndOpenFistPosesOnThePrefab` test also passed 1/1 (0.106 seconds) with a synthetic `XRHandSubsystem` on the Game03 body prefab. It covers left/right optical callback placement, open/fist poses, one-side loss, and recovery. It does not install the bilateral upper-limb controller in the same test, and it does not use a live headset.

Test result SHA-256: `92BB74B0796068AD892F5544DD97B61EAA811FE9097B79D31862DF769545B42C` (`evidence/B1/scene-runtime/upper-limb-scene-playmode-retry.xml`). Optical callback test result SHA-256: `04F2CF51B4F013F61C079FFFCFF69C844D8EA4BD5E5008EF9AB28238002EC75E` (`evidence/B1/scene-runtime/openxr-callback-playmode.xml`). Runtime JSON SHA-256: `AFFCFEDF7CB79CE0667E91F592D48BE96653E14C202B856DFE76BE891F98000E`.

The JSON's `baselineCommit` field is hard-coded to `6a0d1507e856923a34f040dc2c90af51588265b0`; it is not the checkout used by this rerun. The actual run used base `7e5dbfd35a53f3d6d1bf0df049683b2277a73c00` plus the worktree changes recorded in R75–R83. SHA-256 for key run inputs:

| Run input | SHA-256 |
|---|---|
| `StreetCrossingScene.unity` | `11F221423A44EF162B00E6C4D8B309A55E6AAC92CB5AC27680B7A7C73CECDAF4` |
| `StreetCrossingFullBodyBinding.cs` | `3D13443C4C5ECE8242F2F26B3D11C16875368E166FAED1B02A9B2A12C960F23D` |
| `UpperLimbR69RuntimeBindingPlayModeTests.cs` | `A028CFE6335058366409BF9C788D5609ADDF3E447A91F425A35001426F38B768` |
| Active Game03 `FirstPersonHands.prefab` | `52A339AD6D84186FDE728AB7D48C05848110716C4375BA7A10E444C9AE3A9905` |
| `streetcrossing-player-camera-hands.png` | `6B9439C3B746CA7E039319BFDB494EB86B0467A2F91DFFC1239AA66AF72AFE14` |

At pinned R20, the enabled build scenes are `NeuralifeDemoHub` and `PhysicalGraspLab`; the hub loads the existing hand lab additively and reuses its hand host/router/executor. Neither enabled scene directly references the R20 full-body prefab GUID. R20 therefore supplies the production hand chain and body prefab assets, while the active Game03 worktree supplies the tested shoulder/elbow/wrist body binding. A shared runtime still needs a deliberate adapter and ownership contract across those branches.

## Status and remaining B1 evidence

The static Game03/Game04 AssetDatabase comparison is now completed for the current snapshots; see `asset-rig-guid-audit/assetdatabase-comparison.md`. The combined synthetic OpenXR callback → installed bilateral controller → existing hand router test has also been rerun on current Game03 commit `de237f8` with **1/1 passed**; see `scene-runtime/R86/`. The same-GUID full-body prefabs still differ in serialized content, and R20's enabled scenes do not yet wire a full-body controller. B1 remains open: check the shipping first-person player-camera view and verify the selected Game04 production scene against the shared runtime. Static/reference parity and software simulation do not establish live device, patient, or anatomical equivalence.

No code was copied between Game03 and R20. The dirty `Game03-Integration` checkout remains untouched.
