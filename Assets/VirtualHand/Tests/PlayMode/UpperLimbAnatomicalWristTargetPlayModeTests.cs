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
                new Vector3(0.24f, 1.02f, 0.1f) // US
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
