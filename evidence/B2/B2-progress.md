# B2 progress: upper-limb axes and coordinate frames

**Status:** partial implementation. This increment adds an explicit, per-side axis-calibration seam and audits the saved Game03 body rig. It does not claim anatomical calibration or complete B2.

## Implementation

- Reuses the existing `FullBodyPoseController` bone writer and `UpperLimbArmGeometry`; no second arm-control chain was added.
- Uncalibrated geometry is tagged `RigDerivedApproximation`. Generic solver geometry is tagged `PresentationOnlyDefault`.
- Optional left/right calibration requires a provenance, calibration ID, and evidence reference. Inputs must be finite, nonzero directions; flexion/abduction and wrist flexion/deviation pairs must be distinct. An invalid enabled calibration is rejected.
- Anatomical readiness is reported only for `AnatomicalLandmarks` or `CalibratedMovement` provenance. A manual or synthetic fixture cannot be mistaken for anatomical measurements.
- The body frame remains pelvis-origin metres, `+X` wearer-right, `+Y` up, `+Z` forward. Orientation output remains Unity quaternions (XYZW); FK composes axis-angle rotations and does not report Euler angles.

## Saved Game03 rig audit

Source prefab: `Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab` (GUID `a48935113e7af7840b0d62fac438835e`). The saved hierarchy contains `clavicle_l/r`, `upperarm_l/r`, `lowerarm_l/r`, and `hand_l/r`; the audit found no transforms named scapula, radius, or ulna. Clavicle articulation is bound on both sides.

Measured transform-segment lengths are approximately 0.2460 m for each upper arm and 0.2424 m for each forearm. These are dimensions of this avatar prefab, not human measurements. Its current axis directions are derived from the rig/body frame and are not mapped to anatomical landmarks.

ISB joint-coordinate recommendations define segment-specific frames for shoulder, elbow, wrist, and hand analysis. The current asset hierarchy does not provide all of those anatomical segments, so a documented landmark or calibrated-movement mapping is still needed before the axes can be called anatomically calibrated. See [Wu et al. (2005), ISB recommendations, Part II](https://isbweb.org/images/documents/standards/Wu%20et%20al%20J%20Biomech%2038%20%282005%29%20981%E2%80%93992.pdf).

## Verification

- Unity 2022.3.62f3c1 EditMode: `UpperLimbAxisCalibrationTests`, **3 passed / 0 failed**. XML: `evidence/B2/axis-calibration/editmode.xml`.
- Rig facts and axis provenance: `evidence/B2/axis-calibration/saved-game03-rig-editmode.json`.
- Unity 2022.3.62f3c1 PlayMode, `SideSpecificAxisCalibrationDrivesSavedBodyBonesAndExportsFrameEvidence`: **1 passed / 0 failed** on the saved `FirstPersonFullBody` prefab, Direct3D11. Maximum shoulder/elbow/wrist position residual was `2.48117e-7 m`; maximum quaternion residual was `0 deg`. Left-arm drift during right input and right-arm drift during left input were both `0 m / 0 deg`; right-arm motion under its own input was `0.42351 m`.
- Existing `SavedGame03RigClosesForwardKinematicsAcrossBilateralJointExcitations` EditMode regression: **1 passed / 0 failed, 20/20 bilateral channel samples measured**. Maximum shoulder, elbow, and wrist position errors were `1.78669e-7 m`, `1.42197e-7 m`, and `3.21067e-7 m`; upper-arm and forearm length errors were at most `1.19210e-7 m` and `1.34111e-7 m`. Maximum quaternion errors and opposite-arm drift were `0 deg` and `0 m`. XML and machine-readable residuals are in `evidence/B2/axis-calibration/r71-closure-editmode.xml` and `evidence/B2/axis-calibration/r71-closure/fk-rig-closure-editmode.json`.
- The PlayMode fixture uses synthetic `ManualEdit` axes and synthetic joint inputs. It verifies the existing bone writer, per-side calibration routing, bilateral independence, and FK closure; those numbers are software-rig residuals, not patient/device measurements.
- Screenshot: `evidence/B2/axis-calibration/saved-rig-axis-frames.png`. Machine-readable axes and pose data: `evidence/B2/axis-calibration/saved-rig-axis-playmode.json`.

## Remaining B2 work

1. Define and document anatomical segment frames and signs for the actual avatar skeleton.
2. Establish a landmark or calibrated-movement mapping and source it independently for left and right sides.
3. Continue the saved-rig PlayMode test with an anatomical landmark/calibrated-movement axis fixture once sourced axis data exists.

Until those steps pass, runtime geometry is useful for engineering simulation but is not an anatomical measurement or clinical range-of-motion result.
