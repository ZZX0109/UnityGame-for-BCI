# R83: measured-angle closure and bilateral crosstalk result

## Run

- Unity: `2022.3.62f3c1`.
- PlayMode result: **Passed 1/1**, exit 0, duration 5.1488 seconds.
- Test: `Neuralife.UpperLimbMetricsLab.Tests.UpperLimbRuntimeMetricsPlayModeTests.RecordsActualGame03BilateralRigMetricsAcrossPosturesAndExportsJson`.
- Capture: 412 samples (206 per side), two posture transitions, four side/boundary samples.
- Software simulation only; no patient or live tracking-device data.

## Additional R83 checks

- Consecutive actual shoulder/elbow/wrist transform changes are bounded by the measured change in applied joint angles and calibrated arm link lengths. The position tolerance is 1 mm for numerical/runtime transform residue; this is not a clinical threshold.
- Single-side input checks both non-target endpoint displacement (5 mm software tolerance) and non-target shoulder/elbow/wrist orientation changes.
- The orientation tolerance is derived from `asin(5 mm / calibrated full-arm reach)`, about 0.58655 degrees for this rig. This expresses the same software endpoint tolerance in angular terms; it is not a clinical ROM value.

## Results

- Maximum actual wrist step: left 0.438 mm, right 0.488 mm; maximum measured step speeds were 0.02653 m/s and 0.02912 m/s.
- Maximum upper-arm/forearm length drift: left 0.91 µm, right 1.00 µm.
- Maximum same-frame wrist residual: left 1.32 µm, right 1.36 µm.
- Both seated/standing transitions passed the actual-transform continuity gate.
- Left-driven input moved the measured right arm by at most about 0.0001 mm and 0 degrees in the tested interval.
- Right-driven input moved the measured left wrist by 1.853 mm; its largest joint orientation change was 0.491 degrees, below the derived 0.58655-degree bound.

The second direction shows small non-target drift rather than mathematical zero. It is within the test's documented software bound; broader posture, target and tracking-loss coverage remains required.

## SHA-256

| File | SHA-256 |
|---|---|
| `Assets/UpperLimbMetricsLab/Runtime/UpperLimbRuntimeMetricsRecorder.cs` | `8F3140AC8A58670B39AB8FD428F23683B1A16BD054F63F07E70D8D7EC53994F6` |
| `Assets/UpperLimbMetricsLab/Tests/PlayMode/UpperLimbRuntimeMetricsPlayModeTests.cs` | `740BCB19EE1314E9A527A2D3CA0422C89535B36980B01E2B993E60DD88FDA73D` |
| `Assets/VirtualHand/Scripts/Runtime/Body/FullBodyPoseController.UpperLimb.cs` | `3E703BE02464F9E18762DB7E59B3754E19C1763642E6D85BA6E02CBEBF414C13` |
| `Assets/VirtualHand/Scripts/Runtime/Body/FullBodyPoseController.cs` | `A248C8EF59F9AEC3227AA9B5FBBA0FA11FDFE21C320C56BA218C627515897537` |
| `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/BilateralUpperLimbController.cs` | `32C47E05E912E5A256996F39D2CDBF816E38A7AE15FBAB7769D1D2C24B34429E` |
| `Assets/StreetCrossing/Integration/StreetTrackedHands.cs` | `472C3691C8E3B9F2B6FB2C80344DCE07BDDEB3DE2F61D60B9C9A29A4E10441ED` |
| `evidence/R83/playmode-tests.xml` | `58EE896B9254F78DDD4D075C5F416669364BD123BEDB50E463CD458764888142` |
| `evidence/R83/runtime-metrics.json` | `279394D73D3E70DCD4033BE073025502253C4E83C54D983FC18F726BD79CA930` |
| `evidence/R83/non-target-motion.json` | `D4C14BA443289D28941DA2AB3190224541702EAEF1DEB0FDDA509C065D3CBD95` |

## Visual artifact

The editor Play mode was opened on `UpperLimbMetricsLab` and showed the saved street scene with both rendered forearms, hands and the runtime task panel. Screenshot: `evidence/R83/runtime-first-person.png` (2548×696), SHA-256 `222D8D7A3B9E4A81178A9DEEE4352C44F6ECF7BAA172E4E4B9E1B9FA286E61DE`. This is a software preview, not optical tracking, a patient recording or clinical evidence. Unity was returned to Edit mode after capture.
