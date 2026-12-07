# B2 progress: sourced anatomical landmark frames

**Status:** partial implementation. This increment adds a sourced landmark-to-segment-frame builder and synthetic EditMode coverage. B2 remains incomplete; no clinical or device calibration has been performed.

## Implementation

- Added `UpperLimbAnatomicalLandmarkSet`, which records side, source and source-frame IDs, a rigid source-to-pelvis-body transform, calibration/pose IDs, evidence reference, and calibration provenance.
- The required body convention is pelvis-origin metres, `+X` wearer-right, `+Y` up, `+Z` forward. Left-side landmarks are reflected across the sagittal plane (`X` sign) for the right-side ISB definitions, then the generated axes are reflected back into the original body frame.
- `UpperLimbAnatomicalFrameBuilder` constructs explicit axis triplets for thorax, clavicle, scapula, humerus option 2, and forearm using Wu et al.'s ISB Part II landmark definitions. It preserves left/right handedness. Improper frames are rejected by `TryGetQuaternionBody` because Unity quaternions represent proper rotations.
- The humerus/forearm reference angle is computed from the supplied landmark geometry and stored. The builder does not force it to 90 degrees, infer ROM, or certify that a supplied capture pose met the ISB reference pose. The capture pose ID and source evidence must be reviewed with the source measurement.
- `UpperLimbAnatomicalSegmentFrame.TryGetDeltaFrom` now compares a current frame with a neutral frame using a parity-consistent proper quaternion. It rejects mismatched frame conventions and handedness changes, and leaves the original anatomical axes intact.
- Synthetic fixtures must use `ManualEdit` provenance. The new builder is not yet wired to the existing bone writer or to `UpperLimbSideAxisCalibration`.

## Verification

- Unity `2022.3.62f3c1` EditMode: `UpperLimbAnatomicalFrameBuilderTests`, **6 passed / 0 failed**.
- The tests cover a non-identity source-to-body transform, left/right mirroring and handedness, recovery of a known 17-degree body rotation from both sides' clavicle/scapula/humerus/forearm frames, convention/parity rejection, preservation of synthetic provenance, duplicate landmark rejection, invalid source transforms, and degenerate clavicle geometry.
- XML results: `evidence/B2/anatomical-frames/editmode-results.xml`.
- These measurements are synthetic software fixtures. They do not establish human landmark accuracy, patient performance, or runtime bone-driving performance.

## Remaining B2 work

1. Acquire bilateral anatomical landmark data with documented capture pose and source evidence. In particular, GH is an estimated rotation centre rather than a palpable bony landmark, and clavicle axial rotation cannot be derived from SC/AC palpation alone.
2. Compare the resulting segment frames with independently sourced anatomical or calibrated-motion data and confirm the ISB humerus option-2 reference pose.
3. Map neutral-to-current anatomical frame deltas into the existing per-side joint-axis and bone-writing path, then verify the saved Game03 rig in EditMode and PlayMode.

The definitions used here follow the ISB recommendation for shoulder, elbow, forearm, wrist, and hand coordinate systems. The paper specifies left-side mirroring, landmark definitions, the pose-dependent humerus option 2, and the limitations around GH and clavicle measurements: [Wu et al. (2005), ISB Part II](https://isbweb.org/images/documents/standards/Wu%20et%20al%20J%20Biomech%2038%20%282005%29%20981%E2%80%93992.pdf).
