# B7 Shared Upper-Limb Runtime Validation

## Code and environment

- Branch: codex/upper-limb-shared-core-r1-20261208
- Tested code commit: 37023949e21c21fe203f5584c25c21b2d11a41a0
- Unity: 2022.3.62f3c1, Direct3D11
- Shared package version: 0.2.0
- UpperLimbRuntime.cs SHA-256: a9c2b0e0adde6099769a201d0de7387bbe3726dc030d258a6b6fa6027ae625d1
- BilateralUpperLimbController.cs SHA-256: ac0d6ed757ff5d71aa46fe162ec8c63d00be3d9eb52d4e6c5c31b6a448b6430c
- PlayMode evidence harness SHA-256: a2fe49e326bb15e38ee06204cccc7ec6eb1de5ba57af9804b3531d1acf055864

The shared package owns input-frame validation and per-side stream lifecycle. The existing BilateralUpperLimbController remains the sole project adapter that admits targets and writes the authored rig.

## Verification

- EditMode: Passed, 7/7; failures 0.
- PlayMode on saved Game03 body and Elena hand Prefabs: Passed, 5/5; failures 0.
- The PlayMode fixture moved the left wrist 0.162922233343124 m. The opposite wrist drift was 0 m; upper-arm and forearm length errors were 2.98023223876953E-08 m and 2.98023223876953E-08 m; degree-to-radian conversion residual was 1.11758708953857E-08.
- The run used a software-generated frame. The evidence JSON sets simulatedSoftwareOnly=true. Its SensorMeasured and device_measured fields describe the synthetic fixture input and are not real tracking-device or patient data.
- The test JSON retains the source's hard-coded baselineCommit value a0bd69fd40bf8a6930a974717d0377c1678ff527. That field is a legacy constant; the tested code revision is the commit listed above.
- The runtime capture renders the saved Prefab and the frame-driven pose. It also exposes a wrist/palm visual discontinuity at the overlay cuff; that continuity item remains open for later B5/B6 acceptance.

## Artifacts

- EditMode XML: input-frame-runtime-editmode.xml
- PlayMode XML: input-frame-integration-playmode.xml
- Runtime metrics: input-frame-runtime-evidence.json
- Recorded synthetic trace: input-frame-trace.ndjson
- Runtime image: visuals/input-frame-left-arm-runtime.png

![Saved-prefab runtime capture](visuals/input-frame-left-arm-runtime.png)

## SHA-256

- evidence\B7\shared-core-r1\input-frame-runtime-editmode.xml — 5e292106e52d7988f112f0306fff0049787bd4783fa0e377064a0bcbc472ae05
- evidence\B7\shared-core-r1\input-frame-runtime-editmode-unity.log — d4e6c0c76b79a90c71e76bcf6f3b41014de6ac66aedbb0e8b22da8c9c846cc9f
- evidence\B7\shared-core-r1\input-frame-integration-playmode.xml — b67f6e0d3a8dcdb3b8a33f575613905aeacdd6a04d30ea386a79f929945b356c
- evidence\B7\shared-core-r1\input-frame-integration-playmode-unity.log — f521371b30588868cc0d5e2664955b9037225767defb1d33a765dfd768c191e6
- evidence\B7\shared-core-r1\input-frame-runtime-evidence.json — c4be8893943fa40f48f220e28715cfba607b81be3a297862da142899725f06ef
- evidence\B7\shared-core-r1\input-frame-trace.ndjson — 427c96bf1c3a431f3f9534485f7149895ede48059ab3025106c5453a1b85f789
- evidence\B7\shared-core-r1\visuals\input-frame-left-arm-runtime.png — 408956ecdb774ab4d4b99f4f9484e4e06e74b879937970defc9c2ced24151d6d
