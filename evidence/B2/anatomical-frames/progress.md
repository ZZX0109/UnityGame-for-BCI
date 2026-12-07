# B2 progress: sourced anatomical frames and shared wrist-target bridge

**Status:** partial implementation. The anatomical landmark builder now feeds a calibrated, bilateral wrist-target adapter that submits through the existing shared IK path and drives the saved full-body rig. This does not complete B2 or the full upper-limb runtime; current motion inputs are synthetic fixtures and do not establish anatomical or clinical validity.

## Implementation

- `UpperLimbAnatomicalLandmarkSet` records side, source and source-frame IDs, a rigid source-to-pelvis-body transform, calibration/pose IDs, evidence reference, and calibration provenance.
- The required body convention is pelvis-origin metres, `+X` wearer-right, `+Y` up, `+Z` forward. Left-side landmarks are reflected across the sagittal plane (`X` sign) for the right-side ISB definitions, then generated axes are reflected back into the original body frame.
- `UpperLimbAnatomicalFrameBuilder` constructs explicit axis triplets for thorax, clavicle, scapula, humerus option 2, and forearm using Wu et al.'s ISB Part II landmark definitions. It preserves left/right handedness. Improper frames are rejected because Unity quaternions represent proper rotations.
- `UpperLimbAnatomicalSegmentFrame.TryGetDeltaFrom` derives a parity-consistent proper quaternion from neutral to current frames. It rejects mismatched frame conventions and handedness changes while preserving the original anatomical axes.
- `UpperLimbAnatomicalWristTargetCalibration` stores the sourced neutral forearm frame, avatar wrist offset/orientation, and named avatar pose. It maps current forearm-frame motion to a wrist target and refuses changed side/source/frame/calibration metadata.
- `BilateralUpperLimbController.TryCalibrateAnatomicalWristTarget` and `TrySetAnatomicalWristTarget` use independent left/right calibrations. The adapter submits the mapped target through `TrySetWristTargetWorld`; the existing `FullBodyPoseController` remains the sole arm-bone writer and the existing hand provider/router remains the only hand-control route.
- A named avatar-pose change invalidates the saved wrist calibration until it is recalibrated. Synthetic anatomical frames must retain `KinematicInference` input provenance.
- The optional metric trunk-collision proxy is disabled in the PlayMode fixture, matching `StreetCrossingFullBodyBinding`: the clean saved prefab has no authored torso-proxy landmarks. This test does not verify collision-safe paths.
- The builder does not force the humerus reference angle to 90 degrees, infer clinical ROM, or certify that a supplied capture pose met the ISB reference pose. GH is an estimated rotation centre; clavicle axial rotation is not observable from SC/AC palpation alone.

## Verification

- Unity `2022.3.62f3c1` EditMode: `UpperLimbAnatomicalFrameBuilderTests`, **8 passed / 0 failed**.
- Unity `2022.3.62f3c1` PlayMode: `BilateralAnatomicalFramesDriveSavedRigThroughSharedIk`, **1 passed / 0 failed**, using `Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab` through `BilateralUpperLimbRuntimeInstaller.TryInstall`.
- The PlayMode fixture verifies named-pose invalidation, left/right independent targets, actual movement of the saved upper-arm/elbow/wrist transforms, opposite-side position and rotation drift, segment lengths, target residuals, and input provenance.
- Recorded actual wrist position residuals: left **0.00072 m**, right **0.00104 m**. Wrist orientation residuals: left **0.547°**, right **0.708°**. Opposite-side drift while the other arm moves: **0 m** in the fixture. Upper-arm lengths: **0.2460 m** per side; forearm lengths: **0.2424 m** per side.
- XML results: `editmode-results.xml` and `playmode-results.xml`. Runtime metrics: `prefab-playmode.json`.
- Fixtures use synthetic landmark coordinates, manual axis-calibration provenance, and `KinematicInference` motion provenance. These tests verify software integration and bone response only; they do not establish human landmark accuracy, patient performance, clinical ROM, or real-device tracking accuracy.

## Remaining B2 work

1. Acquire bilateral anatomical landmark or tracked-motion data with documented capture pose, measurement source, and evidence. Validate the ISB reference-pose assumptions independently.
2. Decompose measured shoulder, elbow, forearm, and wrist frame changes into the intended anatomical joint channels. The current bridge maps a forearm-frame change to one wrist target; it does not yet independently recover anatomical shoulder rotation, forearm pronation/supination, and wrist flexion/deviation.
3. Configure and verify torso-proxy landmarks before enabling the optional collision path; test collision-limited motion and out-of-range rejection with the real scene setup.
4. Verify the adapter in the running Game03 scene and other target postures, including loss/recovery and coordinate-frame changes. Capture scene evidence and compare residuals against an independently sourced reference.

The definitions used here follow the ISB recommendation for shoulder, elbow, forearm, wrist, and hand coordinate systems. The paper specifies left-side mirroring, landmark definitions, the pose-dependent humerus option 2, and the limitations around GH and clavicle measurements: [Wu et al. (2005), ISB Part II](https://isbweb.org/images/documents/standards/Wu%20et%20al%20J%20Biomech%2038%20%282005%29%20981%E2%80%93992.pdf).
