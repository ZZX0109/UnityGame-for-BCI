using System;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class UpperLimbAnatomicalFrameBuilderTests
    {
        [Test]
        public void BuildsSourcedFramesAfterMappingIntoPelvisBodyCoordinates()
        {
            Vector3 sourceOriginBodyM = new Vector3(0.24f, 0.76f, -0.18f);
            Quaternion sourceToBody = Quaternion.Euler(13f, -29f, 7f);
            UpperLimbAnatomicalLandmarkSet landmarks = CreateFixture(
                SeatedHandSide.Right, sourceToBody, sourceOriginBodyM);

            Assert.IsTrue(landmarks.TryGetBodyPosition(
                UpperLimbAnatomicalLandmarkId.IJ, out Vector3 mappedIj, out string mapError), mapError);
            AssertVector(new Vector3(0f, 1.4f, 0.02f), mappedIj);

            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                landmarks, out UpperLimbAnatomicalFrameSet frames, out string error), error);
            Assert.IsTrue(frames.IsValid);
            Assert.AreEqual(landmarks.calibrationId, frames.calibrationId);
            Assert.AreEqual(landmarks.sourceFrameId, frames.sourceFrameId);
            Assert.AreEqual(3, frames.schemaVersion);
            Assert.IsTrue(frames.hasHandFrame);
            Assert.AreEqual(UpperLimbAxisCalibrationProvenance.ManualEdit, frames.provenance);
            Assert.IsTrue(frames.syntheticFixture);
            Assert.AreEqual(35.5f, frames.humerusForearmReferenceAngleDeg, 1f,
                "The measured fixture angle is recorded, not coerced to 90 degrees.");

            AssertVector(new Vector3(0f, 1.4f, 0.02f), frames.thorax.originBodyM);
            AssertFrameAxes(frames.thorax);
            AssertFrameAxes(frames.clavicle);
            AssertFrameAxes(frames.scapula);
            AssertFrameAxes(frames.humerusOption1);
            AssertFrameAxes(frames.humerus);
            AssertFrameAxes(frames.forearm);
            AssertFrameAxes(frames.hand);
            Assert.That(Vector3.Dot(frames.hand.axisYBody, Vector3.up), Is.GreaterThan(0.8f),
                "The third-metacarpal Y axis must point proximally.");
            Assert.That(Vector3.Dot(frames.hand.axisZBody, Vector3.right), Is.GreaterThan(0.8f),
                "The third-metacarpal Z axis must point radially on the right side.");
            Assert.That(Vector3.Dot(frames.hand.axisXBody, Vector3.forward), Is.GreaterThan(0.8f),
                "The third-metacarpal X axis must point volarly in the neutral fixture.");
            Assert.AreEqual(UpperLimbFrameHandedness.LeftHanded, frames.thorax.handedness);
            Assert.IsFalse(frames.thorax.TryGetQuaternionBody(out _),
                "An improper anatomical basis must not be silently represented by a quaternion.");
        }

        [Test]
        public void MirrorsLeftLandmarksAcrossWearerRightAxisAndRetainsHandedness()
        {
            UpperLimbAnatomicalLandmarkSet right = CreateFixture(
                SeatedHandSide.Right, Quaternion.identity, Vector3.zero);
            UpperLimbAnatomicalLandmarkSet left = CreateFixture(
                SeatedHandSide.Left, Quaternion.identity, Vector3.zero);

            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                right, out UpperLimbAnatomicalFrameSet rightFrames, out string rightError), rightError);
            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                left, out UpperLimbAnatomicalFrameSet leftFrames, out string leftError), leftError);

            AssertMirrored(rightFrames.thorax, leftFrames.thorax);
            AssertMirrored(rightFrames.clavicle, leftFrames.clavicle);
            AssertMirrored(rightFrames.scapula, leftFrames.scapula);
            AssertMirrored(rightFrames.humerusOption1, leftFrames.humerusOption1);
            AssertMirrored(rightFrames.humerus, leftFrames.humerus);
            AssertMirrored(rightFrames.forearm, leftFrames.forearm);
            AssertMirrored(rightFrames.hand, leftFrames.hand);
            Assert.AreEqual(rightFrames.humerusForearmReferenceAngleDeg,
                leftFrames.humerusForearmReferenceAngleDeg, 0.001f);
            Assert.AreEqual(UpperLimbFrameHandedness.LeftHanded, rightFrames.humerus.handedness);
            Assert.AreEqual(UpperLimbFrameHandedness.RightHanded, leftFrames.humerus.handedness);
            Assert.AreNotEqual(rightFrames.hand.handedness, leftFrames.hand.handedness);
            Assert.IsTrue(leftFrames.humerus.TryGetQuaternionBody(out _));
        }

        [Test]
        public void FrameDeltasRecoverKnownBodyRotationForBothSides()
        {
            Quaternion expected = Quaternion.AngleAxis(17f, Vector3.up);
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                UpperLimbAnatomicalLandmarkSet neutral = CreateFixture(
                    side, Quaternion.identity, Vector3.zero);
                UpperLimbAnatomicalLandmarkSet moved = CreateFixture(
                    side, Quaternion.identity, Vector3.zero, expected);
                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    neutral, out UpperLimbAnatomicalFrameSet neutralFrames, out string neutralError), neutralError);
                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    moved, out UpperLimbAnatomicalFrameSet movedFrames, out string movedError), movedError);

                AssertFrameDelta(Quaternion.identity, movedFrames.thorax, neutralFrames.thorax);
                AssertFrameDelta(expected, movedFrames.clavicle, neutralFrames.clavicle);
                AssertFrameDelta(expected, movedFrames.scapula, neutralFrames.scapula);
                AssertFrameDelta(expected, movedFrames.humerusOption1, neutralFrames.humerusOption1);
                AssertFrameDelta(expected, movedFrames.humerus, neutralFrames.humerus);
                AssertFrameDelta(expected, movedFrames.forearm, neutralFrames.forearm);
                AssertFrameDelta(expected, movedFrames.hand, neutralFrames.hand);
            }
        }

        [Test]
        public void LegacyLandmarkSchemaRemainsUsableWithoutHandFrameAndSchemaTwoRequiresAllHandMarkers()
        {
            UpperLimbAnatomicalLandmarkSet legacy = CreateFixture(
                SeatedHandSide.Right, Quaternion.identity, Vector3.zero);
            legacy.schemaVersion = 1;
            Array.Resize(ref legacy.landmarks, 14);
            Assert.IsTrue(legacy.TryValidate(out string legacyError), legacyError);
            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                legacy, out UpperLimbAnatomicalFrameSet legacyFrames, out string legacyBuildError),
                legacyBuildError);
            Assert.AreEqual(2, legacyFrames.schemaVersion);
            Assert.IsFalse(legacyFrames.hasHandFrame);

            UpperLimbAnatomicalLandmarkSet incomplete = CreateFixture(
                SeatedHandSide.Right, Quaternion.identity, Vector3.zero);
            for (int i = 0; i < incomplete.landmarks.Length; i++)
            {
                if (incomplete.landmarks[i].id != UpperLimbAnatomicalLandmarkId.MC5HeadCenter)
                    continue;
                UpperLimbAnatomicalLandmarkObservation observation = incomplete.landmarks[i];
                observation.isValid = false;
                incomplete.landmarks[i] = observation;
            }
            Assert.IsFalse(incomplete.TryValidate(out string incompleteError));
            StringAssert.Contains("MC5HeadCenter", incompleteError);
        }

        [Test]
        public void HumerusOption1IsStableWhenOption2ChangesWithForearmPose()
        {
            const float forearmReorientationDeg = 40f;
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                UpperLimbAnatomicalLandmarkSet neutral = CreateFixture(
                    side, Quaternion.identity, Vector3.zero);
                UpperLimbAnatomicalLandmarkSet forearmMoved = CreateForearmReorientedFixture(
                    side, forearmReorientationDeg);

                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    neutral, out UpperLimbAnatomicalFrameSet neutralFrames, out string neutralError), neutralError);
                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    forearmMoved, out UpperLimbAnatomicalFrameSet movedFrames, out string movedError), movedError);
                AssertFrameDelta(Quaternion.identity,
                    movedFrames.humerusOption1, neutralFrames.humerusOption1);
                Assert.IsTrue(movedFrames.humerus.TryGetDeltaFrom(
                    neutralFrames.humerus, out Quaternion option2Delta, out string option2Error), option2Error);
                Assert.That(Quaternion.Angle(Quaternion.identity, option2Delta),
                    Is.GreaterThan(forearmReorientationDeg * 0.5f),
                    "Humerus option 2 is intentionally pose-dependent and cannot serve as the moving shoulder segment frame.");
            }
        }

        [Test]
        public void ElbowMapperDoesNotTreatOption2ForearmDependenceAsHumerusMotion()
        {
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    CreateFixture(side, Quaternion.identity, Vector3.zero),
                    out UpperLimbAnatomicalFrameSet neutralFrames, out string neutralError), neutralError);
                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    CreateForearmReorientedFixture(side, 40f),
                    out UpperLimbAnatomicalFrameSet currentFrames, out string currentError), currentError);
                Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                    neutralFrames, default, out UpperLimbAnatomicalElbowCalibration calibration,
                    out string calibrationError), calibrationError);
                Assert.IsTrue(calibration.TryMap(currentFrames,
                    out UpperLimbAnatomicalElbowMapResult mapped, out string mapError), mapError);
                Assert.That(mapped.commonHumerusRotationDeg, Is.LessThan(0.1f),
                    "The stable option-1 frame must report no humerus segment rotation when only forearm landmarks move.");
            }
        }

        [Test]
        public void FrameDeltasRejectDifferentConventionsAndHandedness()
        {
            UpperLimbAnatomicalLandmarkSet right = CreateFixture(
                SeatedHandSide.Right, Quaternion.identity, Vector3.zero);
            UpperLimbAnatomicalLandmarkSet left = CreateFixture(
                SeatedHandSide.Left, Quaternion.identity, Vector3.zero);
            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                right, out UpperLimbAnatomicalFrameSet rightFrames, out string rightError), rightError);
            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                left, out UpperLimbAnatomicalFrameSet leftFrames, out string leftError), leftError);

            Assert.IsFalse(leftFrames.humerus.TryGetDeltaFrom(
                rightFrames.humerus, out _, out string handednessError));
            StringAssert.Contains("handedness", handednessError);

            UpperLimbAnatomicalSegmentFrame mismatchedConvention = rightFrames.humerus;
            mismatchedConvention.conventionId += ".Different";
            Assert.IsFalse(rightFrames.humerus.TryGetDeltaFrom(
                mismatchedConvention, out _, out string conventionError));
            StringAssert.Contains("convention IDs", conventionError);
        }

        [Test]
        public void AnatomicalWristTargetCalibrationMapsForearmMotionForBothSides()
        {
            Quaternion forearmMotion = Quaternion.AngleAxis(17f, Vector3.up);
            Quaternion avatarNeutralWristRotation = Quaternion.Euler(11f, -23f, 8f);
            Vector3 avatarOffsetFromStyloid = new Vector3(0.021f, -0.014f, 0.034f);

            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    CreateFixture(side, Quaternion.identity, Vector3.zero),
                    out UpperLimbAnatomicalFrameSet neutralFrames, out string neutralError), neutralError);
                Vector3 avatarNeutralWristPosition = neutralFrames.forearm.originBodyM +
                    avatarOffsetFromStyloid;
                Assert.IsTrue(UpperLimbAnatomicalWristTargetCalibration.TryCreate(
                    neutralFrames, avatarNeutralWristPosition, avatarNeutralWristRotation,
                    "NaturalSeated", out UpperLimbAnatomicalWristTargetCalibration calibration,
                    out string calibrationError), calibrationError);

                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    CreateFixture(side, Quaternion.identity, Vector3.zero, forearmMotion),
                    out UpperLimbAnatomicalFrameSet currentFrames, out string currentError), currentError);
                Assert.IsTrue(calibration.TryMap(currentFrames, out Vector3 wristPosition,
                    out Quaternion wristRotation, out string mapError), mapError);

                Vector3 expectedPosition = currentFrames.forearm.originBodyM +
                    forearmMotion * avatarOffsetFromStyloid;
                Quaternion expectedRotation = forearmMotion * avatarNeutralWristRotation;
                AssertVector(expectedPosition, wristPosition);
                Assert.That(Quaternion.Angle(expectedRotation, wristRotation), Is.LessThan(0.1f));
            }
        }

        [Test]
        public void AnatomicalWristTargetCalibrationRejectsSourceChanges()
        {
            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                CreateFixture(SeatedHandSide.Right, Quaternion.identity, Vector3.zero),
                out UpperLimbAnatomicalFrameSet neutralFrames, out string neutralError), neutralError);
            Assert.IsTrue(UpperLimbAnatomicalWristTargetCalibration.TryCreate(
                neutralFrames, new Vector3(0.3f, 1f, 0.2f), Quaternion.identity,
                "NaturalSeated", out UpperLimbAnatomicalWristTargetCalibration calibration,
                out string calibrationError), calibrationError);
            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                CreateFixture(SeatedHandSide.Right, Quaternion.identity, Vector3.zero),
                out UpperLimbAnatomicalFrameSet changedFrames, out string changedError), changedError);
            changedFrames.sourceId = "DifferentTrackingSource";

            Assert.IsFalse(calibration.TryMap(changedFrames, out _, out _, out string error));
            StringAssert.Contains("do not match", error);
        }

        [Test]
        public void AnatomicalElbowMapperSeparatesFlexionAndPronationForBothSides()
        {
            const float commonHumerusRotationDeg = 17f;
            const float elbowFlexionDeltaDeg = 22f;
            const float forearmPronationDeltaDeg = 31f;
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                    CreateFixture(side, Quaternion.identity, Vector3.zero),
                    out UpperLimbAnatomicalFrameSet neutralFrames, out string neutralError), neutralError);
                var neutralJoints = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 9f,
                    elbowFlexionDeg = 46f,
                    forearmPronationDeg = 7f,
                    wristFlexionDeg = -4f
                };
                Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                    neutralFrames, neutralJoints,
                    out UpperLimbAnatomicalElbowCalibration calibration, out string calibrationError),
                    calibrationError);

                UpperLimbAnatomicalFrameSet currentFrames = CreateKnownElbowMotion(
                    neutralFrames, commonHumerusRotationDeg,
                    elbowFlexionDeltaDeg, forearmPronationDeltaDeg);
                Assert.IsTrue(calibration.TryMap(currentFrames,
                    out UpperLimbAnatomicalElbowMapResult mapped, out string mapError), mapError);

                Assert.That(mapped.commonHumerusRotationDeg,
                    Is.EqualTo(commonHumerusRotationDeg).Within(0.1f));
                Assert.That(mapped.elbowFlexionDeltaDeg,
                    Is.EqualTo(elbowFlexionDeltaDeg).Within(0.1f));
                Assert.That(mapped.forearmPronationDeltaDeg,
                    Is.EqualTo(forearmPronationDeltaDeg).Within(0.1f));
                float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
                Assert.That(mapped.runtimeForearmPronationDeltaDeg,
                    Is.EqualTo(-sideSign * forearmPronationDeltaDeg).Within(0.1f));
                Assert.That(mapped.jointAngles.shoulderFlexionDeg,
                    Is.EqualTo(neutralJoints.shoulderFlexionDeg).Within(0.001f),
                    "Common humerus rotation is reported without being mislabeled as elbow flexion.");
                Assert.That(mapped.jointAngles.elbowFlexionDeg,
                    Is.EqualTo(neutralJoints.elbowFlexionDeg + elbowFlexionDeltaDeg).Within(0.1f));
                Assert.That(mapped.jointAngles.forearmPronationDeg,
                    Is.EqualTo(neutralJoints.forearmPronationDeg - sideSign * forearmPronationDeltaDeg).Within(0.1f));
                Assert.That(mapped.jointAngles.wristFlexionDeg,
                    Is.EqualTo(neutralJoints.wristFlexionDeg).Within(0.001f));
                Assert.That(mapped.carryingAngleResidualDeg, Is.LessThan(0.1f));
                Assert.That(mapped.forearmNonAxialResidualDeg, Is.LessThan(0.1f));

                Assert.IsTrue(calibration.TryCreateJointInputFrame(
                    currentFrames, 1, 1, 1.25d, "SyntheticAnatomicalClock",
                    out UpperLimbJointInputFrame inputFrame,
                    out UpperLimbAnatomicalElbowMapResult frameMap, out string frameError), frameError);
                Assert.AreEqual(side, inputFrame.side);
                Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, inputFrame.provenance);
                Assert.AreEqual(currentFrames.sourceId, inputFrame.sourceId);
                Assert.That(frameMap.jointAngles.elbowFlexionDeg,
                    Is.EqualTo(mapped.jointAngles.elbowFlexionDeg).Within(0.001f));
                Assert.That(inputFrame.jointAnglesRad.ToDegrees().forearmPronationDeg,
                    Is.EqualTo(mapped.jointAngles.forearmPronationDeg).Within(0.001f));
            }
        }

        [Test]
        public void AnatomicalShoulderMapperRoundTripsFkAndCancelsCommonThoraxMotion()
        {
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                UpperLimbAnatomicalFrameSet neutralFrames = BuildFrames(side);
                UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                    side, new Vector3(side == SeatedHandSide.Right ? 0.2f : -0.2f, 1.2f, 0f));
                UpperLimbRomProfile rom = UpperLimbRomProfile.LabDefault;
                var neutral = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 4f,
                    shoulderAbductionDeg = 3f,
                    shoulderRotationDeg = -2f,
                    elbowFlexionDeg = 40f,
                    wristFlexionDeg = -5f
                };
                var requested = neutral;
                requested.shoulderFlexionDeg = 32f;
                requested.shoulderAbductionDeg = 24f;
                requested.shoulderRotationDeg = -18f;
                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, neutral, rom,
                    out UpperLimbKinematicPose neutralPose, out bool neutralClamped));
                Assert.IsFalse(neutralClamped);
                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, requested, rom,
                    out UpperLimbKinematicPose requestedPose, out bool requestedClamped));
                Assert.IsFalse(requestedClamped);
                Quaternion sourceShoulderDelta = requestedPose.upperArmRotationBody *
                    Quaternion.Inverse(neutralPose.upperArmRotationBody);

                Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                    neutralFrames, neutral, geometry, rom,
                    out UpperLimbAnatomicalElbowCalibration calibration, out string calibrationError),
                    calibrationError);
                UpperLimbAnatomicalFrameSet currentFrames = CreateSegmentMotion(
                    neutralFrames, sourceShoulderDelta, Quaternion.identity);
                Assert.IsTrue(calibration.TryMap(currentFrames,
                    out UpperLimbAnatomicalElbowMapResult mapped, out string mapError), mapError);
                Assert.IsTrue(mapped.shoulderMapped);
                Assert.That(mapped.jointAngles.shoulderFlexionDeg,
                    Is.EqualTo(requested.shoulderFlexionDeg).Within(0.3f));
                Assert.That(mapped.jointAngles.shoulderAbductionDeg,
                    Is.EqualTo(requested.shoulderAbductionDeg).Within(0.3f));
                Assert.That(mapped.jointAngles.shoulderRotationDeg,
                    Is.EqualTo(requested.shoulderRotationDeg).Within(0.3f));
                Assert.That(mapped.shoulderOrientationResidualDeg, Is.LessThanOrEqualTo(0.25f));
                Assert.That(mapped.shoulderJacobianRankMetric, Is.GreaterThan(0.00001f));
                Assert.That(mapped.carryingAngleResidualDeg, Is.LessThan(0.1f));
                Assert.That(mapped.forearmNonAxialResidualDeg, Is.LessThan(0.1f));

                Quaternion wholeThoraxRotation = Quaternion.AngleAxis(21f, new Vector3(0.3f, 1f, -0.2f).normalized);
                UpperLimbAnatomicalFrameSet wholeBodyMoved = CreateSegmentMotion(
                    neutralFrames, wholeThoraxRotation, wholeThoraxRotation);
                Assert.IsTrue(calibration.TryMap(wholeBodyMoved,
                    out UpperLimbAnatomicalElbowMapResult torsoMapped, out string torsoError), torsoError);
                Assert.That(torsoMapped.humerothoracicRotationDeg, Is.LessThan(0.1f));
                Assert.That(torsoMapped.jointAngles.shoulderFlexionDeg,
                    Is.EqualTo(neutral.shoulderFlexionDeg).Within(0.1f));
                Assert.That(torsoMapped.jointAngles.shoulderAbductionDeg,
                    Is.EqualTo(neutral.shoulderAbductionDeg).Within(0.1f));
                Assert.That(torsoMapped.jointAngles.shoulderRotationDeg,
                    Is.EqualTo(neutral.shoulderRotationDeg).Within(0.1f));
            }
        }

        [Test]
        public void AnatomicalShoulderMapperRejectsSingularAxesAndRomLimitedTargets()
        {
            const SeatedHandSide side = SeatedHandSide.Right;
            UpperLimbAnatomicalFrameSet neutralFrames = BuildFrames(side);
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                side, new Vector3(0.2f, 1.2f, 0f));
            UpperLimbRomProfile rom = UpperLimbRomProfile.LabDefault;
            UpperLimbJointAngles neutral = default;

            UpperLimbArmGeometry singularGeometry = geometry;
            singularGeometry.shoulderAbductionAxisBody = singularGeometry.shoulderFlexionAxisBody;
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralFrames, neutral, singularGeometry, rom,
                out UpperLimbAnatomicalElbowCalibration singularCalibration, out string singularCalibrationError),
                singularCalibrationError);
            Assert.IsFalse(singularCalibration.TryMap(neutralFrames, out _, out string singularError));
            StringAssert.Contains("singular", singularError);

            UpperLimbRomProfile narrowRom = rom;
            narrowRom.shoulderFlexion = new UpperLimbAngleRange(0f, 5f);
            narrowRom.shoulderAbduction = new UpperLimbAngleRange(0f, 5f);
            narrowRom.shoulderRotation = new UpperLimbAngleRange(0f, 5f);
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralFrames, neutral, geometry, narrowRom,
                out UpperLimbAnatomicalElbowCalibration narrowCalibration, out string narrowCalibrationError),
                narrowCalibrationError);
            UpperLimbJointAngles outside = new UpperLimbJointAngles
            {
                shoulderFlexionDeg = 38f,
                shoulderAbductionDeg = 26f,
                shoulderRotationDeg = -20f
            };
            Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, outside, rom,
                out UpperLimbKinematicPose outsidePose, out bool outsideClamped));
            Assert.IsFalse(outsideClamped);
            UpperLimbAnatomicalFrameSet outsideFrames = CreateSegmentMotion(
                neutralFrames, outsidePose.upperArmRotationBody, Quaternion.identity);
            Assert.IsFalse(narrowCalibration.TryMap(
                outsideFrames, out UpperLimbAnatomicalElbowMapResult limited, out string limitedError));
            Assert.IsTrue(limited.shoulderRomLimited);
            Assert.That(limited.shoulderOrientationResidualDeg, Is.GreaterThan(0.5f));
            StringAssert.Contains("not reachable", limitedError);
        }

        [Test]
        public void AnatomicalShoulderMapperCanSeedEachSampleFromPreviousAcceptedState()
        {
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                UpperLimbAnatomicalFrameSet neutralFrames = BuildFrames(side);
                UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                    side, new Vector3(side == SeatedHandSide.Right ? 0.2f : -0.2f, 1.2f, 0f));
                UpperLimbRomProfile rom = UpperLimbRomProfile.LabDefault;
                var neutral = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 4f,
                    shoulderAbductionDeg = 3f,
                    shoulderRotationDeg = -2f,
                    elbowFlexionDeg = 40f,
                    wristFlexionDeg = -5f
                };
                var firstTarget = neutral;
                firstTarget.shoulderFlexionDeg = 28f;
                firstTarget.shoulderAbductionDeg = 21f;
                firstTarget.shoulderRotationDeg = -16f;
                var nextTarget = firstTarget;
                nextTarget.shoulderFlexionDeg += 2.5f;
                nextTarget.shoulderAbductionDeg += 1.5f;
                nextTarget.shoulderRotationDeg -= 1.5f;

                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, neutral, rom,
                    out UpperLimbKinematicPose neutralPose, out bool neutralClamped));
                Assert.IsFalse(neutralClamped);
                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, firstTarget, rom,
                    out UpperLimbKinematicPose firstPose, out bool firstClamped));
                Assert.IsFalse(firstClamped);
                Quaternion firstDelta = firstPose.upperArmRotationBody *
                    Quaternion.Inverse(neutralPose.upperArmRotationBody);
                UpperLimbAnatomicalFrameSet firstFrames = CreateSegmentMotion(
                    neutralFrames, firstDelta, Quaternion.identity);

                Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                    neutralFrames, neutral, geometry, rom,
                    out UpperLimbAnatomicalElbowCalibration calibration, out string calibrationError),
                    calibrationError);
                Assert.IsTrue(calibration.TryMap(firstFrames,
                    out UpperLimbAnatomicalElbowMapResult firstMapped, out string firstError), firstError);

                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, nextTarget, rom,
                    out UpperLimbKinematicPose nextPose, out bool nextClamped));
                Assert.IsFalse(nextClamped);
                Quaternion nextDelta = nextPose.upperArmRotationBody *
                    Quaternion.Inverse(neutralPose.upperArmRotationBody);
                UpperLimbAnatomicalFrameSet nextFrames = CreateSegmentMotion(
                    neutralFrames, nextDelta, Quaternion.identity);
                Assert.IsTrue(calibration.TryMap(nextFrames, firstMapped.jointAngles,
                    out UpperLimbAnatomicalElbowMapResult nextMapped, out string nextError), nextError);

                AssertJointAngles(nextTarget, nextMapped.jointAngles, 0.3f);
                Assert.That(nextMapped.shoulderSeedDeltaDeg, Is.LessThan(3f));
                Assert.That(nextMapped.shoulderOrientationResidualDeg, Is.LessThanOrEqualTo(0.25f));
                Assert.IsTrue(calibration.TryCreateJointInputFrame(
                    nextFrames, firstMapped.jointAngles, 1, 2, 2.5d, "SyntheticShoulderClock",
                    out UpperLimbJointInputFrame input, out UpperLimbAnatomicalElbowMapResult frameMapped,
                    out string frameError), frameError);
                Assert.AreEqual(2, input.revision);
                Assert.That(input.jointAnglesRad.ToDegrees().shoulderFlexionDeg,
                    Is.EqualTo(frameMapped.jointAngles.shoulderFlexionDeg).Within(0.001f));
            }
        }

        [Test]
        public void AnatomicalWristMapperSeparatesFlexionDeviationFromForearmPronationForBothSides()
        {
            foreach (SeatedHandSide side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                UpperLimbAnatomicalFrameSet neutralFrames = BuildFrames(side);
                UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                    side, new Vector3(side == SeatedHandSide.Right ? 0.2f : -0.2f, 1.2f, 0f));
                UpperLimbRomProfile rom = UpperLimbRomProfile.LabDefault;
                var neutral = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 0f,
                    shoulderAbductionDeg = 0f,
                    shoulderRotationDeg = 0f,
                    elbowFlexionDeg = 0f,
                    forearmPronationDeg = 0f,
                    wristFlexionDeg = 5f,
                    wristDeviationDeg = -3f
                };
                UpperLimbJointAngles requested = neutral;
                requested.wristFlexionDeg = 24f;
                requested.wristDeviationDeg = 9f;
                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, neutral, rom,
                    out UpperLimbKinematicPose neutralPose, out bool neutralClamped));
                Assert.IsFalse(neutralClamped);
                Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, requested, rom,
                    out UpperLimbKinematicPose requestedPose, out bool requestedClamped));
                Assert.IsFalse(requestedClamped);

                Quaternion upperDelta = requestedPose.upperArmRotationBody *
                    Quaternion.Inverse(neutralPose.upperArmRotationBody);
                Quaternion forearmDelta = requestedPose.forearmRotationBody *
                    Quaternion.Inverse(neutralPose.forearmRotationBody);
                Quaternion handDelta = requestedPose.wristRotationBody *
                    Quaternion.Inverse(neutralPose.wristRotationBody);
                UpperLimbAnatomicalFrameSet currentFrames = CreateKinematicMotion(
                    neutralFrames, upperDelta, forearmDelta, handDelta);
                Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                    neutralFrames, neutral, geometry, rom,
                    out UpperLimbAnatomicalElbowCalibration calibration, out string calibrationError),
                    calibrationError);
                Assert.IsTrue(calibration.hasWristCalibration);
                Assert.IsTrue(calibration.TryMap(currentFrames, neutral,
                    out UpperLimbAnatomicalElbowMapResult mapped, out string mapError), mapError);

                Assert.IsTrue(mapped.wristMapped);
                Assert.That(mapped.jointAngles.forearmPronationDeg,
                    Is.EqualTo(neutral.forearmPronationDeg).Within(0.1f));
                Assert.That(mapped.jointAngles.wristFlexionDeg,
                    Is.EqualTo(requested.wristFlexionDeg).Within(0.5f));
                Assert.That(mapped.jointAngles.wristDeviationDeg,
                    Is.EqualTo(requested.wristDeviationDeg).Within(0.5f));
                Assert.That(mapped.wristOrientationResidualDeg, Is.LessThanOrEqualTo(0.15f));
                Assert.That(Mathf.Abs(mapped.wristForearmPronationAdjustmentDeg), Is.LessThan(0.5f));
                Assert.That(mapped.carryingAngleResidualDeg, Is.LessThanOrEqualTo(0.25f));
                Assert.That(mapped.forearmNonAxialResidualDeg, Is.LessThanOrEqualTo(0.25f));

                UpperLimbAnatomicalFrameSet missingHand = currentFrames;
                missingHand.schemaVersion = 2;
                missingHand.hasHandFrame = false;
                Assert.IsFalse(calibration.TryMap(missingHand, neutral, out _, out string missingHandError));
                StringAssert.Contains("hand frame is required", missingHandError);

                UpperLimbAnatomicalFrameSet pronationOnlyFrames = CreateKnownElbowMotion(
                    neutralFrames, 0f, 0f, 15f);
                Assert.IsTrue(calibration.TryMap(pronationOnlyFrames, neutral,
                    out UpperLimbAnatomicalElbowMapResult pronationOnly, out string pronationError),
                    pronationError);
                Assert.IsTrue(pronationOnly.wristMapped);
                Assert.That(pronationOnly.jointAngles.wristFlexionDeg,
                    Is.EqualTo(neutral.wristFlexionDeg).Within(0.1f));
                Assert.That(pronationOnly.jointAngles.wristDeviationDeg,
                    Is.EqualTo(neutral.wristDeviationDeg).Within(0.1f));
                Assert.That(Mathf.Abs(pronationOnly.wristForearmPronationAdjustmentDeg), Is.LessThan(0.5f));
                Assert.That(Mathf.Abs(pronationOnly.forearmPronationDeltaDeg),
                    Is.GreaterThan(5f));
            }
        }

        [Test]
        public void AnatomicalWristMapperRejectsTargetsOutsideSuppliedRom()
        {
            SeatedHandSide side = SeatedHandSide.Right;
            UpperLimbAnatomicalFrameSet neutralFrames = BuildFrames(side);
            UpperLimbArmGeometry geometry = UpperLimbArmGeometry.CreateLaboratoryDefault(
                side, new Vector3(0.2f, 1.2f, 0f));
            UpperLimbRomProfile wideRom = UpperLimbRomProfile.LabDefault;
            UpperLimbRomProfile narrowRom = wideRom;
            narrowRom.wristFlexion = new UpperLimbAngleRange(-8f, 8f);
            UpperLimbJointAngles neutral = default;
            UpperLimbJointAngles unreachable = neutral;
            unreachable.wristFlexionDeg = 36f;
            Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, neutral, wideRom,
                out UpperLimbKinematicPose neutralPose, out bool neutralClamped));
            Assert.IsFalse(neutralClamped);
            Assert.IsTrue(UpperLimbKinematics.TryForward(geometry, unreachable, wideRom,
                out UpperLimbKinematicPose unreachablePose, out bool unreachableClamped));
            Assert.IsFalse(unreachableClamped);

            UpperLimbAnatomicalFrameSet currentFrames = CreateKinematicMotion(
                neutralFrames, Quaternion.identity, Quaternion.identity,
                unreachablePose.wristRotationBody * Quaternion.Inverse(neutralPose.wristRotationBody));
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralFrames, neutral, geometry, narrowRom,
                out UpperLimbAnatomicalElbowCalibration calibration, out string calibrationError),
                calibrationError);
            Assert.IsFalse(calibration.TryMap(currentFrames, neutral,
                out _, out string mapError));
            Assert.IsTrue(mapError.Contains("outside calibrated ROM") || mapError.Contains("forearm pronation"),
                mapError);
        }

        [Test]
        public void AnatomicalElbowMapperRejectsMismatchedSourcesAndSingularFlexionAxes()
        {
            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                CreateFixture(SeatedHandSide.Right, Quaternion.identity, Vector3.zero),
                out UpperLimbAnatomicalFrameSet neutralFrames, out string neutralError), neutralError);
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralFrames, default, out UpperLimbAnatomicalElbowCalibration calibration,
                out string calibrationError), calibrationError);

            UpperLimbAnatomicalFrameSet changedSource = CreateKnownElbowMotion(
                neutralFrames, 0f, 10f, 12f);
            changedSource.sourceId = "DifferentAnatomicalSource";
            Assert.IsFalse(calibration.TryMap(changedSource, out _, out string sourceError));
            StringAssert.Contains("do not match", sourceError);

            UpperLimbAnatomicalFrameSet singular = CreateKnownElbowMotion(
                neutralFrames, 0f, 10f, 12f);
            Quaternion alignWithHinge = Quaternion.FromToRotation(
                singular.forearm.axisYBody, neutralFrames.humerus.axisZBody);
            singular.forearm = RotateFrame(singular.forearm, alignWithHinge);
            Assert.IsTrue(singular.IsValid);
            Assert.IsFalse(calibration.TryMap(singular, out _, out string singularError));
            StringAssert.Contains("singular", singularError);
        }

        [Test]
        public void SyntheticFixtureCannotClaimAnatomicalLandmarkProvenance()
        {
            UpperLimbAnatomicalLandmarkSet landmarks = CreateFixture(
                SeatedHandSide.Right, Quaternion.identity, Vector3.zero);
            Assert.IsTrue(landmarks.TryValidate(out string manualError), manualError);

            landmarks.provenance = UpperLimbAxisCalibrationProvenance.AnatomicalLandmarks;
            Assert.IsFalse(landmarks.TryValidate(out string error));
            StringAssert.Contains("Synthetic fixtures", error);
            Assert.IsFalse(UpperLimbAnatomicalFrameBuilder.TryBuild(landmarks, out _, out _));
        }

        [Test]
        public void RejectsDuplicateLandmarksDegenerateAxesAndInvalidSourceTransforms()
        {
            UpperLimbAnatomicalLandmarkSet duplicate = CreateFixture(
                SeatedHandSide.Right, Quaternion.identity, Vector3.zero);
            Array.Resize(ref duplicate.landmarks, duplicate.landmarks.Length + 1);
            duplicate.landmarks[duplicate.landmarks.Length - 1] = duplicate.landmarks[0];
            Assert.IsFalse(duplicate.TryValidate(out string duplicateError));
            StringAssert.Contains("occurs more than once", duplicateError);

            UpperLimbAnatomicalLandmarkSet collinear = CreateFixture(
                SeatedHandSide.Right, Quaternion.identity, Vector3.zero);
            SetPosition(collinear, UpperLimbAnatomicalLandmarkId.AC,
                GetPosition(collinear, UpperLimbAnatomicalLandmarkId.SC));
            Assert.IsFalse(UpperLimbAnatomicalFrameBuilder.TryBuild(
                collinear, out _, out string geometryError));
            StringAssert.Contains("Clavicle", geometryError);

            UpperLimbAnatomicalLandmarkSet invalidTransform = CreateFixture(
                SeatedHandSide.Right, Quaternion.identity, Vector3.zero);
            invalidTransform.sourceToBodyRotation = new Quaternion(0f, 0f, 0f, 0f);
            Assert.IsFalse(invalidTransform.TryValidate(out string transformError));
            StringAssert.Contains("rigid transform", transformError);
        }

        static UpperLimbAnatomicalLandmarkSet CreateFixture(
            SeatedHandSide side, Quaternion sourceToBody, Vector3 sourceOriginBodyM)
        {
            return CreateFixture(side, sourceToBody, sourceOriginBodyM, Quaternion.identity);
        }

        static UpperLimbAnatomicalFrameSet BuildFrames(SeatedHandSide side)
        {
            UpperLimbAnatomicalLandmarkSet landmarks = CreateFixture(
                side, Quaternion.identity, Vector3.zero);
            if (!UpperLimbAnatomicalFrameBuilder.TryBuild(
                    landmarks, out UpperLimbAnatomicalFrameSet frames, out string error))
                Assert.Fail(error);
            return frames;
        }

        static UpperLimbAnatomicalFrameSet CreateSegmentMotion(
            UpperLimbAnatomicalFrameSet neutralFrames,
            Quaternion humerusRotation,
            Quaternion thoraxRotation)
        {
            return new UpperLimbAnatomicalFrameSet
            {
                schemaVersion = neutralFrames.schemaVersion,
                side = neutralFrames.side,
                calibrationId = neutralFrames.calibrationId,
                sourceId = neutralFrames.sourceId,
                sourceFrameId = neutralFrames.sourceFrameId,
                calibrationPoseId = neutralFrames.calibrationPoseId,
                evidenceReference = neutralFrames.evidenceReference,
                provenance = neutralFrames.provenance,
                syntheticFixture = neutralFrames.syntheticFixture,
                humerusForearmReferenceAngleDeg = neutralFrames.humerusForearmReferenceAngleDeg,
                thorax = RotateFrame(neutralFrames.thorax, thoraxRotation),
                clavicle = neutralFrames.clavicle,
                scapula = neutralFrames.scapula,
                humerusOption1 = RotateFrame(neutralFrames.humerusOption1, humerusRotation),
                humerus = RotateFrame(neutralFrames.humerus, humerusRotation),
                forearm = RotateFrame(neutralFrames.forearm, humerusRotation),
                hasHandFrame = neutralFrames.hasHandFrame,
                hand = RotateFrame(neutralFrames.hand, humerusRotation)
            };
        }

        static UpperLimbAnatomicalFrameSet CreateKinematicMotion(
            UpperLimbAnatomicalFrameSet neutralFrames,
            Quaternion humerusRotation,
            Quaternion forearmRotation,
            Quaternion handRotation)
        {
            return new UpperLimbAnatomicalFrameSet
            {
                schemaVersion = neutralFrames.schemaVersion,
                side = neutralFrames.side,
                calibrationId = neutralFrames.calibrationId,
                sourceId = neutralFrames.sourceId,
                sourceFrameId = neutralFrames.sourceFrameId,
                calibrationPoseId = neutralFrames.calibrationPoseId,
                evidenceReference = neutralFrames.evidenceReference,
                provenance = neutralFrames.provenance,
                syntheticFixture = neutralFrames.syntheticFixture,
                humerusForearmReferenceAngleDeg = neutralFrames.humerusForearmReferenceAngleDeg,
                thorax = neutralFrames.thorax,
                clavicle = neutralFrames.clavicle,
                scapula = neutralFrames.scapula,
                humerusOption1 = RotateFrame(neutralFrames.humerusOption1, humerusRotation),
                humerus = RotateFrame(neutralFrames.humerus, humerusRotation),
                forearm = RotateFrame(neutralFrames.forearm, forearmRotation),
                hasHandFrame = neutralFrames.hasHandFrame,
                hand = RotateFrame(neutralFrames.hand, handRotation)
            };
        }

        static UpperLimbAnatomicalFrameSet CreateKnownElbowMotion(
            UpperLimbAnatomicalFrameSet neutralFrames,
            float commonHumerusRotationDeg,
            float elbowFlexionDeltaDeg,
            float forearmPronationDeltaDeg)
        {
            Quaternion commonHumerusRotation = Quaternion.AngleAxis(
                commonHumerusRotationDeg, Vector3.up);
            Quaternion elbowAxisCurrentBody = commonHumerusRotation;
            Vector3 elbowFlexionAxisCurrentBody =
                elbowAxisCurrentBody * neutralFrames.humerus.axisZBody;
            Quaternion elbowFlexion = Quaternion.AngleAxis(
                elbowFlexionDeltaDeg, elbowFlexionAxisCurrentBody);
            Quaternion forearmBeforePronation = elbowFlexion * commonHumerusRotation;
            Vector3 forearmLongAxisCurrentBody =
                forearmBeforePronation * neutralFrames.forearm.axisYBody;
            Quaternion forearmPronation = Quaternion.AngleAxis(
                forearmPronationDeltaDeg, forearmLongAxisCurrentBody);
            Quaternion forearmMotion = forearmPronation * forearmBeforePronation;

            return new UpperLimbAnatomicalFrameSet
            {
                schemaVersion = neutralFrames.schemaVersion,
                side = neutralFrames.side,
                calibrationId = neutralFrames.calibrationId,
                sourceId = neutralFrames.sourceId,
                sourceFrameId = neutralFrames.sourceFrameId,
                calibrationPoseId = neutralFrames.calibrationPoseId,
                evidenceReference = neutralFrames.evidenceReference,
                provenance = neutralFrames.provenance,
                syntheticFixture = neutralFrames.syntheticFixture,
                humerusForearmReferenceAngleDeg = neutralFrames.humerusForearmReferenceAngleDeg,
                thorax = neutralFrames.thorax,
                clavicle = neutralFrames.clavicle,
                scapula = neutralFrames.scapula,
                humerusOption1 = RotateFrame(neutralFrames.humerusOption1, commonHumerusRotation),
                humerus = RotateFrame(neutralFrames.humerus, commonHumerusRotation),
                forearm = RotateFrame(neutralFrames.forearm, forearmMotion),
                hasHandFrame = neutralFrames.hasHandFrame,
                hand = RotateFrame(neutralFrames.hand, forearmMotion)
            };
        }

        static UpperLimbAnatomicalSegmentFrame RotateFrame(
            UpperLimbAnatomicalSegmentFrame frame, Quaternion rotation)
        {
            frame.axisXBody = rotation * frame.axisXBody;
            frame.axisYBody = rotation * frame.axisYBody;
            frame.axisZBody = rotation * frame.axisZBody;
            return frame;
        }

        static UpperLimbAnatomicalLandmarkSet CreateFixture(
            SeatedHandSide side, Quaternion sourceToBody, Vector3 sourceOriginBodyM,
            Quaternion limbPoseRotationBody)
        {
            Vector3[] pointsBodyM =
            {
                new Vector3(0f, 1.4f, -0.04f), // C7
                new Vector3(0f, 0.95f, -0.03f), // T8
                new Vector3(0f, 1.4f, 0.02f), // IJ
                new Vector3(0f, 0.95f, 0.01f), // PX
                new Vector3(0.04f, 1.34f, 0.01f), // SC
                new Vector3(0.16f, 1.36f, 0.03f), // AC
                new Vector3(0.06f, 1.3f, -0.04f), // TS
                new Vector3(0.07f, 1.1f, -0.06f), // AI
                new Vector3(0.17f, 1.33f, 0.02f), // AA
                new Vector3(0.19f, 1.37f, 0.04f), // GH
                new Vector3(0.27f, 1.08f, 0.06f), // EL
                new Vector3(0.23f, 1.08f, 0.06f), // EM
                new Vector3(0.28f, 1.02f, 0.11f), // RS
                new Vector3(0.24f, 1.02f, 0.1f), // US
                new Vector3(0.31f, 0.94f, 0.14f), // MC2 head center
                new Vector3(0.26f, 0.94f, 0.14f), // MC3 head center
                new Vector3(0.26f, 1.02f, 0.10f), // MC3 base midpoint
                new Vector3(0.21f, 0.94f, 0.14f) // MC5 head center
            };
            var observations = new UpperLimbAnatomicalLandmarkObservation[pointsBodyM.Length];
            Quaternion bodyToSource = Quaternion.Inverse(sourceToBody);
            for (int i = 0; i < pointsBodyM.Length; i++)
            {
                Vector3 pointBody = pointsBodyM[i];
                if (side == SeatedHandSide.Left)
                    pointBody.x = -pointBody.x;
                if (i >= (int)UpperLimbAnatomicalLandmarkId.SC)
                {
                    Vector3 pivotBodyM = new Vector3(0f, 1.3f, 0f);
                    pointBody = pivotBodyM + limbPoseRotationBody * (pointBody - pivotBodyM);
                }
                observations[i] = new UpperLimbAnatomicalLandmarkObservation
                {
                    id = (UpperLimbAnatomicalLandmarkId)i,
                    isValid = true,
                    positionSourceM = bodyToSource * (pointBody - sourceOriginBodyM)
                };
            }

            return new UpperLimbAnatomicalLandmarkSet
            {
                schemaVersion = 2,
                side = side,
                provenance = UpperLimbAxisCalibrationProvenance.ManualEdit,
                calibrationId = "B2.AnatomicalFrames.SyntheticFixture",
                sourceId = "SyntheticGeometryFixture",
                sourceFrameId = "FixtureSource/metres",
                bodyFrameConventionId = UpperLimbAnatomicalLandmarkSet.ExpectedBodyFrameConventionId,
                calibrationPoseId = "SyntheticElbowFlexionPose",
                evidenceReference = "SyntheticFixture://upper-limb-anatomical-frames",
                syntheticFixture = true,
                sourceOriginBodyM = sourceOriginBodyM,
                sourceToBodyRotation = sourceToBody,
                landmarks = observations
            };
        }

        static UpperLimbAnatomicalLandmarkSet CreateForearmReorientedFixture(
            SeatedHandSide side, float reorientationDeg)
        {
            UpperLimbAnatomicalLandmarkSet landmarks = CreateFixture(
                side, Quaternion.identity, Vector3.zero);
            Vector3 elbowCenter = (GetPosition(landmarks, UpperLimbAnatomicalLandmarkId.EL) +
                GetPosition(landmarks, UpperLimbAnatomicalLandmarkId.EM)) * 0.5f;
            Vector3 humerusLongAxis =
                (GetPosition(landmarks, UpperLimbAnatomicalLandmarkId.GH) - elbowCenter).normalized;
            Quaternion forearmReorientation = Quaternion.AngleAxis(reorientationDeg, humerusLongAxis);
            foreach (UpperLimbAnatomicalLandmarkId wristLandmark in new[]
                     { UpperLimbAnatomicalLandmarkId.RS, UpperLimbAnatomicalLandmarkId.US })
            {
                Vector3 wristLandmarkPosition = GetPosition(landmarks, wristLandmark);
                SetPosition(landmarks, wristLandmark,
                    elbowCenter + forearmReorientation * (wristLandmarkPosition - elbowCenter));
            }
            return landmarks;
        }

        static void SetPosition(UpperLimbAnatomicalLandmarkSet landmarks,
            UpperLimbAnatomicalLandmarkId id, Vector3 positionBodyM)
        {
            for (int i = 0; i < landmarks.landmarks.Length; i++)
            {
                if (landmarks.landmarks[i].id != id)
                    continue;
                UpperLimbAnatomicalLandmarkObservation observation = landmarks.landmarks[i];
                observation.positionSourceM = Quaternion.Inverse(landmarks.sourceToBodyRotation) *
                    (positionBodyM - landmarks.sourceOriginBodyM);
                landmarks.landmarks[i] = observation;
                return;
            }
        }

        static Vector3 GetPosition(UpperLimbAnatomicalLandmarkSet landmarks,
            UpperLimbAnatomicalLandmarkId id)
        {
            Assert.IsTrue(landmarks.TryGetBodyPosition(id, out Vector3 position, out string error), error);
            return position;
        }

        static void AssertFrameAxes(UpperLimbAnatomicalSegmentFrame frame)
        {
            Assert.IsTrue(frame.IsValid, frame.conventionId + " frame should be orthogonal and finite.");
            Assert.AreEqual(1f, frame.axisXBody.magnitude, 0.001f);
            Assert.AreEqual(1f, frame.axisYBody.magnitude, 0.001f);
            Assert.AreEqual(1f, frame.axisZBody.magnitude, 0.001f);
            Assert.AreEqual(0f, Vector3.Dot(frame.axisXBody, frame.axisYBody), 0.001f);
            Assert.AreEqual(0f, Vector3.Dot(frame.axisXBody, frame.axisZBody), 0.001f);
            Assert.AreEqual(0f, Vector3.Dot(frame.axisYBody, frame.axisZBody), 0.001f);
        }

        static void AssertMirrored(UpperLimbAnatomicalSegmentFrame right,
            UpperLimbAnatomicalSegmentFrame left)
        {
            AssertVector(new Vector3(-right.originBodyM.x, right.originBodyM.y, right.originBodyM.z),
                left.originBodyM);
            AssertVector(new Vector3(-right.axisXBody.x, right.axisXBody.y, right.axisXBody.z),
                left.axisXBody);
            AssertVector(new Vector3(-right.axisYBody.x, right.axisYBody.y, right.axisYBody.z),
                left.axisYBody);
            AssertVector(new Vector3(-right.axisZBody.x, right.axisZBody.y, right.axisZBody.z),
                left.axisZBody);
            Assert.AreNotEqual(right.handedness, left.handedness);
        }

        static void AssertJointAngles(
            UpperLimbJointAngles expected, UpperLimbJointAngles actual, float toleranceDeg)
        {
            for (int i = 0; i < 10; i++)
                Assert.That(actual.Get(i), Is.EqualTo(expected.Get(i)).Within(toleranceDeg),
                    "Joint channel " + i + " differs.");
        }

        static void AssertVector(Vector3 expected, Vector3 actual) =>
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(0.0001f));

        static void AssertFrameDelta(Quaternion expected,
            UpperLimbAnatomicalSegmentFrame current,
            UpperLimbAnatomicalSegmentFrame reference)
        {
            Assert.IsTrue(current.TryGetDeltaFrom(reference, out Quaternion delta, out string error), error);
            Assert.That(Quaternion.Angle(expected, delta), Is.LessThan(0.1f), current.conventionId);
        }
    }
}
