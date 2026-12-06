# Manual Synergy in the Anatomical Hand Lab

- Code commit tested: 8851ca59643f822efb1b9919e40677009854f4c2
- Production ancestor: a0fb6473cadd44de2255b57c502783893540dea2
- Unity: 2022.3.62f3c1
- Evidence grade: SOFTWARE_REAL_ELENA_SCENE
- Scope: software scene and MANUAL input only; no device, patient, or clinical claim.

## Call path and changed files

The lab’s Synergy view accepts four manual coefficients, decodes them with the existing HandSynergyDecoder, and drafts one atomic 20-channel frame. That frame enters the existing authorized MANUAL submission path in AnatomicalHandResponseLab.Update, then VirtualHandHost → HandInputRouter → the two existing HandRigDriver instances. No additional transform or bone writer was added.

Changed files:
- Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandResponseLab.cs
- Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandResponseLab.Synergy.cs
- Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandResponseLab.Synergy.cs.meta
- Assets/VirtualHand/Tests/AnatomicalHandResponseLabTests.cs
- Assets/VirtualHand/Tests/PlayMode/AnatomicalHandResponseLabPlayModeTests.cs

## Validation

- EditMode: assembly Neuralife.VirtualHand.Tests, 665 passed, 0 failed, 0 skipped.
- PlayMode: assembly Neuralife.VirtualHand.PlayTests, filtered test ManualSynergyCoefficientsReachElenaAndKeepManualProvenance, 1 passed, 0 failed, 0 skipped.
- Both completed runs used a clean detached worktree at the code commit above.
- Reproduction commands:
  - .\Tools\Run-UnityTests.ps1 -Platform EditMode -Assembly Neuralife.VirtualHand.Tests -Tag manual-synergy-8851ca5-edit
  - .\Tools\Run-UnityTests.ps1 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter ManualSynergyCoefficientsReachElenaAndKeepManualProvenance -Tag manual-synergy-8851ca5-play-target
- An unfiltered PlayMode suite was interrupted after about 4 minutes 43 seconds without a final result. It is not counted as validation. The target-scoped PlayMode XML is the valid scene test result.
- Negative cases in the targeted scene test: 19-value frame, NaN frame, NaN coefficient, wrong-rank coefficients, and coefficient above the software bound. All were refused without an accepted-revision change or partial control-frame mutation.

## Scene observations

The captures include a baseline, applied synergy pose, restored pose, and left/right raw mesh snapshots.

- Applied coefficients: [1.8, -1.4, 1.3, -1.1].
- Source and mode: Manual / MANUAL_SYNERGY; 20 controls admitted. The applied wrist transform readback stayed within 0.001 m and 0.1 degrees; the Host input hasWrist flag was false in this scene.
- Basis: rank 4, explicitly synthetic; basis SHA256 947374FE9255F8BABDD26F24FB84663B72EB921D6EF1214B912F9FE8FF2F4EDF.
- Left: 41 of 69 recorded bones changed by more than 0.1 degrees; maximum absolute change was 58.4717 degrees.
- Right: 0 of 69 bones changed by more than 0.1 degrees; its controls matched baseline.
- Restore: the left 20-control vector matched the applied vector exactly. Maximum observed left bone-angle difference between the two captures was 0.163330 degrees (mean 0.010249 degrees); right remained unchanged.
- Both captured meshes reported valid metrics, 16,330 vertices and 28,994 triangles. Each reports 2,990 open boundary edges; this is not a watertight-mesh or contact validation.
- Applied-pose mesh comparison against the recorded baseline (Unity's captured root-relative vertices): Left displacement RMS/P95/max was 9.836/19.494/21.443 mm; relative edge strain P95/max was 0.24677/1.91176; relative triangle-area strain P95/max was 0.36146/8.81892; boundary-edge strain P95/max was 0.16000/0.68010. Right displacement and strain were all zero.
- These ratios are |posed edge length - baseline edge length| / baseline edge length and the equivalent triangle-area ratio. No clinical or asset-acceptance thresholds are defined; maxima can be dominated by small non-degenerate baseline features.

## Existing real control-response audit

The EditMode XML from the tested commit also records the existing K12 real-Elena control audit: 6/6 tests passed. It exercised 40 side/channel pairs over 69 imported bones per hand, with Neutral plus channel levels 0, 0.5 and 1. All 40 channels exceeded the audit's 0.1-degree active threshold, and each declared direct binding showed local Transform readback. The independent finger, spread, opposition, bilateral mirror, invalid-input and determinism tests passed.

The output contains 8,280 per-level/per-bone perturbation rows and 2,760 control/bone matrix rows. The Coverage.json field baselineCommit is the audit's declared historical baseline (34457cc26c26af2785824053ca2e6cb9390220d4); the current test code commit remains the separately recorded 8851ca59643f822efb1b9919e40677009854f4c2.

The audit reports no non-target-finger local motion above its 0.03-degree noise threshold. It does list local changes on thumb helper/end markers for Thumb.IP and on terminal end markers for DIP channels. Those are recorded auxiliary transforms, not additional validated anatomical DOFs. The matrix is a real asset response measurement; it is not a complete ROM or local-axis characterization.

## Limits

This demonstrates manual low-dimensional control on the real Elena rig inside Unity. The basis is synthetic and the coefficient interval [-3, +3] is a software UI bound. It does not demonstrate model inference, device tracking, physical contact, patient performance, or clinical range of motion.

## Files

- manual-synergy-8851ca5-edit.xml
- manual-synergy-8851ca5-play-target.xml
- Three capture JSON files and six corresponding .meshbin files
- control-audit/: raw real-Elena channel perturbation, response-matrix and negative-control outputs
- H15SyntheticBasis.json, the exact basis asset used by the tested commit
- Raw Unity console logs were excluded because they include machine-local host/network identifiers; the unmodified result XML is preserved.
- SHA256SUMS.txt, hashes for all evidence files except the manifest itself