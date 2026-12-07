# Game04 R58: shared upper-limb core consumer integration

- Consumer branch: `codex/upper-limb-game04-shared-core-r1-20261208`
- Consumer integration commit: `c661be6d08a7369454076e9020f8298d4c64bb64`
- Base: `08d0671a501b4901a88250905bb5eced9299e75b`, a descendant of the pinned production baseline `a0fb6473cadd44de2255b57c502783893540dea2`.
- Shared package: `com.neuralife.upper-limb-core` pinned to `434b8f6ee7eb8cae3082c18e46334cc056ea43b5`.

## Changes in the consumer branch

- Replaced the duplicate Game04 copies of `SeatedArmSolver`, `UpperLimbKinematics`, `UpperLimbAnatomicalFrames`, `UpperLimbAnatomicalJointMapper`, and `UpperLimbCollisionEvaluator` with the shared Git UPM package.
- Moved `SeatedHandSide` ownership to the package while preserving its namespace and enum values.
- Added the package assembly reference to the six direct consumers: runtime, editor, EditMode tests, PlayMode tests, ContactGrasp, and PhysicalGrasp.
- Game-specific body controllers, scene adapters, and the existing hand control chain remain in `Assets`.

## Package and test validation on `c661be6`

Unity `2022.3.62f3c1` successfully resolved the Git UPM package from commit `434b8f6ee7eb8cae3082c18e46334cc056ea43b5`. The package appears in the resolved `Library/PackageCache`; the manifest and lock file remain pinned to that exact SHA.

- EditMode: **772 passed, 0 failed, 0 skipped**. Result: `game04-editmode.xml`.
- Full PlayMode: **123 total; 104 passed, 19 failed, 0 skipped**. Result: `game04-playmode.xml`.
- The full PlayMode run proves the project compiled and entered its saved scenes, but it is not an all-green suite.

Upper-limb PlayMode cases that passed on the saved `NeuralifeUpperLimbLab` scene and Elena body rig:

- `ActualScenePublishesV4FkTraceForBilateralIndependentMotion`
- `ActualSceneMeasuresCalibratedWristPalmSeamAfterBilateralMotion`
- `ActualSceneRejectsNonFiniteJointTargetThenRecoversWithoutPoseCorruption`
- `SavedElenaRigAppliesSignedBilateralForearmPronationAndSupination`

The captured forearm data reports signed `±45°` pronation/supination on both sides, zero FK rotation error, opposite-side drift of zero, maximum measured upper-arm length drift `1.1921e-7 m`, forearm length drift `2.9802e-8 m`, and maximum observed wrist position drift under `9.1e-8 m`. The wrist/palm seam run reports positional residuals `0 m` left and `1.49e-8 m` right; rotational residuals were about `0.71°` against the existing software-test tolerance of `10°`, which is not a clinical threshold. Input provenance is synthetic software; no patient or live XR device was used.

## Unresolved PlayMode failures

Two failures are in the upper-limb tests and remain open:

- `ActualLeftAndRightWristsCrossMidlineWithoutElbowBranchFlip`: waypoint 0 was accepted but the bound arm did not settle. The runtime trace showed a `CollisionMotionLimited` event and `Contact` status with `-4.997 mm` minimum clearance; after the 1,800-frame window, wrist-to-target residual was about `0.399 m`. See `game04-midline-crossing-diagnostic.json` and the trace-derived `game04-midline-observation.json`. This is a real unresolved reach-path gap. The next work must distinguish insufficient simulated settling time from collision-safe routing; weakening the collision guard or changing the expected pass condition would hide the gap.
- `ActualBoundElenaRigEntersAndRecoversFromNearExtensionWithoutBranchFlip`: the runner hit its 180-second timeout. The same test timeout is recorded in the pre-integration R58 evidence at `evidence/R58/playmode-rig.xml`, so this is not newly introduced by package extraction, but the test remains unverified on the consumer branch.

The other 17 PlayMode failures were outside the upper-limb suites: nine task tests could not find the Demo scene in Build Settings; six R20 integration tests logged `MissingCollider` in `PhysicalGraspBody`; one R12 test expected controller input but received tracked input; and one R19 finger-transfer test failed its binding assertion. These outcomes are included in the full XML and are not counted as upper-limb passes.

## Static parity and GUID notes

- JSON parsing passed for the manifest, lock file, and six edited assembly definitions; `git diff --check` passed before the integration commit.
- The four `UpperLimb*` implementation sources are byte-identical to the pinned shared package source. `SeatedArmSolver` differs only by an XML documentation comment.
- The package retains Game04 `.meta` GUIDs for `SeatedArmSolver`, `UpperLimbKinematics`, and `UpperLimbCollisionEvaluator`. `UpperLimbAnatomicalFrames` and `UpperLimbAnatomicalJointMapper` have package GUIDs different from their prior Game04 source copies; they contain data/static utility types, not `MonoBehaviour` components.
- The forearm runtime JSON carries an older hard-coded `testBaselineCommit`; `game04-validation-manifest.json` records the actual consumer commit and package SHA for this run.
- Test XML has local worktree/profile paths normalized. Raw Unity logs were excluded.

All numeric results here are software-avatar validation results. They do not establish patient, sensor-device, clinical ROM, or real-world rehabilitation outcomes.
