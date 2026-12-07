# R82: posture-transition continuity result

## Run

- Project: isolated Game03 upper-limb worktree at candidate base `7e5dbfd35a53f3d6d1bf0df049683b2277a73c00`.
- Unity: `2022.3.62f3c1`.
- PlayMode result: **Passed 1/1**, exit 0, duration 5.3238 seconds.
- Test: `Neuralife.UpperLimbMetricsLab.Tests.UpperLimbRuntimeMetricsPlayModeTests.RecordsActualGame03BilateralRigMetricsAcrossPosturesAndExportsJson`.
- Data: 412 samples, 206 per side, two seated/standing transitions, four left/right transition-boundary samples.
- Environment: saved Game03 body and existing hand route in Unity software simulation; not human motion or clinical evidence.

## Results

- Actual wrist body-space step: left max 0.438 mm, right max 0.488 mm; max observed step speed 0.0262 m/s and 0.0293 m/s respectively.
- Maximum upper-arm/forearm length drift: left 0.97 µm, right 0.76 µm.
- Maximum same-frame wrist residual: left 1.4 µm, right 1.3 µm.
- Maximum wrist/palm bind-relative drift: about 0.6 µm.
- All four posture-boundary post-publish shoulder, elbow and wrist displacements were 0.
- Single-side input position crosstalk was 0 for left-driven/right-measured, and 1.81 mm at the non-target wrist for right-driven/left-measured. The R82 test's software position bound is 5 mm.
- R82 recorded non-target rotation up to 0.483 degrees but did not yet assert an angular crosstalk bound. R83 adds that missing check.

R82 verifies that posture changes no longer create the 0.24–0.39 m single-frame wrist jumps seen in R81. The closure assertion compares measured bone transforms with applied controller joint motion and calibrated link lengths; it is a software kinematic check, not a clinical speed or ROM threshold.

## Code and evidence hashes

These hashes identify the exact uncommitted source state used for this R82 run; later R83 work changes the recorder and test files.

| File | SHA-256 |
|---|---|
| `Assets/VirtualHand/Scripts/Runtime/Body/FullBodyPoseController.UpperLimb.cs` | `3E703BE02464F9E18762DB7E59B3754E19C1763642E6D85BA6E02CBEBF414C13` |
| `Assets/VirtualHand/Scripts/Runtime/Body/FullBodyPoseController.cs` | `A248C8EF59F9AEC3227AA9B5FBBA0FA11FDFE21C320C56BA218C627515897537` |
| `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/BilateralUpperLimbController.cs` | `32C47E05E912E5A256996F39D2CDBF816E38A7AE15FBAB7769D1D2C24B34429E` |
| `Assets/StreetCrossing/Integration/StreetTrackedHands.cs` | `472C3691C8E3B9F2B6FB2C80344DCE07BDDEB3DE2F61D60B9C9A29A4E10441ED` |
| `Assets/UpperLimbMetricsLab/Runtime/UpperLimbRuntimeMetricsRecorder.cs` | `9BCB11FABFB74DD18019260A1C08C3C5223E0F3462D88B270323A489CC294AD1` |
| `Assets/UpperLimbMetricsLab/Tests/PlayMode/UpperLimbRuntimeMetricsPlayModeTests.cs` | `B177728292F2DDBAFB7434DE7296FAEBB20C95365C1BFCC412DEE415F8A642AC` |
| `evidence/R82/playmode-tests-retry.xml` | `8C6B5BF2F51FCCEE63A9D3B4584FF18D287CF9D0DEC4AD6DAC7AFB2C8CF49759` |
| `evidence/R82/runtime-metrics.json` | `C9B475811B0D94CC9FA37977680BA36D1A8A72290A227450C6D7BDDFD2596AB9` |
| `evidence/R82/non-target-motion.json` | `069AAF8551F55E58739317872AECAE603537851657184FFDA0E91A6F3BF2C3C2` |

## Startup attempt history

The first Unity invocation crashed during editor assembly initialization in `UnityEditor.Audio.MixerEffectDefinitions.Refresh` before running tests. Its log is retained as `unity-playmode.log`. The subsequent retry completed the selected test and wrote `playmode-tests-retry.xml`, `runtime-metrics.json`, and `non-target-motion.json`.
