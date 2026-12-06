# Manual Synergy in the Anatomical Hand Lab — verified scene capture

- Exact tested code SHA: `bd6bc06ae82cbc102a5df269f5247c465fede6b8`
- Synergy implementation commit: `8851ca59643f822efb1b9919e40677009854f4c2`
- Production ancestor: `a0fb6473cadd44de2255b57c502783893540dea2`
- Unity: `2022.3.62f3c1`
- Evidence grade: `SOFTWARE_REAL_ELENA_SCENE`
- Scope: the imported Elena hand in a Unity software scene, using MANUAL input. This is not device, patient, or clinical evidence.

## Implementation and call path

Four manually entered coefficients are decoded by the existing rank-4 `HandSynergyBasis` / `HandSynergyDecoder` into an atomic 20-channel draft. Explicit Apply submits through `AnatomicalHandResponseLab`'s existing authorized MANUAL path and the single writer chain `VirtualHandHost → HandInputRouter → HandRigDriver`. Mode selection by itself does not submit a frame. No second bone writer was added.

The evidence capture change is confined to the PlayMode test. It renders the active lab scene camera into a 1280×720 RenderTexture after applying the test pose. Two temporary neutral directional lights and a 38° field of view are used only during image capture, then removed/restored in `finally`. The input frame and scene pose are not synthesized for the screenshot.

Relevant implementation files:
- `Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandResponseLab.cs`
- `Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandResponseLab.Synergy.cs`
- `Assets/VirtualHand/Scripts/Editor/AnatomicalHandResponseLabSceneBuilder.cs`
- `Assets/VirtualHand/Experiments/AnatomicalHandControl/AnatomicalHandLab.unity`
- `Assets/VirtualHand/Tests/AnatomicalHandResponseLabTests.cs`
- `Assets/VirtualHand/Tests/PlayMode/AnatomicalHandResponseLabPlayModeTests.cs`

## Validation

Both runs started from a clean detached worktree at the exact tested SHA above:

- EditMode assembly `Neuralife.VirtualHand.Tests`: 665 passed, 0 failed, 0 skipped.
- Filtered PlayMode assembly `Neuralife.VirtualHand.PlayTests`, test `ManualSynergyCoefficientsReachElenaAndKeepManualProvenance`: 1 passed, 0 failed, 0 skipped.
- The PlayMode test wrote and checked a nonblank scene-camera PNG at 1280×720; captured luma range was 8–255.

Reproduction commands:

```powershell
.\Tools\Run-UnityTests.ps1 -Platform EditMode -Assembly Neuralife.VirtualHand.Tests -Tag anatomical-light-bd6bc06-edit
.\Tools\Run-UnityTests.ps1 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter ManualSynergyCoefficientsReachElenaAndKeepManualProvenance -Tag anatomical-light-bd6bc06-play
```

The exact NUnit XML files are in `test-results/`. An earlier intermediate screenshot implementation using `ScreenCapture.CaptureScreenshotAsTexture()` failed in batch mode because there was no GameView end-of-frame image. The final scene-camera RenderTexture implementation above is the one tested by the passing XML. The unfiltered PlayMode suite was not completed and is not claimed as passing.

The targeted test refuses a 19-value frame, a NaN frame, NaN coefficients, a wrong-rank vector, and coefficients outside the software bound. It confirms refusals do not advance the accepted revision or partially mutate the draft. It also checks left/right isolation, the existing wrist lane, provenance, save/restore, and actual Elena transform response.

## Captured scene measurements

The exact baseline, applied pose, restored pose, six raw side mesh snapshots, and PNG are under `captures/`.

- Applied coefficients: `[1.8, -1.4, 1.3, -1.1]`; basis rank 4, explicitly synthetic; basis SHA256 `947374FE9255F8BABDD26F24FB84663B72EB921D6EF1214B912F9FE8FF2F4EDF`.
- The applied input is labeled `Manual` / `MANUAL_SYNERGY`; both hands retain separate state. The left capture records 41/69 bones with >0.1° change from baseline and a maximum of 58.4736°. The right has 0/69 above that threshold and zero mesh displacement.
- After restoring the saved pose, the left `appliedControls20` maximum element difference from the applied capture is 0.001922 (within the test's 0.002 control tolerance); the right difference is zero. Comparing captured local bone quaternions, left maximum/mean angular difference is 0.161389° / 0.009910°; right is 0.031375° / 0.004189°.
- Captured mesh: 16,330 vertices, 28,994 triangles, 2,990 open boundary edges. Left applied-pose displacement RMS/P95/max: 9.836/19.495/21.443 mm. Relative edge strain P95/max: 0.24677/1.91176; triangle-area strain P95/max: 0.36147/8.81894; boundary-edge strain P95/max: 0.16001/0.68014. Right values are zero.
- The applied synergy capture has `input.hasWrist=false`. The same scene test separately exercises manual wrist set/readback and bilateral isolation within 0.001 m and 0.1°. This run does not demonstrate streamed wrist tracking.

These mesh ratios are diagnostic measurements; no approved skin-quality thresholds are defined. The 2,990 boundary edges mean this mesh is not watertight. The synthetic basis and software control bounds are not validated anatomy, ROM, or clinical limits.

## Existing real-Elena channel audit

`control-audit/` carries the existing K12 response matrix and negative-control outputs generated with the same code at `8851ca59643f822efb1b9919e40677009854f4c2`. The current clean EditMode suite re-exercised those tests at `bd6bc06`; the audit implementation/data schema was unchanged. The audit covers 40 side/channel pairs over 69 imported bones per hand, with neutral and 0/0.5/1 channel levels: all 40 exceeded its 0.1° active threshold, with no non-target-finger local motion over 0.03°. `Coverage.json` records historical measurement baseline `34457cc26c26af2785824053ca2e6cb9390220d4`; that is not the current code SHA.

## Limits and integrity

This verifies manual low-dimensional control of Elena assets inside Unity. It does not establish model inference, real-device tracking, physical contact, grip stability, patient performance, clinical ROM, or an asset repair acceptance threshold. No geometry or prefab repair was performed in this slice.

`SHA256SUMS.txt` is a file-integrity manifest for the copied artifacts only. None of its values are used as an independent anatomical reference or acceptance oracle.

The local .gitattributes disables Git newline conversion for evidence payloads so SHA256SUMS.txt tracks the exact committed bytes.
