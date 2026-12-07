# R80 validation inventory

## Upper-limb acceptance

- `playmode-tests.xml`: targeted upper-limb runtime metrics test passed 1/1 (4.8515 seconds). This run records real body-rig transforms and upper/forearm length drift in software simulation.
- `runtime-metrics.json` and `non-target-motion.json` contain the measured sequence and per-side crosstalk observations.

## Broader EditMode sweep

- `editmode-virtualhand-all-tests.xml`: 173/175 passed. Two failures remain recorded and are not counted as passes:
  - `AvatarBlueOutlineRenderTests.BlueStyleRendersSceneOcclusionAndRestoresOriginalMaterial`: rear-object baseline pixel mismatch.
  - `Neuralife.VirtualHand.EditorTests.BodyAppearanceTests.SetModeIsIdempotentAndRoundTrips`: expected `Blue`, observed `Realistic`.
- These failures are outside the R80 upper-limb PlayMode acceptance. No claim is made that the full EditMode suite passed.
- `editmode-tests.xml` and `editmode-legacy-tests.xml` report zero discovered tests; they are empty test selections, not positive validation.

The R80 upper-limb PlayMode result does not establish live XR input, patient performance, or clinical validity.
