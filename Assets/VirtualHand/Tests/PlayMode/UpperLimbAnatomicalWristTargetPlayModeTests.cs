using System;
using System.Collections;
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbAnatomicalWristTargetPlayModeTests
    {
        const string BodyResource = "FirstPersonFullBody";
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string SyntheticSourceId = "B2.AnatomicalFrame.PrefabFixture";
        const float PositionToleranceM = 0.004f;
        const float RotationToleranceDeg = 0.75f;

        GameObject _bodyObject;
        GameObject _handRigObject;
        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _captureDeltaChanged = true;
            yield return null;
        }

        [UnityTest]
        public IEnumerator BilateralAnatomicalFramesDriveSavedRigThroughSharedIk()
        {
            GameObject prefab = Resources.Load<GameObject>(BodyResource);
            Assert.IsNotNull(prefab, "The saved FirstPersonFullBody resource is required.");
            _bodyObject = Object.Instantiate(prefab);
            FullBodyPoseController body = _bodyObject.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(body);
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));

            // Compose the existing router/host and install the existing bilateral
            // runtime through its production installer; the saved body prefab is
            // intentionally only the bone rig.
            _handRigObject = new GameObject("B2.AnatomicalWristTarget.TestHandRig");
            HandInputRouter router = _handRigObject.AddComponent<HandInputRouter>();
            VirtualHandHost host = _handRigObject.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            Assert.IsTrue(BilateralUpperLimbRuntimeInstaller.TryInstall(
                _bodyObject, _handRigObject, _handRigObject.transform,
                out BilateralUpperLimbController runtime, out string installError), installError);
            Assert.IsNotNull(runtime);
            // Match StreetCrossingFullBodyBinding: this clean prefab has no authored
            // torso-proxy landmarks, so the optional metric collision proxy is disabled.
            runtime.preventProxyPenetration = false;
            runtime.maximumJointSpeedDegPerSecond = 1000f;
            runtime.maximumJointAccelerationDegPerSecondSquared = 10000f;

            yield return null;
            Assert.IsTrue(runtime.IsReady, "The saved full-body prefab must initialize its existing hand/router route.");
            yield return null;

            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            UpperLimbAnatomicalFrameSet neutralLeft = BuildFrames(SeatedHandSide.Left, Vector3.zero);
            UpperLimbAnatomicalFrameSet neutralRight = BuildFrames(SeatedHandSide.Right, Vector3.zero);
            Assert.IsTrue(runtime.TryCalibrateAnatomicalWristTarget(neutralLeft, out string leftCalibrationError),
                leftCalibrationError);
            Assert.IsTrue(runtime.TryCalibrateAnatomicalWristTarget(neutralRight, out string rightCalibrationError),
                rightCalibrationError);

            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseStanding));
            Assert.IsFalse(runtime.TrySetAnatomicalWristTarget(
                neutralLeft, UpperLimbInputProvenance.KinematicInference,
                SyntheticSourceId, out _));
            StringAssert.Contains("recalibrate in the current pose", runtime.LastAdmissionError);
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));
            yield return null;
            yield return null;
            Assert.IsTrue(runtime.TryCalibrateAnatomicalWristTarget(neutralLeft,
                out leftCalibrationError), leftCalibrationError);
            Assert.IsTrue(runtime.TryCalibrateAnatomicalWristTarget(neutralRight,
                out rightCalibrationError), rightCalibrationError);

            ArmSnapshot leftNeutral = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightNeutral = CaptureArm(body, SeatedHandSide.Right);
            UpperLimbAnatomicalFrameSet leftMovedFrames = BuildFrames(
                SeatedHandSide.Left, Vector3.forward * 0.025f);
            Assert.IsTrue(runtime.TrySetAnatomicalWristTarget(
                leftMovedFrames, UpperLimbInputProvenance.KinematicInference,
                SyntheticSourceId, out UpperLimbIkResult leftResult), runtime.LastAdmissionError);
            Assert.IsTrue(leftResult.IsValid);
            Assert.That(leftResult.positionResidualM,
                Is.LessThanOrEqualTo(runtime.ikOptions.positionToleranceM + 0.0001f));

            for (int i = 0; i < 90; i++)
                yield return null;

            ArmSnapshot leftAfterLeftInput = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterLeftInput = CaptureArm(body, SeatedHandSide.Right);
            float leftArmDriftDuringLeftM = MeasurePositionDrift(leftNeutral, leftAfterLeftInput);
            float rightDriftDuringLeftM = MeasurePositionDrift(rightNeutral, rightAfterLeftInput);
            float rightRotationDriftDuringLeftDeg = MeasureRotationDrift(rightNeutral, rightAfterLeftInput);
            float leftWristResidualM = Vector3.Distance(
                body.leftWrist.position, runtime.LeftFrame.requestedWristWorldM);
            float leftWristOrientationResidualDeg = Quaternion.Angle(
                body.leftWrist.rotation, runtime.LeftFrame.requestedWristRotationWorld);
            Assert.That(leftArmDriftDuringLeftM, Is.GreaterThan(0.01f));
            Assert.That(leftWristResidualM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(leftWristOrientationResidualDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(rightDriftDuringLeftM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(rightRotationDriftDuringLeftDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));

            UpperLimbAnatomicalFrameSet rightMovedFrames = BuildFrames(
                SeatedHandSide.Right, Vector3.back * 0.025f);
            Assert.IsTrue(runtime.TrySetAnatomicalWristTarget(
                rightMovedFrames, UpperLimbInputProvenance.KinematicInference,
                SyntheticSourceId, out UpperLimbIkResult rightResult), runtime.LastAdmissionError);
            Assert.IsTrue(rightResult.IsValid);

            for (int i = 0; i < 90; i++)
                yield return null;

            ArmSnapshot leftAfterRightInput = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterRightInput = CaptureArm(body, SeatedHandSide.Right);
            float rightArmDriftDuringRightM = MeasurePositionDrift(rightAfterLeftInput, rightAfterRightInput);
            float leftDriftDuringRightM = MeasurePositionDrift(leftAfterLeftInput, leftAfterRightInput);
            float leftRotationDriftDuringRightDeg = MeasureRotationDrift(leftAfterLeftInput, leftAfterRightInput);
            float rightWristResidualM = Vector3.Distance(
                body.rightWrist.position, runtime.RightFrame.requestedWristWorldM);
            float rightWristOrientationResidualDeg = Quaternion.Angle(
                body.rightWrist.rotation, runtime.RightFrame.requestedWristRotationWorld);
            Assert.That(rightArmDriftDuringRightM, Is.GreaterThan(0.01f));
            Assert.That(rightWristResidualM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(rightWristOrientationResidualDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(leftDriftDuringRightM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(leftRotationDriftDuringRightDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));

            Assert.That(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                Is.EqualTo(leftGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.leftElbow.position, body.leftWrist.position),
                Is.EqualTo(leftGeometry.forearmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position),
                Is.EqualTo(rightGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.rightElbow.position, body.rightWrist.position),
                Is.EqualTo(rightGeometry.forearmLengthM).Within(PositionToleranceM));

            Assert.IsTrue(runtime.TryGetWristTargetInputMetadata(
                SeatedHandSide.Left, out UpperLimbInputProvenance leftProvenance, out string leftSource));
            Assert.IsTrue(runtime.TryGetWristTargetInputMetadata(
                SeatedHandSide.Right, out UpperLimbInputProvenance rightProvenance, out string rightSource));
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, leftProvenance);
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, rightProvenance);
            Assert.AreEqual(SyntheticSourceId, leftSource);
            Assert.AreEqual(SyntheticSourceId, rightSource);

            WriteEvidence(new PrefabDriveEvidence
            {
                testName = nameof(BilateralAnatomicalFramesDriveSavedRigThroughSharedIk),
                bodyPrefabPath = BodyPrefabPath,
                runtimeInstaller = nameof(BilateralUpperLimbRuntimeInstaller.TryInstall),
                syntheticFixture = true,
                inputProvenance = UpperLimbInputProvenance.KinematicInference.ToString(),
                staleAvatarPoseRejected = true,
                metricTrunkCollisionProxyEnabled = runtime.preventProxyPenetration,
                leftRequestedWristBodyM = leftResult.requestedWristBodyM,
                rightRequestedWristBodyM = rightResult.requestedWristBodyM,
                leftPositionResidualM = leftResult.positionResidualM,
                rightPositionResidualM = rightResult.positionResidualM,
                leftRotationResidualDeg = leftResult.orientationResidualDeg,
                rightRotationResidualDeg = rightResult.orientationResidualDeg,
                leftArmDriftDuringLeftInputM = leftArmDriftDuringLeftM,
                leftWristActualResidualM = leftWristResidualM,
                leftWristActualOrientationResidualDeg = leftWristOrientationResidualDeg,
                rightDriftDuringLeftInputM = rightDriftDuringLeftM,
                rightRotationDriftDuringLeftInputDeg = rightRotationDriftDuringLeftDeg,
                rightArmDriftDuringRightInputM = rightArmDriftDuringRightM,
                rightWristActualResidualM = rightWristResidualM,
                rightWristActualOrientationResidualDeg = rightWristOrientationResidualDeg,
                leftDriftDuringRightInputM = leftDriftDuringRightM,
                leftRotationDriftDuringRightInputDeg = leftRotationDriftDuringRightDeg,
                leftUpperArmLengthM = leftGeometry.upperArmLengthM,
                leftForearmLengthM = leftGeometry.forearmLengthM,
                rightUpperArmLengthM = rightGeometry.upperArmLengthM,
                rightForearmLengthM = rightGeometry.forearmLengthM,
                leftFinalWristWorld = body.leftWrist.position,
                rightFinalWristWorld = body.rightWrist.position
            });
        }

        [UnityTest]
        public IEnumerator AnatomicalElbowJcsDrivesSavedBilateralRigThroughJointInputFrames()
        {
            GameObject prefab = Resources.Load<GameObject>(BodyResource);
            Assert.IsNotNull(prefab, "The saved FirstPersonFullBody resource is required.");
            _bodyObject = Object.Instantiate(prefab);
            FullBodyPoseController body = _bodyObject.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(body);
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));

            _handRigObject = new GameObject("B2.AnatomicalElbowJcs.TestHandRig");
            HandInputRouter router = _handRigObject.AddComponent<HandInputRouter>();
            VirtualHandHost host = _handRigObject.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            Assert.IsTrue(BilateralUpperLimbRuntimeInstaller.TryInstall(
                _bodyObject, _handRigObject, _handRigObject.transform,
                out BilateralUpperLimbController runtime, out string installError), installError);
            Assert.IsNotNull(runtime);
            runtime.preventProxyPenetration = false;
            runtime.maximumJointSpeedDegPerSecond = 1000f;
            runtime.maximumJointAccelerationDegPerSecondSquared = 10000f;

            yield return null;
            Assert.IsTrue(runtime.IsReady, "The saved full-body prefab must initialize the production runtime.");
            yield return null;

            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            UpperLimbAnatomicalFrameSet neutralLeft = BuildFrames(SeatedHandSide.Left, Vector3.zero);
            UpperLimbAnatomicalFrameSet neutralRight = BuildFrames(SeatedHandSide.Right, Vector3.zero);
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralLeft, runtime.LeftCurrent,
                out UpperLimbAnatomicalElbowCalibration leftCalibration, out string leftCalibrationError),
                leftCalibrationError);
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralRight, runtime.RightCurrent,
                out UpperLimbAnatomicalElbowCalibration rightCalibration, out string rightCalibrationError),
                rightCalibrationError);

            const float elbowFlexionDeltaDeg = 24f;
            const float anatomicalPronationDeltaDeg = 28f;
            UpperLimbAnatomicalFrameSet leftFlexionOnlyFrames = CreateKnownElbowMotion(
                neutralLeft, elbowFlexionDeltaDeg, 0f);
            UpperLimbAnatomicalFrameSet rightFlexionOnlyFrames = CreateKnownElbowMotion(
                neutralRight, elbowFlexionDeltaDeg, 0f);
            UpperLimbAnatomicalFrameSet leftMovedFrames = CreateKnownElbowMotion(
                neutralLeft, elbowFlexionDeltaDeg, anatomicalPronationDeltaDeg);
            UpperLimbAnatomicalFrameSet rightMovedFrames = CreateKnownElbowMotion(
                neutralRight, elbowFlexionDeltaDeg, anatomicalPronationDeltaDeg);
            Assert.IsTrue(leftCalibration.TryCreateJointInputFrame(
                leftFlexionOnlyFrames, 1, 1, 1d, "SyntheticAnatomicalClock",
                out UpperLimbJointInputFrame leftFlexionOnlyInput,
                out UpperLimbAnatomicalElbowMapResult leftFlexionOnlyMapped,
                out string leftFlexionOnlyMapError), leftFlexionOnlyMapError);
            Assert.IsTrue(leftCalibration.TryCreateJointInputFrame(
                leftMovedFrames, 1, 2, 2d, "SyntheticAnatomicalClock",
                out UpperLimbJointInputFrame leftInput,
                out UpperLimbAnatomicalElbowMapResult leftMapped, out string leftMapError), leftMapError);
            Assert.IsTrue(rightCalibration.TryCreateJointInputFrame(
                rightFlexionOnlyFrames, 1, 1, 1d, "SyntheticAnatomicalClock",
                out UpperLimbJointInputFrame rightFlexionOnlyInput,
                out UpperLimbAnatomicalElbowMapResult rightFlexionOnlyMapped,
                out string rightFlexionOnlyMapError), rightFlexionOnlyMapError);
            Assert.IsTrue(rightCalibration.TryCreateJointInputFrame(
                rightMovedFrames, 1, 2, 2d, "SyntheticAnatomicalClock",
                out UpperLimbJointInputFrame rightInput,
                out UpperLimbAnatomicalElbowMapResult rightMapped, out string rightMapError), rightMapError);

            ArmSnapshot leftNeutral = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightNeutral = CaptureArm(body, SeatedHandSide.Right);
            Assert.IsTrue(runtime.TrySetJointInputFrame(
                leftFlexionOnlyInput, 5d, out UpperLimbJointAngles leftFlexionOnlyAccepted,
                out bool leftFlexionOnlyClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(leftFlexionOnlyClamped,
                "The synthetic test target is expected to remain inside the configured model limits.");
            AssertJointAngle(leftFlexionOnlyMapped.jointAngles, leftFlexionOnlyAccepted, 0.001f);

            for (int i = 0; i < 90; i++)
                yield return null;

            ArmSnapshot leftAfterFlexionOnly = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterLeftFlexion = CaptureArm(body, SeatedHandSide.Right);
            Vector3 leftForearmAxisBeforePronationWorld = body.leftElbow.TransformDirection(
                leftGeometry.forearmLongAxisLocal).normalized;
            Assert.That(MeasurePositionDrift(leftNeutral, leftAfterFlexionOnly), Is.GreaterThan(0.01f));
            Assert.That(MeasurePositionDrift(rightNeutral, rightAfterLeftFlexion),
                Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(MeasureRotationDrift(rightNeutral, rightAfterLeftFlexion),
                Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(runtime.LeftCurrent.elbowFlexionDeg,
                Is.EqualTo(leftFlexionOnlyMapped.jointAngles.elbowFlexionDeg).Within(0.2f));
            Assert.That(runtime.LeftCurrent.forearmPronationDeg,
                Is.EqualTo(leftFlexionOnlyMapped.jointAngles.forearmPronationDeg).Within(0.2f));

            Assert.IsTrue(runtime.TrySetJointInputFrame(
                leftInput, 5d, out UpperLimbJointAngles leftAccepted, out bool leftClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(leftClamped);
            AssertJointAngle(leftMapped.jointAngles, leftAccepted, 0.001f);

            for (int i = 0; i < 90; i++)
                yield return null;

            ArmSnapshot leftAfterLeftInput = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterLeftInput = CaptureArm(body, SeatedHandSide.Right);
            float leftWristTwistDeg = MeasureSignedWristTwistDeg(
                leftAfterFlexionOnly.wristRotation, leftAfterLeftInput.wristRotation,
                leftForearmAxisBeforePronationWorld);
            float leftMovementDuringLeftInputM = MeasurePositionDrift(leftNeutral, leftAfterLeftInput);
            float rightDriftDuringLeftInputM = MeasurePositionDrift(rightNeutral, rightAfterLeftInput);
            float rightRotationDriftDuringLeftInputDeg = MeasureRotationDrift(rightNeutral, rightAfterLeftInput);
            float leftUpperLengthM = Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position);
            float leftForearmLengthM = Vector3.Distance(body.leftElbow.position, body.leftWrist.position);
            Assert.That(leftMovementDuringLeftInputM, Is.GreaterThan(0.01f));
            Assert.That(Mathf.Abs(leftWristTwistDeg), Is.EqualTo(anatomicalPronationDeltaDeg).Within(0.75f));
            Assert.That(leftWristTwistDeg,
                Is.EqualTo(leftMapped.runtimeForearmPronationDeltaDeg * -1f).Within(0.75f),
                "The saved left wrist bone must twist with the existing FK side convention.");
            Assert.That(rightDriftDuringLeftInputM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(rightRotationDriftDuringLeftInputDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(runtime.LeftCurrent.elbowFlexionDeg,
                Is.EqualTo(leftMapped.jointAngles.elbowFlexionDeg).Within(0.2f));
            Assert.That(runtime.LeftCurrent.forearmPronationDeg,
                Is.EqualTo(leftMapped.jointAngles.forearmPronationDeg).Within(0.2f));
            Assert.That(leftUpperLengthM, Is.EqualTo(leftGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(leftForearmLengthM, Is.EqualTo(leftGeometry.forearmLengthM).Within(PositionToleranceM));

            Assert.IsTrue(runtime.TrySetJointInputFrame(
                rightFlexionOnlyInput, 5d, out UpperLimbJointAngles rightFlexionOnlyAccepted,
                out bool rightFlexionOnlyClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(rightFlexionOnlyClamped);
            AssertJointAngle(rightFlexionOnlyMapped.jointAngles, rightFlexionOnlyAccepted, 0.001f);

            for (int i = 0; i < 90; i++)
                yield return null;

            ArmSnapshot leftAfterRightFlexion = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterFlexionOnly = CaptureArm(body, SeatedHandSide.Right);
            Vector3 rightForearmAxisBeforePronationWorld = body.rightElbow.TransformDirection(
                rightGeometry.forearmLongAxisLocal).normalized;
            Assert.That(MeasurePositionDrift(leftAfterLeftInput, leftAfterRightFlexion),
                Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(MeasureRotationDrift(leftAfterLeftInput, leftAfterRightFlexion),
                Is.LessThanOrEqualTo(RotationToleranceDeg));

            Assert.IsTrue(runtime.TrySetJointInputFrame(
                rightInput, 5d, out UpperLimbJointAngles rightAccepted, out bool rightClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(rightClamped);
            AssertJointAngle(rightMapped.jointAngles, rightAccepted, 0.001f);

            for (int i = 0; i < 90; i++)
                yield return null;

            ArmSnapshot leftAfterRightInput = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterRightInput = CaptureArm(body, SeatedHandSide.Right);
            float rightWristTwistDeg = MeasureSignedWristTwistDeg(
                rightAfterFlexionOnly.wristRotation, rightAfterRightInput.wristRotation,
                rightForearmAxisBeforePronationWorld);
            float rightMovementDuringRightInputM = MeasurePositionDrift(rightNeutral, rightAfterRightInput);
            float leftDriftDuringRightInputM = MeasurePositionDrift(leftAfterLeftInput, leftAfterRightInput);
            float leftRotationDriftDuringRightInputDeg = MeasureRotationDrift(leftAfterLeftInput, leftAfterRightInput);
            float rightUpperLengthM = Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position);
            float rightForearmLengthM = Vector3.Distance(body.rightElbow.position, body.rightWrist.position);
            Assert.That(rightMovementDuringRightInputM, Is.GreaterThan(0.01f));
            Assert.That(Mathf.Abs(rightWristTwistDeg), Is.EqualTo(anatomicalPronationDeltaDeg).Within(0.75f));
            Assert.That(rightWristTwistDeg,
                Is.EqualTo(rightMapped.runtimeForearmPronationDeltaDeg).Within(0.75f),
                "The saved right wrist bone must twist with the existing FK side convention.");
            Assert.That(leftDriftDuringRightInputM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(leftRotationDriftDuringRightInputDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(runtime.RightCurrent.elbowFlexionDeg,
                Is.EqualTo(rightMapped.jointAngles.elbowFlexionDeg).Within(0.2f));
            Assert.That(runtime.RightCurrent.forearmPronationDeg,
                Is.EqualTo(rightMapped.jointAngles.forearmPronationDeg).Within(0.2f));
            Assert.That(rightUpperLengthM, Is.EqualTo(rightGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(rightForearmLengthM, Is.EqualTo(rightGeometry.forearmLengthM).Within(PositionToleranceM));

            Assert.IsTrue(runtime.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame leftMotion));
            Assert.IsTrue(runtime.TryGetMotionFrame(SeatedHandSide.Right, out UpperLimbMotionFrame rightMotion));
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, leftMotion.provenance);
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, rightMotion.provenance);
            Assert.AreEqual(SyntheticSourceId, leftMotion.sourceId);
            Assert.AreEqual(SyntheticSourceId, rightMotion.sourceId);

            WriteAnatomicalJcsEvidence(new AnatomicalJcsEvidence
            {
                testName = nameof(AnatomicalElbowJcsDrivesSavedBilateralRigThroughJointInputFrames),
                bodyPrefabPath = BodyPrefabPath,
                runtimeInstaller = nameof(BilateralUpperLimbRuntimeInstaller.TryInstall),
                syntheticFixture = true,
                inputProvenance = UpperLimbInputProvenance.KinematicInference.ToString(),
                metricTrunkCollisionProxyEnabled = runtime.preventProxyPenetration,
                sourceId = SyntheticSourceId,
                sourceClockId = leftMotion.sourceClockId,
                anatomicalElbowFlexionDeltaDeg = elbowFlexionDeltaDeg,
                anatomicalPronationDeltaDeg = anatomicalPronationDeltaDeg,
                leftRuntimePronationDeltaDeg = leftMapped.runtimeForearmPronationDeltaDeg,
                rightRuntimePronationDeltaDeg = rightMapped.runtimeForearmPronationDeltaDeg,
                leftElbowFlexionTargetDeg = leftMapped.jointAngles.elbowFlexionDeg,
                leftElbowFlexionActualDeg = runtime.LeftCurrent.elbowFlexionDeg,
                rightElbowFlexionTargetDeg = rightMapped.jointAngles.elbowFlexionDeg,
                rightElbowFlexionActualDeg = runtime.RightCurrent.elbowFlexionDeg,
                leftPronationTargetDeg = leftMapped.jointAngles.forearmPronationDeg,
                leftPronationActualDeg = runtime.LeftCurrent.forearmPronationDeg,
                leftMeasuredWristTwistDeg = leftWristTwistDeg,
                rightPronationTargetDeg = rightMapped.jointAngles.forearmPronationDeg,
                rightPronationActualDeg = runtime.RightCurrent.forearmPronationDeg,
                rightMeasuredWristTwistDeg = rightWristTwistDeg,
                leftMovingArmDisplacementM = leftMovementDuringLeftInputM,
                rightOppositeSideDriftDuringLeftInputM = rightDriftDuringLeftInputM,
                rightOppositeSideRotationDriftDuringLeftInputDeg = rightRotationDriftDuringLeftInputDeg,
                rightMovingArmDisplacementM = rightMovementDuringRightInputM,
                leftOppositeSideDriftDuringRightInputM = leftDriftDuringRightInputM,
                leftOppositeSideRotationDriftDuringRightInputDeg = leftRotationDriftDuringRightInputDeg,
                leftUpperArmLengthM = leftUpperLengthM,
                leftForearmLengthM = leftForearmLengthM,
                rightUpperArmLengthM = rightUpperLengthM,
                rightForearmLengthM = rightForearmLengthM
            });
        }

        [UnityTest]
        public IEnumerator AnatomicalShoulderChannelsDriveSavedBilateralRigThroughJointInputFrames()
        {
            GameObject prefab = Resources.Load<GameObject>(BodyResource);
            Assert.IsNotNull(prefab, "The saved FirstPersonFullBody resource is required.");
            _bodyObject = Object.Instantiate(prefab);
            FullBodyPoseController body = _bodyObject.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(body);
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));

            _handRigObject = new GameObject("B2.AnatomicalShoulder.TestHandRig");
            HandInputRouter router = _handRigObject.AddComponent<HandInputRouter>();
            VirtualHandHost host = _handRigObject.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            Assert.IsTrue(BilateralUpperLimbRuntimeInstaller.TryInstall(
                _bodyObject, _handRigObject, _handRigObject.transform,
                out BilateralUpperLimbController runtime, out string installError), installError);
            Assert.IsNotNull(runtime);
            runtime.preventProxyPenetration = false;
            runtime.maximumJointSpeedDegPerSecond = 1000f;
            runtime.maximumJointAccelerationDegPerSecondSquared = 10000f;
            yield return null;
            yield return null;
            Assert.IsTrue(runtime.IsReady);

            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            UpperLimbRomProfile rom = runtime.romProfile;
            UpperLimbAnatomicalFrameSet neutralLeftFrames = BuildFrames(SeatedHandSide.Left, Vector3.zero);
            UpperLimbAnatomicalFrameSet neutralRightFrames = BuildFrames(SeatedHandSide.Right, Vector3.zero);
            UpperLimbJointAngles leftNeutralJoints = runtime.LeftCurrent;
            UpperLimbJointAngles rightNeutralJoints = runtime.RightCurrent;
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralLeftFrames, leftNeutralJoints, leftGeometry, rom,
                out UpperLimbAnatomicalElbowCalibration leftCalibration, out string leftCalibrationError),
                leftCalibrationError);
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralRightFrames, rightNeutralJoints, rightGeometry, rom,
                out UpperLimbAnatomicalElbowCalibration rightCalibration, out string rightCalibrationError),
                rightCalibrationError);

            UpperLimbJointAngles leftRequested = leftNeutralJoints;
            leftRequested.shoulderFlexionDeg = Mathf.Clamp(leftRequested.shoulderFlexionDeg + 27f,
                rom.shoulderFlexion.minDeg, rom.shoulderFlexion.maxDeg);
            leftRequested.shoulderAbductionDeg = Mathf.Clamp(leftRequested.shoulderAbductionDeg + 19f,
                rom.shoulderAbduction.minDeg, rom.shoulderAbduction.maxDeg);
            leftRequested.shoulderRotationDeg = Mathf.Clamp(leftRequested.shoulderRotationDeg - 13f,
                rom.shoulderRotation.minDeg, rom.shoulderRotation.maxDeg);
            Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry, leftNeutralJoints, rom,
                out UpperLimbKinematicPose leftNeutralPose, out bool leftNeutralClamped));
            Assert.IsFalse(leftNeutralClamped);
            Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry, leftRequested, rom,
                out UpperLimbKinematicPose leftRequestedPose, out bool leftRequestedClamped));
            Assert.IsFalse(leftRequestedClamped);
            Quaternion leftShoulderDelta = leftRequestedPose.upperArmRotationBody *
                Quaternion.Inverse(leftNeutralPose.upperArmRotationBody);
            UpperLimbAnatomicalFrameSet leftMovedFrames = CreateSegmentMotion(
                neutralLeftFrames, leftShoulderDelta, Quaternion.identity);
            Assert.IsTrue(leftCalibration.TryCreateJointInputFrame(
                leftMovedFrames, 1, 1, 1.25d, "SyntheticShoulderClock",
                out UpperLimbJointInputFrame leftInput,
                out UpperLimbAnatomicalElbowMapResult leftMapped, out string leftMapError), leftMapError);
            Assert.IsTrue(leftMapped.shoulderMapped);
            Assert.That(leftMapped.shoulderOrientationResidualDeg, Is.LessThanOrEqualTo(0.25f));
            Assert.That(leftMapped.jointAngles.shoulderFlexionDeg,
                Is.EqualTo(leftRequested.shoulderFlexionDeg).Within(0.5f));
            Assert.That(leftMapped.jointAngles.shoulderAbductionDeg,
                Is.EqualTo(leftRequested.shoulderAbductionDeg).Within(0.5f));
            Assert.That(leftMapped.jointAngles.shoulderRotationDeg,
                Is.EqualTo(leftRequested.shoulderRotationDeg).Within(0.5f));

            UpperLimbJointAngles rightRequested = rightNeutralJoints;
            rightRequested.shoulderFlexionDeg = Mathf.Clamp(rightRequested.shoulderFlexionDeg + 21f,
                rom.shoulderFlexion.minDeg, rom.shoulderFlexion.maxDeg);
            rightRequested.shoulderAbductionDeg = Mathf.Clamp(rightRequested.shoulderAbductionDeg + 16f,
                rom.shoulderAbduction.minDeg, rom.shoulderAbduction.maxDeg);
            rightRequested.shoulderRotationDeg = Mathf.Clamp(rightRequested.shoulderRotationDeg - 11f,
                rom.shoulderRotation.minDeg, rom.shoulderRotation.maxDeg);
            Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry, rightNeutralJoints, rom,
                out UpperLimbKinematicPose rightNeutralPose, out bool rightNeutralClamped));
            Assert.IsFalse(rightNeutralClamped);
            Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry, rightRequested, rom,
                out UpperLimbKinematicPose rightRequestedPose, out bool rightRequestedClamped));
            Assert.IsFalse(rightRequestedClamped);
            Quaternion rightShoulderDelta = rightRequestedPose.upperArmRotationBody *
                Quaternion.Inverse(rightNeutralPose.upperArmRotationBody);
            UpperLimbAnatomicalFrameSet rightMovedFrames = CreateSegmentMotion(
                neutralRightFrames, rightShoulderDelta, Quaternion.identity);
            Assert.IsTrue(rightCalibration.TryCreateJointInputFrame(
                rightMovedFrames, 1, 1, 1.25d, "SyntheticShoulderClock",
                out UpperLimbJointInputFrame rightInput,
                out UpperLimbAnatomicalElbowMapResult rightMapped, out string rightMapError), rightMapError);
            Assert.IsTrue(rightMapped.shoulderMapped);

            ArmSnapshot leftBefore = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightBefore = CaptureArm(body, SeatedHandSide.Right);
            Assert.IsTrue(runtime.TrySetJointInputFrame(
                leftInput, 5d, out UpperLimbJointAngles leftAccepted, out bool leftClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(leftClamped);

            // Feed a second nearby sample using the controller's previous accepted
            // state as the shoulder inverse-fit seed, then verify the same saved
            // rig receives that continuous update through its production route.
            UpperLimbJointAngles leftNextRequested = leftRequested;
            leftNextRequested.shoulderFlexionDeg = Mathf.Clamp(leftNextRequested.shoulderFlexionDeg + 2.5f,
                rom.shoulderFlexion.minDeg, rom.shoulderFlexion.maxDeg);
            leftNextRequested.shoulderAbductionDeg = Mathf.Clamp(leftNextRequested.shoulderAbductionDeg + 1.5f,
                rom.shoulderAbduction.minDeg, rom.shoulderAbduction.maxDeg);
            leftNextRequested.shoulderRotationDeg = Mathf.Clamp(leftNextRequested.shoulderRotationDeg - 1.5f,
                rom.shoulderRotation.minDeg, rom.shoulderRotation.maxDeg);
            Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry, leftNextRequested, rom,
                out UpperLimbKinematicPose leftNextPose, out bool leftNextClamped));
            Assert.IsFalse(leftNextClamped);
            leftShoulderDelta = leftNextPose.upperArmRotationBody *
                Quaternion.Inverse(leftNeutralPose.upperArmRotationBody);
            UpperLimbAnatomicalFrameSet leftNextFrames = CreateSegmentMotion(
                neutralLeftFrames, leftShoulderDelta, Quaternion.identity);
            Assert.IsTrue(leftCalibration.TryCreateJointInputFrame(
                leftNextFrames, leftAccepted, 1, 2, 1.5d, "SyntheticShoulderClock",
                out leftInput, out leftMapped, out string leftNextMapError), leftNextMapError);
            Assert.AreEqual(2, leftInput.revision);
            Assert.That(leftMapped.shoulderSeedDeltaDeg, Is.LessThan(4f));
            Assert.That(leftMapped.jointAngles.shoulderFlexionDeg,
                Is.EqualTo(leftNextRequested.shoulderFlexionDeg).Within(0.5f));
            Assert.IsTrue(runtime.TrySetJointInputFrame(
                leftInput, 5d, out UpperLimbJointAngles leftNextAccepted, out bool leftNextInputClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(leftNextInputClamped);
            for (int i = 0; i < 90; i++)
                yield return null;
            ArmSnapshot leftAfterLeftInput = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterLeftInput = CaptureArm(body, SeatedHandSide.Right);
            Transform anatomicalBodySpace = body.bodySpace ? body.bodySpace : body.transform;
            float leftActualRotationResidualDeg = Quaternion.Angle(
                leftAfterLeftInput.upperRotation * Quaternion.Inverse(leftBefore.upperRotation),
                anatomicalBodySpace.rotation * leftShoulderDelta * Quaternion.Inverse(anatomicalBodySpace.rotation));
            float rightDriftDuringLeftM = MeasurePositionDrift(rightBefore, rightAfterLeftInput);
            float rightRotationDriftDuringLeftDeg = MeasureRotationDrift(rightBefore, rightAfterLeftInput);
            Assert.That(MeasurePositionDrift(leftBefore, leftAfterLeftInput), Is.GreaterThan(0.01f));
            Assert.That(leftActualRotationResidualDeg, Is.LessThanOrEqualTo(3f));
            Assert.That(rightDriftDuringLeftM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(rightRotationDriftDuringLeftDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(leftNextAccepted.shoulderFlexionDeg,
                Is.EqualTo(leftMapped.jointAngles.shoulderFlexionDeg).Within(0.5f));

            Assert.IsTrue(runtime.TrySetJointInputFrame(
                rightInput, 5d, out UpperLimbJointAngles rightAccepted, out bool rightClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(rightClamped);
            for (int i = 0; i < 90; i++)
                yield return null;
            ArmSnapshot leftAfterRightInput = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterRightInput = CaptureArm(body, SeatedHandSide.Right);
            float leftDriftDuringRightM = MeasurePositionDrift(leftAfterLeftInput, leftAfterRightInput);
            float leftRotationDriftDuringRightDeg = MeasureRotationDrift(leftAfterLeftInput, leftAfterRightInput);
            float rightActualRotationResidualDeg = Quaternion.Angle(
                rightAfterRightInput.upperRotation * Quaternion.Inverse(rightBefore.upperRotation),
                anatomicalBodySpace.rotation * rightShoulderDelta * Quaternion.Inverse(anatomicalBodySpace.rotation));
            Assert.That(MeasurePositionDrift(rightBefore, rightAfterRightInput), Is.GreaterThan(0.01f));
            Assert.That(rightActualRotationResidualDeg, Is.LessThanOrEqualTo(3f));
            Assert.That(leftDriftDuringRightM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(leftRotationDriftDuringRightDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(rightAccepted.shoulderAbductionDeg,
                Is.EqualTo(rightMapped.jointAngles.shoulderAbductionDeg).Within(0.5f));
            Assert.That(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                Is.EqualTo(leftGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.leftElbow.position, body.leftWrist.position),
                Is.EqualTo(leftGeometry.forearmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position),
                Is.EqualTo(rightGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.rightElbow.position, body.rightWrist.position),
                Is.EqualTo(rightGeometry.forearmLengthM).Within(PositionToleranceM));
            Assert.IsTrue(runtime.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame leftMotion));
            Assert.IsTrue(runtime.TryGetMotionFrame(SeatedHandSide.Right, out UpperLimbMotionFrame rightMotion));
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, leftMotion.provenance);
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, rightMotion.provenance);
            Assert.AreEqual(SyntheticSourceId, leftMotion.sourceId);
            Assert.AreEqual(SyntheticSourceId, rightMotion.sourceId);

            const string shoulderScreenshotPath = "evidence/B2/anatomical-frames/shoulder-rig-runtime.png";
            CaptureShoulderRigImage(body, shoulderScreenshotPath);
            WriteShoulderEvidence(new ShoulderDriveEvidence
            {
                testName = nameof(AnatomicalShoulderChannelsDriveSavedBilateralRigThroughJointInputFrames),
                bodyPrefabPath = BodyPrefabPath,
                runtimeInstaller = nameof(BilateralUpperLimbRuntimeInstaller.TryInstall),
                runtimeScreenshotPath = shoulderScreenshotPath,
                syntheticFixture = true,
                inputProvenance = UpperLimbInputProvenance.KinematicInference.ToString(),
                sourceId = SyntheticSourceId,
                leftOrientationResidualDeg = leftMapped.shoulderOrientationResidualDeg,
                rightOrientationResidualDeg = rightMapped.shoulderOrientationResidualDeg,
                leftActualUpperRotationResidualDeg = leftActualRotationResidualDeg,
                rightActualUpperRotationResidualDeg = rightActualRotationResidualDeg,
                leftJacobianRankMetric = leftMapped.shoulderJacobianRankMetric,
                rightJacobianRankMetric = rightMapped.shoulderJacobianRankMetric,
                leftShoulderSeedDeltaDeg = leftMapped.shoulderSeedDeltaDeg,
                rightShoulderSeedDeltaDeg = rightMapped.shoulderSeedDeltaDeg,
                leftSolverIterations = leftMapped.shoulderSolverIterations,
                rightSolverIterations = rightMapped.shoulderSolverIterations,
                leftMovingArmDisplacementM = MeasurePositionDrift(leftBefore, leftAfterLeftInput),
                rightOppositeSideDriftDuringLeftInputM = rightDriftDuringLeftM,
                rightMovingArmDisplacementM = MeasurePositionDrift(rightBefore, rightAfterRightInput),
                leftOppositeSideDriftDuringRightInputM = leftDriftDuringRightM,
                leftUpperArmLengthM = Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                leftForearmLengthM = Vector3.Distance(body.leftElbow.position, body.leftWrist.position),
                rightUpperArmLengthM = Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position),
                rightForearmLengthM = Vector3.Distance(body.rightElbow.position, body.rightWrist.position)
            });
        }

        [UnityTest]
        public IEnumerator AnatomicalWristChannelsDriveSavedBilateralRigThroughJointInputFrames()
        {
            GameObject prefab = Resources.Load<GameObject>(BodyResource);
            Assert.IsNotNull(prefab, "The saved FirstPersonFullBody resource is required.");
            _bodyObject = Object.Instantiate(prefab);
            FullBodyPoseController body = _bodyObject.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(body);
            Assert.IsTrue(body.ApplyPose(FullBodyPoseController.PoseNaturalSeated));

            _handRigObject = new GameObject("B2.AnatomicalWrist.TestHandRig");
            HandInputRouter router = _handRigObject.AddComponent<HandInputRouter>();
            VirtualHandHost host = _handRigObject.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            Assert.IsTrue(BilateralUpperLimbRuntimeInstaller.TryInstall(
                _bodyObject, _handRigObject, _handRigObject.transform,
                out BilateralUpperLimbController runtime, out string installError), installError);
            Assert.IsNotNull(runtime);
            runtime.preventProxyPenetration = false;
            runtime.maximumJointSpeedDegPerSecond = 1000f;
            runtime.maximumJointAccelerationDegPerSecondSquared = 10000f;
            yield return null;
            yield return null;
            Assert.IsTrue(runtime.IsReady);

            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            UpperLimbRomProfile rom = runtime.romProfile;
            UpperLimbAnatomicalFrameSet neutralLeftFrames = BuildFrames(SeatedHandSide.Left, Vector3.zero);
            UpperLimbAnatomicalFrameSet neutralRightFrames = BuildFrames(SeatedHandSide.Right, Vector3.zero);
            UpperLimbJointAngles leftNeutral = runtime.LeftCurrent;
            UpperLimbJointAngles rightNeutral = runtime.RightCurrent;
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralLeftFrames, leftNeutral, leftGeometry, rom,
                out UpperLimbAnatomicalElbowCalibration leftCalibration, out string leftCalibrationError),
                leftCalibrationError);
            Assert.IsTrue(UpperLimbAnatomicalElbowCalibration.TryCreate(
                neutralRightFrames, rightNeutral, rightGeometry, rom,
                out UpperLimbAnatomicalElbowCalibration rightCalibration, out string rightCalibrationError),
                rightCalibrationError);
            Assert.IsTrue(leftCalibration.hasWristCalibration);
            Assert.IsTrue(rightCalibration.hasWristCalibration);

            Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry, leftNeutral, rom,
                out UpperLimbKinematicPose leftNeutralPose, out bool leftNeutralClamped));
            Assert.IsFalse(leftNeutralClamped);
            UpperLimbJointAngles leftRequested = leftNeutral;
            leftRequested.wristFlexionDeg = Mathf.Clamp(leftRequested.wristFlexionDeg + 18f,
                rom.wristFlexion.minDeg, rom.wristFlexion.maxDeg);
            leftRequested.wristDeviationDeg = Mathf.Clamp(leftRequested.wristDeviationDeg + 9f,
                rom.wristDeviation.minDeg, rom.wristDeviation.maxDeg);
            Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry, leftRequested, rom,
                out UpperLimbKinematicPose leftRequestedPose, out bool leftRequestedClamped));
            Assert.IsFalse(leftRequestedClamped);
            UpperLimbAnatomicalFrameSet leftMovedFrames = CreateKinematicMotion(
                neutralLeftFrames,
                leftRequestedPose.upperArmRotationBody * Quaternion.Inverse(leftNeutralPose.upperArmRotationBody),
                leftRequestedPose.forearmRotationBody * Quaternion.Inverse(leftNeutralPose.forearmRotationBody),
                leftRequestedPose.wristRotationBody * Quaternion.Inverse(leftNeutralPose.wristRotationBody));
            Assert.IsTrue(leftCalibration.TryCreateJointInputFrame(
                leftMovedFrames, leftNeutral, 1, 1, 1.25d, "SyntheticWristClock",
                out UpperLimbJointInputFrame leftInput,
                out UpperLimbAnatomicalElbowMapResult leftMapped, out string leftMapError), leftMapError);
            Assert.IsTrue(leftMapped.wristMapped);
            Assert.That(leftMapped.jointAngles.wristFlexionDeg,
                Is.EqualTo(leftRequested.wristFlexionDeg).Within(0.75f));
            Assert.That(leftMapped.jointAngles.wristDeviationDeg,
                Is.EqualTo(leftRequested.wristDeviationDeg).Within(0.75f));
            Assert.That(Mathf.Abs(leftMapped.wristForearmPronationAdjustmentDeg), Is.LessThan(0.5f));
            Assert.That(leftMapped.wristOrientationResidualDeg, Is.LessThanOrEqualTo(0.5f));

            Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry, rightNeutral, rom,
                out UpperLimbKinematicPose rightNeutralPose, out bool rightNeutralClamped));
            Assert.IsFalse(rightNeutralClamped);
            UpperLimbJointAngles rightRequested = rightNeutral;
            rightRequested.wristFlexionDeg = Mathf.Clamp(rightRequested.wristFlexionDeg - 16f,
                rom.wristFlexion.minDeg, rom.wristFlexion.maxDeg);
            rightRequested.wristDeviationDeg = Mathf.Clamp(rightRequested.wristDeviationDeg - 8f,
                rom.wristDeviation.minDeg, rom.wristDeviation.maxDeg);
            Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry, rightRequested, rom,
                out UpperLimbKinematicPose rightRequestedPose, out bool rightRequestedClamped));
            Assert.IsFalse(rightRequestedClamped);
            UpperLimbAnatomicalFrameSet rightMovedFrames = CreateKinematicMotion(
                neutralRightFrames,
                rightRequestedPose.upperArmRotationBody * Quaternion.Inverse(rightNeutralPose.upperArmRotationBody),
                rightRequestedPose.forearmRotationBody * Quaternion.Inverse(rightNeutralPose.forearmRotationBody),
                rightRequestedPose.wristRotationBody * Quaternion.Inverse(rightNeutralPose.wristRotationBody));
            Assert.IsTrue(rightCalibration.TryCreateJointInputFrame(
                rightMovedFrames, rightNeutral, 1, 1, 1.25d, "SyntheticWristClock",
                out UpperLimbJointInputFrame rightInput,
                out UpperLimbAnatomicalElbowMapResult rightMapped, out string rightMapError), rightMapError);
            Assert.IsTrue(rightMapped.wristMapped);
            Assert.That(rightMapped.jointAngles.wristFlexionDeg,
                Is.EqualTo(rightRequested.wristFlexionDeg).Within(0.75f));
            Assert.That(rightMapped.jointAngles.wristDeviationDeg,
                Is.EqualTo(rightRequested.wristDeviationDeg).Within(0.75f));
            Assert.That(Mathf.Abs(rightMapped.wristForearmPronationAdjustmentDeg), Is.LessThan(0.5f));
            Assert.That(rightMapped.wristOrientationResidualDeg, Is.LessThanOrEqualTo(0.5f));

            ArmSnapshot leftBefore = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightBefore = CaptureArm(body, SeatedHandSide.Right);
            Assert.IsTrue(runtime.TrySetJointInputFrame(
                leftInput, 5d, out UpperLimbJointAngles leftAccepted, out bool leftClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(leftClamped);
            for (int i = 0; i < 90; i++)
                yield return null;
            ArmSnapshot leftAfterLeftInput = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterLeftInput = CaptureArm(body, SeatedHandSide.Right);
            Transform anatomicalBodySpace = body.bodySpace ? body.bodySpace : body.transform;
            float leftBoneRotationResidualDeg = Quaternion.Angle(leftAfterLeftInput.wristRotation,
                anatomicalBodySpace.rotation * leftRequestedPose.wristRotationBody);
            float rightPositionDriftDuringLeftM = MeasurePositionDrift(rightBefore, rightAfterLeftInput);
            float rightRotationDriftDuringLeftDeg = MeasureRotationDrift(rightBefore, rightAfterLeftInput);
            Assert.That(Quaternion.Angle(leftBefore.wristRotation, leftAfterLeftInput.wristRotation),
                Is.GreaterThan(5f));
            Assert.That(leftBoneRotationResidualDeg, Is.LessThanOrEqualTo(3f));
            Assert.That(leftAccepted.wristFlexionDeg,
                Is.EqualTo(leftRequested.wristFlexionDeg).Within(0.75f));
            Assert.That(rightPositionDriftDuringLeftM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(rightRotationDriftDuringLeftDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));

            Assert.IsTrue(runtime.TrySetJointInputFrame(
                rightInput, 5d, out UpperLimbJointAngles rightAccepted, out bool rightClamped),
                runtime.LastAdmissionError);
            Assert.IsFalse(rightClamped);
            for (int i = 0; i < 90; i++)
                yield return null;
            ArmSnapshot leftAfterRightInput = CaptureArm(body, SeatedHandSide.Left);
            ArmSnapshot rightAfterRightInput = CaptureArm(body, SeatedHandSide.Right);
            float leftPositionDriftDuringRightM = MeasurePositionDrift(leftAfterLeftInput, leftAfterRightInput);
            float leftRotationDriftDuringRightDeg = MeasureRotationDrift(leftAfterLeftInput, leftAfterRightInput);
            float rightBoneRotationResidualDeg = Quaternion.Angle(rightAfterRightInput.wristRotation,
                anatomicalBodySpace.rotation * rightRequestedPose.wristRotationBody);
            Assert.That(Quaternion.Angle(rightBefore.wristRotation, rightAfterRightInput.wristRotation),
                Is.GreaterThan(5f));
            Assert.That(rightBoneRotationResidualDeg, Is.LessThanOrEqualTo(3f));
            Assert.That(rightAccepted.wristDeviationDeg,
                Is.EqualTo(rightRequested.wristDeviationDeg).Within(0.75f));
            Assert.That(leftPositionDriftDuringRightM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(leftRotationDriftDuringRightDeg, Is.LessThanOrEqualTo(RotationToleranceDeg));
            Assert.That(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                Is.EqualTo(leftGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.leftElbow.position, body.leftWrist.position),
                Is.EqualTo(leftGeometry.forearmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position),
                Is.EqualTo(rightGeometry.upperArmLengthM).Within(PositionToleranceM));
            Assert.That(Vector3.Distance(body.rightElbow.position, body.rightWrist.position),
                Is.EqualTo(rightGeometry.forearmLengthM).Within(PositionToleranceM));

            const string screenshotPath = "evidence/B2/anatomical-frames/wrist-rig-runtime.png";
            CaptureShoulderRigImage(body, screenshotPath);
            WriteWristEvidence(new WristDriveEvidence
            {
                testName = nameof(AnatomicalWristChannelsDriveSavedBilateralRigThroughJointInputFrames),
                bodyPrefabPath = BodyPrefabPath,
                runtimeInstaller = nameof(BilateralUpperLimbRuntimeInstaller.TryInstall),
                runtimeScreenshotPath = screenshotPath,
                syntheticFixture = true,
                inputProvenance = UpperLimbInputProvenance.KinematicInference.ToString(),
                leftMapperOrientationResidualDeg = leftMapped.wristOrientationResidualDeg,
                rightMapperOrientationResidualDeg = rightMapped.wristOrientationResidualDeg,
                leftForearmPronationAdjustmentDeg = leftMapped.wristForearmPronationAdjustmentDeg,
                rightForearmPronationAdjustmentDeg = rightMapped.wristForearmPronationAdjustmentDeg,
                leftActualWristOrientationResidualDeg = leftBoneRotationResidualDeg,
                rightActualWristOrientationResidualDeg = rightBoneRotationResidualDeg,
                leftOppositeSidePositionDriftM = rightPositionDriftDuringLeftM,
                leftOppositeSideRotationDriftDeg = rightRotationDriftDuringLeftDeg,
                rightOppositeSidePositionDriftM = leftPositionDriftDuringRightM,
                rightOppositeSideRotationDriftDeg = leftRotationDriftDuringRightDeg,
                leftWristFlexionDeg = leftAccepted.wristFlexionDeg,
                leftWristDeviationDeg = leftAccepted.wristDeviationDeg,
                rightWristFlexionDeg = rightAccepted.wristFlexionDeg,
                rightWristDeviationDeg = rightAccepted.wristDeviationDeg,
                leftUpperArmLengthM = Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                leftForearmLengthM = Vector3.Distance(body.leftElbow.position, body.leftWrist.position),
                rightUpperArmLengthM = Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position),
                rightForearmLengthM = Vector3.Distance(body.rightElbow.position, body.rightWrist.position)
            });
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return null;
            if (_bodyObject)
                Object.Destroy(_bodyObject);
            if (_handRigObject)
                Object.Destroy(_handRigObject);
            _bodyObject = null;
            _handRigObject = null;
            if (_captureDeltaChanged)
            {
                Time.captureDeltaTime = _previousCaptureDelta;
                _captureDeltaChanged = false;
            }
        }

        static UpperLimbAnatomicalFrameSet BuildFrames(SeatedHandSide side, Vector3 upperLimbTranslationBodyM)
        {
            Vector3[] bodyPoints =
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
            var observations = new UpperLimbAnatomicalLandmarkObservation[bodyPoints.Length];
            for (int i = 0; i < bodyPoints.Length; i++)
            {
                Vector3 point = bodyPoints[i];
                if (side == SeatedHandSide.Left)
                    point.x = -point.x;
                if (i >= (int)UpperLimbAnatomicalLandmarkId.SC)
                    point += upperLimbTranslationBodyM;
                observations[i] = new UpperLimbAnatomicalLandmarkObservation
                {
                    id = (UpperLimbAnatomicalLandmarkId)i,
                    isValid = true,
                    positionSourceM = point
                };
            }

            var landmarks = new UpperLimbAnatomicalLandmarkSet
            {
                schemaVersion = 2,
                side = side,
                provenance = UpperLimbAxisCalibrationProvenance.ManualEdit,
                calibrationId = "B2.SyntheticPrefabWristTarget.v1",
                sourceId = SyntheticSourceId,
                sourceFrameId = "SyntheticPelvis/metres",
                bodyFrameConventionId = UpperLimbAnatomicalLandmarkSet.ExpectedBodyFrameConventionId,
                calibrationPoseId = "SyntheticNaturalSeatedReference",
                evidenceReference = "SyntheticFixture://saved-full-body-wrist-target",
                syntheticFixture = true,
                sourceToBodyRotation = Quaternion.identity,
                sourceOriginBodyM = Vector3.zero,
                landmarks = observations
            };
            Assert.IsTrue(UpperLimbAnatomicalFrameBuilder.TryBuild(
                landmarks, out UpperLimbAnatomicalFrameSet frames, out string error), error);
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

        static UpperLimbAnatomicalFrameSet CreateKnownElbowMotion(
            UpperLimbAnatomicalFrameSet neutralFrames,
            float elbowFlexionDeltaDeg,
            float forearmPronationDeltaDeg)
        {
            Vector3 flexionAxis = neutralFrames.humerus.axisZBody.normalized;
            Quaternion elbowFlexion = Quaternion.AngleAxis(elbowFlexionDeltaDeg, flexionAxis);
            Vector3 forearmLongAxis = elbowFlexion * neutralFrames.forearm.axisYBody;
            Quaternion forearmPronation = Quaternion.AngleAxis(forearmPronationDeltaDeg, forearmLongAxis);
            Quaternion forearmMotion = forearmPronation * elbowFlexion;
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
                humerusOption1 = neutralFrames.humerusOption1,
                humerus = neutralFrames.humerus,
                forearm = RotateFrame(neutralFrames.forearm, forearmMotion),
                hasHandFrame = neutralFrames.hasHandFrame,
                hand = RotateFrame(neutralFrames.hand, forearmMotion)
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

        static UpperLimbAnatomicalSegmentFrame RotateFrame(
            UpperLimbAnatomicalSegmentFrame frame, Quaternion rotation)
        {
            frame.axisXBody = rotation * frame.axisXBody;
            frame.axisYBody = rotation * frame.axisYBody;
            frame.axisZBody = rotation * frame.axisZBody;
            return frame;
        }

        static void AssertJointAngle(UpperLimbJointAngles expected, UpperLimbJointAngles actual, float toleranceDeg)
        {
            Assert.That(actual.shoulderFlexionDeg, Is.EqualTo(expected.shoulderFlexionDeg).Within(toleranceDeg));
            Assert.That(actual.shoulderAbductionDeg, Is.EqualTo(expected.shoulderAbductionDeg).Within(toleranceDeg));
            Assert.That(actual.shoulderRotationDeg, Is.EqualTo(expected.shoulderRotationDeg).Within(toleranceDeg));
            Assert.That(actual.elbowFlexionDeg, Is.EqualTo(expected.elbowFlexionDeg).Within(toleranceDeg));
            Assert.That(actual.forearmPronationDeg, Is.EqualTo(expected.forearmPronationDeg).Within(toleranceDeg));
            Assert.That(actual.wristFlexionDeg, Is.EqualTo(expected.wristFlexionDeg).Within(toleranceDeg));
            Assert.That(actual.wristDeviationDeg, Is.EqualTo(expected.wristDeviationDeg).Within(toleranceDeg));
            Assert.That(actual.clavicleProtractionDeg, Is.EqualTo(expected.clavicleProtractionDeg).Within(toleranceDeg));
            Assert.That(actual.clavicleElevationDeg, Is.EqualTo(expected.clavicleElevationDeg).Within(toleranceDeg));
            Assert.That(actual.clavicleAxialRotationDeg, Is.EqualTo(expected.clavicleAxialRotationDeg).Within(toleranceDeg));
        }

        static float MeasureSignedWristTwistDeg(
            Quaternion beforeWristRotation, Quaternion afterWristRotation, Vector3 forearmAxisWorld)
        {
            Vector3 axis = forearmAxisWorld.normalized;
            Vector3 beforeReference = Vector3.ProjectOnPlane(beforeWristRotation * Vector3.up, axis);
            Vector3 afterReference = Vector3.ProjectOnPlane(afterWristRotation * Vector3.up, axis);
            if (beforeReference.sqrMagnitude <= 0.0001f || afterReference.sqrMagnitude <= 0.0001f)
                Assert.Fail("Wrist twist measurement is singular because the wrist reference axis aligns with the forearm axis.");
            return Vector3.SignedAngle(beforeReference.normalized, afterReference.normalized, axis);
        }

        static ArmSnapshot CaptureArm(FullBodyPoseController body, SeatedHandSide side)
        {
            bool left = side == SeatedHandSide.Left;
            Transform upper = left ? body.leftUpperArm : body.rightUpperArm;
            Transform elbow = left ? body.leftElbow : body.rightElbow;
            Transform wrist = left ? body.leftWrist : body.rightWrist;
            return new ArmSnapshot
            {
                upperPosition = upper.position,
                elbowPosition = elbow.position,
                wristPosition = wrist.position,
                upperRotation = upper.rotation,
                elbowRotation = elbow.rotation,
                wristRotation = wrist.rotation
            };
        }

        static float MeasurePositionDrift(ArmSnapshot before, ArmSnapshot after) => Mathf.Max(
            Vector3.Distance(before.upperPosition, after.upperPosition),
            Vector3.Distance(before.elbowPosition, after.elbowPosition),
            Vector3.Distance(before.wristPosition, after.wristPosition));

        static float MeasureRotationDrift(ArmSnapshot before, ArmSnapshot after) => Mathf.Max(
            Quaternion.Angle(before.upperRotation, after.upperRotation),
            Quaternion.Angle(before.elbowRotation, after.elbowRotation),
            Quaternion.Angle(before.wristRotation, after.wristRotation));

        static void WriteEvidence(PrefabDriveEvidence evidence)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "B2",
                "anatomical-frames", "prefab-playmode.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(evidence, true));
        }

        static void WriteAnatomicalJcsEvidence(AnatomicalJcsEvidence evidence)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "B2",
                "anatomical-frames", "anatomical-jcs-playmode.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(evidence, true));
        }

        static void WriteShoulderEvidence(ShoulderDriveEvidence evidence)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "B2",
                "anatomical-frames", "shoulder-jcs-playmode.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(evidence, true));
        }

        static void WriteWristEvidence(WristDriveEvidence evidence)
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "B2",
                "anatomical-frames", "wrist-jcs-playmode.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(evidence, true));
        }

        static void CaptureShoulderRigImage(FullBodyPoseController body, string relativePath)
        {
            UnityEngine.Rendering.AmbientMode previousAmbientMode = RenderSettings.ambientMode;
            Color previousAmbientLight = RenderSettings.ambientLight;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.72f, 0.74f, 0.78f, 1f);
            Transform space = body.bodySpace ? body.bodySpace : body.transform;
            Vector3 center = (body.leftUpperArm.position + body.rightUpperArm.position +
                body.leftElbow.position + body.rightElbow.position) * 0.25f;
            var cameraObject = new GameObject("B2.ShoulderEvidence.Camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.93f, 0.95f, 0.98f, 1f);
            camera.orthographic = true;
            camera.orthographicSize = 0.78f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 8f;
            camera.cullingMask = ~0;
            camera.transform.position = center + space.forward * 2.5f;
            camera.transform.rotation = Quaternion.LookRotation(center - camera.transform.position, space.up);

            var lightObject = new GameObject("B2.ShoulderEvidence.Light");
            Light keyLight = lightObject.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.6f;
            lightObject.transform.rotation = Quaternion.Euler(45f, -25f, 0f);

            var renderTexture = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            renderTexture.antiAliasing = 4;
            Assert.IsTrue(renderTexture.Create(), "The shoulder evidence render target must be created.");
            camera.targetTexture = renderTexture;
            camera.Render();

            RenderTexture previousTarget = RenderTexture.active;
            RenderTexture.active = renderTexture;
            var image = new Texture2D(renderTexture.width, renderTexture.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0f, 0f, renderTexture.width, renderTexture.height), 0, 0);
            image.Apply();
            string absolutePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath));
            File.WriteAllBytes(absolutePath, image.EncodeToPNG());

            RenderTexture.active = previousTarget;
            camera.targetTexture = null;
            renderTexture.Release();
            Object.Destroy(image);
            Object.Destroy(renderTexture);
            Object.Destroy(cameraObject);
            Object.Destroy(lightObject);
            RenderSettings.ambientMode = previousAmbientMode;
            RenderSettings.ambientLight = previousAmbientLight;
        }

        [Serializable]
        sealed class PrefabDriveEvidence
        {
            public string testName;
            public string bodyPrefabPath;
            public string runtimeInstaller;
            public bool syntheticFixture;
            public string inputProvenance;
            public bool staleAvatarPoseRejected;
            public bool metricTrunkCollisionProxyEnabled;
            public Vector3 leftRequestedWristBodyM;
            public Vector3 rightRequestedWristBodyM;
            public float leftPositionResidualM;
            public float rightPositionResidualM;
            public float leftRotationResidualDeg;
            public float rightRotationResidualDeg;
            public float leftArmDriftDuringLeftInputM;
            public float leftWristActualResidualM;
            public float leftWristActualOrientationResidualDeg;
            public float rightDriftDuringLeftInputM;
            public float rightRotationDriftDuringLeftInputDeg;
            public float rightArmDriftDuringRightInputM;
            public float rightWristActualResidualM;
            public float rightWristActualOrientationResidualDeg;
            public float leftDriftDuringRightInputM;
            public float leftRotationDriftDuringRightInputDeg;
            public float leftUpperArmLengthM;
            public float leftForearmLengthM;
            public float rightUpperArmLengthM;
            public float rightForearmLengthM;
            public Vector3 leftFinalWristWorld;
            public Vector3 rightFinalWristWorld;
        }

        [Serializable]
        sealed class AnatomicalJcsEvidence
        {
            public string testName;
            public string bodyPrefabPath;
            public string runtimeInstaller;
            public bool syntheticFixture;
            public string inputProvenance;
            public bool metricTrunkCollisionProxyEnabled;
            public string sourceId;
            public string sourceClockId;
            public float anatomicalElbowFlexionDeltaDeg;
            public float anatomicalPronationDeltaDeg;
            public float leftRuntimePronationDeltaDeg;
            public float rightRuntimePronationDeltaDeg;
            public float leftElbowFlexionTargetDeg;
            public float leftElbowFlexionActualDeg;
            public float rightElbowFlexionTargetDeg;
            public float rightElbowFlexionActualDeg;
            public float leftPronationTargetDeg;
            public float leftPronationActualDeg;
            public float leftMeasuredWristTwistDeg;
            public float rightPronationTargetDeg;
            public float rightPronationActualDeg;
            public float rightMeasuredWristTwistDeg;
            public float leftMovingArmDisplacementM;
            public float rightOppositeSideDriftDuringLeftInputM;
            public float rightOppositeSideRotationDriftDuringLeftInputDeg;
            public float rightMovingArmDisplacementM;
            public float leftOppositeSideDriftDuringRightInputM;
            public float leftOppositeSideRotationDriftDuringRightInputDeg;
            public float leftUpperArmLengthM;
            public float leftForearmLengthM;
            public float rightUpperArmLengthM;
            public float rightForearmLengthM;
        }

        [Serializable]
        sealed class ShoulderDriveEvidence
        {
            public string testName;
            public string bodyPrefabPath;
            public string runtimeInstaller;
            public string runtimeScreenshotPath;
            public bool syntheticFixture;
            public string inputProvenance;
            public string sourceId;
            public float leftOrientationResidualDeg;
            public float rightOrientationResidualDeg;
            public float leftActualUpperRotationResidualDeg;
            public float rightActualUpperRotationResidualDeg;
            public float leftJacobianRankMetric;
            public float rightJacobianRankMetric;
            public float leftShoulderSeedDeltaDeg;
            public float rightShoulderSeedDeltaDeg;
            public int leftSolverIterations;
            public int rightSolverIterations;
            public float leftMovingArmDisplacementM;
            public float rightOppositeSideDriftDuringLeftInputM;
            public float rightMovingArmDisplacementM;
            public float leftOppositeSideDriftDuringRightInputM;
            public float leftUpperArmLengthM;
            public float leftForearmLengthM;
            public float rightUpperArmLengthM;
            public float rightForearmLengthM;
        }

        [Serializable]
        sealed class WristDriveEvidence
        {
            public string testName;
            public string bodyPrefabPath;
            public string runtimeInstaller;
            public string runtimeScreenshotPath;
            public bool syntheticFixture;
            public string inputProvenance;
            public float leftMapperOrientationResidualDeg;
            public float rightMapperOrientationResidualDeg;
            public float leftForearmPronationAdjustmentDeg;
            public float rightForearmPronationAdjustmentDeg;
            public float leftActualWristOrientationResidualDeg;
            public float rightActualWristOrientationResidualDeg;
            public float leftOppositeSidePositionDriftM;
            public float leftOppositeSideRotationDriftDeg;
            public float rightOppositeSidePositionDriftM;
            public float rightOppositeSideRotationDriftDeg;
            public float leftWristFlexionDeg;
            public float leftWristDeviationDeg;
            public float rightWristFlexionDeg;
            public float rightWristDeviationDeg;
            public float leftUpperArmLengthM;
            public float leftForearmLengthM;
            public float rightUpperArmLengthM;
            public float rightForearmLengthM;
        }

        struct ArmSnapshot
        {
            public Vector3 upperPosition;
            public Vector3 elbowPosition;
            public Vector3 wristPosition;
            public Quaternion upperRotation;
            public Quaternion elbowRotation;
            public Quaternion wristRotation;
        }
    }
}
