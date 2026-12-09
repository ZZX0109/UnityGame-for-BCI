#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>Verifies the shared dynamic planner on the arm-only Game03 rig.</summary>
    public sealed class Game03SharedMotionBoundRigPlayModeTests
    {
        const string ArmOnlyPrefabPath = "Assets/StreetCrossing/Resources/UpperLimbArmOnly.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const float StepS = 1f / 60f;
        const float PositionToleranceM = 0.001f;

        GameObject _root;
        FullBodyPoseController _body;
        BilateralUpperLimbController _controller;
        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = StepS;
            _captureDeltaChanged = true;

            GameObject armPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmOnlyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(armPrefab, "The arm-only Game03 prefab is required.");
            Assert.IsNotNull(handsPrefab, "The Elena hands prefab is required.");

            _root = new GameObject("Game03 shared motion arm-only test");
            GameObject armInstance = Object.Instantiate(armPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            _body = armInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(_body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);

            router.providers = new IHandPoseProvider[]
            {
                handsInstance.AddComponent<R59InactiveHandPoseProvider>()
            };

            _controller = _root.AddComponent<BilateralUpperLimbController>();
            _controller.bodyController = _body;
            _controller.handHost = host;
            _controller.bodySpace = _body.bodySpace ? _body.bodySpace : _body.transform;
            _controller.trackingOrigin = handsInstance.transform;
            _controller.applyNaturalSeatedPoseOnStart = true;
            _controller.preventProxyPenetration = false;
            _controller.maximumJointSpeedDegPerSecond = 1000f;
            _controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            yield return null;
            yield return null;
            Assert.IsTrue(_controller.IsReady, _controller.LastAdmissionError);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_captureDeltaChanged)
            {
                Time.captureDeltaTime = _previousCaptureDelta;
                _captureDeltaChanged = false;
            }
            if (_root) Object.Destroy(_root);
            yield return null;
            _root = null;
            _body = null;
            _controller = null;
        }

        [UnityTest]
        public IEnumerator SharedPlannerRespectsRateBoundsOnBothArmOnlyBoneChains()
        {
            const float maximumSpeedDegS = 36f;
            const float maximumAccelerationDegS2 = 120f;
            const double maximumSilenceS = 0.2d;
            const int sampleCount = 180;

            _controller.maximumJointSpeedDegPerSecond = maximumSpeedDegS;
            _controller.maximumJointAccelerationDegPerSecondSquared = maximumAccelerationDegS2;
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(SeatedHandSide.Left,
                out UpperLimbArmGeometry leftGeometry), _body.LastUpperLimbAxisCalibrationError);
            Assert.IsTrue(_body.TryGetUpperLimbGeometry(SeatedHandSide.Right,
                out UpperLimbArmGeometry rightGeometry), _body.LastUpperLimbAxisCalibrationError);

            Transform bodyAnchor = _controller.bodySpace ? _controller.bodySpace : _body.transform;
            Vector3 anchorPosition = bodyAnchor.position;
            Quaternion anchorRotation = bodyAnchor.rotation;
            Vector3 leftWristStart = _body.leftWrist.position;
            Vector3 rightWristStart = _body.rightWrist.position;

            UpperLimbJointAngles leftTarget = _controller.LeftCurrent;
            leftTarget.shoulderFlexionDeg += 18f;
            leftTarget.shoulderAbductionDeg += 5f;
            leftTarget.elbowFlexionDeg += 16f;
            leftTarget.forearmPronationDeg += 12f;
            leftTarget.wristFlexionDeg += 8f;
            UpperLimbJointAngles rightTarget = _controller.RightCurrent;
            rightTarget.shoulderFlexionDeg += 14f;
            rightTarget.shoulderAbductionDeg -= 5f;
            rightTarget.elbowFlexionDeg += 15f;
            rightTarget.forearmPronationDeg -= 12f;
            rightTarget.wristFlexionDeg -= 8f;

            UpperLimbJointAngles previousLeft = _controller.LeftCurrent;
            UpperLimbJointAngles previousRight = _controller.RightCurrent;
            float maximumObservedSpeedDegS = 0f;
            float maximumObservedAccelerationDegS2 = 0f;
            float maximumFiniteDifferenceSpeedDegS = 0f;
            float maximumWristFkResidualM = 0f;
            float maximumSegmentResidualM = 0f;
            List<string> samples = new List<string>(sampleCount);

            for (int i = 0; i < sampleCount; i++)
            {
                long revision = i + 1L;
                double timestampS = (i + 1) * (double)StepS;
                UpperLimbJointInputFrame leftInput = CreateFrame(
                    SeatedHandSide.Left, "game03-shared-motion-left", "game03-motion-clock-left",
                    revision, timestampS, leftTarget);
                UpperLimbJointInputFrame rightInput = CreateFrame(
                    SeatedHandSide.Right, "game03-shared-motion-right", "game03-motion-clock-right",
                    revision, timestampS, rightTarget);
                Assert.IsTrue(_controller.TrySetBilateralJointInputFrames(
                    leftInput, rightInput, maximumSilenceS, maximumSilenceS,
                    out _, out _, out bool leftClamped, out bool rightClamped),
                    _controller.LastAdmissionError);
                Assert.IsFalse(leftClamped);
                Assert.IsFalse(rightClamped);

                yield return null;

                Assert.IsTrue(_controller.TryGetMotionFrame(
                    SeatedHandSide.Left, out UpperLimbMotionFrame leftMotion));
                Assert.IsTrue(_controller.TryGetMotionFrame(
                    SeatedHandSide.Right, out UpperLimbMotionFrame rightMotion));
                Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, leftMotion.inputFrameStatus);
                Assert.AreEqual(UpperLimbInputFrameStatus.Fresh, rightMotion.inputFrameStatus);
                Assert.AreEqual(UpperLimbInputProvenance.Simulated, leftMotion.provenance);
                Assert.AreEqual(UpperLimbInputProvenance.Simulated, rightMotion.provenance);

                for (int joint = 0; joint < 10; joint++)
                {
                    float leftSpeed = Mathf.Abs(leftMotion.jointVelocityDegS.Get(joint));
                    float rightSpeed = Mathf.Abs(rightMotion.jointVelocityDegS.Get(joint));
                    float leftAcceleration = Mathf.Abs(leftMotion.jointAccelerationDegS2.Get(joint));
                    float rightAcceleration = Mathf.Abs(rightMotion.jointAccelerationDegS2.Get(joint));
                    maximumObservedSpeedDegS = Mathf.Max(maximumObservedSpeedDegS,
                        Mathf.Max(leftSpeed, rightSpeed));
                    maximumObservedAccelerationDegS2 = Mathf.Max(maximumObservedAccelerationDegS2,
                        Mathf.Max(leftAcceleration, rightAcceleration));
                    Assert.That(leftSpeed, Is.LessThanOrEqualTo(maximumSpeedDegS + 0.01f));
                    Assert.That(rightSpeed, Is.LessThanOrEqualTo(maximumSpeedDegS + 0.01f));
                    Assert.That(leftAcceleration, Is.LessThanOrEqualTo(maximumAccelerationDegS2 + 0.01f));
                    Assert.That(rightAcceleration, Is.LessThanOrEqualTo(maximumAccelerationDegS2 + 0.01f));
                }

                float leftFiniteDifferenceSpeed = MaximumFiniteDifferenceSpeed(
                    previousLeft, leftMotion.finalOutputAngles, StepS);
                float rightFiniteDifferenceSpeed = MaximumFiniteDifferenceSpeed(
                    previousRight, rightMotion.finalOutputAngles, StepS);
                float frameFiniteDifferenceSpeed = Mathf.Max(leftFiniteDifferenceSpeed, rightFiniteDifferenceSpeed);
                maximumFiniteDifferenceSpeedDegS = Mathf.Max(
                    maximumFiniteDifferenceSpeedDegS, frameFiniteDifferenceSpeed);
                Assert.That(frameFiniteDifferenceSpeed, Is.LessThanOrEqualTo(maximumSpeedDegS + 0.01f));

                Assert.IsTrue(UpperLimbKinematics.TryForward(leftGeometry,
                    leftMotion.finalOutputAngles, _controller.romProfile,
                    out UpperLimbKinematicPose leftPose, out _));
                Assert.IsTrue(UpperLimbKinematics.TryForward(rightGeometry,
                    rightMotion.finalOutputAngles, _controller.romProfile,
                    out UpperLimbKinematicPose rightPose, out _));
                Vector3 leftElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                    _body.leftElbow.position);
                Vector3 leftWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                    _body.leftWrist.position);
                Vector3 rightElbowBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                    _body.rightElbow.position);
                Vector3 rightWristBody = UpperLimbCoordinateFrames.WorldToBodyPosition(bodyAnchor,
                    _body.rightWrist.position);
                float leftFkResidualM = Mathf.Max(
                    Vector3.Distance(leftElbowBody, leftPose.elbowPositionBodyM),
                    Vector3.Distance(leftWristBody, leftPose.wristPositionBodyM));
                float rightFkResidualM = Mathf.Max(
                    Vector3.Distance(rightElbowBody, rightPose.elbowPositionBodyM),
                    Vector3.Distance(rightWristBody, rightPose.wristPositionBodyM));
                float segmentResidualM = Mathf.Max(
                    Mathf.Abs(Vector3.Distance(_body.leftUpperArm.position, _body.leftElbow.position) -
                        leftGeometry.upperArmLengthM),
                    Mathf.Max(
                        Mathf.Abs(Vector3.Distance(_body.leftElbow.position, _body.leftWrist.position) -
                            leftGeometry.forearmLengthM),
                        Mathf.Max(
                            Mathf.Abs(Vector3.Distance(_body.rightUpperArm.position, _body.rightElbow.position) -
                                rightGeometry.upperArmLengthM),
                            Mathf.Abs(Vector3.Distance(_body.rightElbow.position, _body.rightWrist.position) -
                                rightGeometry.forearmLengthM))));
                maximumWristFkResidualM = Mathf.Max(maximumWristFkResidualM,
                    Mathf.Max(leftFkResidualM, rightFkResidualM));
                maximumSegmentResidualM = Mathf.Max(maximumSegmentResidualM, segmentResidualM);
                Assert.That(leftFkResidualM, Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(rightFkResidualM, Is.LessThanOrEqualTo(PositionToleranceM));
                Assert.That(segmentResidualM, Is.LessThanOrEqualTo(PositionToleranceM));

                samples.Add("    {\"frame\":" + revision.ToString(CultureInfo.InvariantCulture) +
                    ",\"timeS\":" + Number(timestampS) +
                    ",\"left\":{\"anglesDeg\":" + JointJson(leftMotion.finalOutputAngles) +
                    ",\"elbowBodyM\":" + VectorJson(leftElbowBody) +
                    ",\"wristBodyM\":" + VectorJson(leftWristBody) +
                    ",\"maxJointSpeedDegS\":" + Number(MaximumAbsolute(leftMotion.jointVelocityDegS)) +
                    ",\"maxJointAccelerationDegS2\":" + Number(MaximumAbsolute(leftMotion.jointAccelerationDegS2)) +
                    ",\"fkResidualM\":" + Number(leftFkResidualM) + "}," +
                    "\"right\":{\"anglesDeg\":" + JointJson(rightMotion.finalOutputAngles) +
                    ",\"elbowBodyM\":" + VectorJson(rightElbowBody) +
                    ",\"wristBodyM\":" + VectorJson(rightWristBody) +
                    ",\"maxJointSpeedDegS\":" + Number(MaximumAbsolute(rightMotion.jointVelocityDegS)) +
                    ",\"maxJointAccelerationDegS2\":" + Number(MaximumAbsolute(rightMotion.jointAccelerationDegS2)) +
                    ",\"fkResidualM\":" + Number(rightFkResidualM) + "}}");
                previousLeft = leftMotion.finalOutputAngles;
                previousRight = rightMotion.finalOutputAngles;
            }

            Assert.That(MaxJointAngleDifference(leftTarget, _controller.LeftCurrent), Is.LessThan(1f));
            Assert.That(MaxJointAngleDifference(rightTarget, _controller.RightCurrent), Is.LessThan(1f));
            Assert.That(Vector3.Distance(leftWristStart, _body.leftWrist.position), Is.GreaterThan(0.005f));
            Assert.That(Vector3.Distance(rightWristStart, _body.rightWrist.position), Is.GreaterThan(0.005f));
            float anchorDriftM = Vector3.Distance(anchorPosition, bodyAnchor.position);
            float anchorRotationDriftDeg = Quaternion.Angle(anchorRotation, bodyAnchor.rotation);
            Assert.That(anchorDriftM, Is.LessThanOrEqualTo(PositionToleranceM));
            Assert.That(anchorRotationDriftDeg, Is.LessThanOrEqualTo(0.05f));

            string directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                "..", "evidence", "SHARED-MOTION-R6"));
            Directory.CreateDirectory(directory);
            string json = "{\n" +
                "  \"evidenceType\": \"Unity simulated Game03 shared bilateral planner and arm-only bone readback\",\n" +
                "  \"scope\": \"bilateral shoulder-to-wrist arm chain; body space is fixed; no torso or full-body motion\",\n" +
                "  \"sourceProvenance\": \"Simulated\",\n" +
                "  \"sampleCount\": " + samples.Count.ToString(CultureInfo.InvariantCulture) + ",\n" +
                "  \"maximumSpeedBoundDegS\": " + Number(maximumSpeedDegS) + ",\n" +
                "  \"maximumObservedSpeedDegS\": " + Number(maximumObservedSpeedDegS) + ",\n" +
                "  \"maximumFiniteDifferenceSpeedDegS\": " + Number(maximumFiniteDifferenceSpeedDegS) + ",\n" +
                "  \"maximumAccelerationBoundDegS2\": " + Number(maximumAccelerationDegS2) + ",\n" +
                "  \"maximumObservedAccelerationDegS2\": " + Number(maximumObservedAccelerationDegS2) + ",\n" +
                "  \"maximumFkResidualM\": " + Number(maximumWristFkResidualM) + ",\n" +
                "  \"maximumSegmentLengthResidualM\": " + Number(maximumSegmentResidualM) + ",\n" +
                "  \"fixedBodyAnchorDriftM\": " + Number(anchorDriftM) + ",\n" +
                "  \"fixedBodyAnchorRotationDriftDeg\": " + Number(anchorRotationDriftDeg) + ",\n" +
                "  \"leftWristMovementM\": " + Number(Vector3.Distance(leftWristStart, _body.leftWrist.position)) + ",\n" +
                "  \"rightWristMovementM\": " + Number(Vector3.Distance(rightWristStart, _body.rightWrist.position)) + ",\n" +
                "  \"samples\": [\n" + string.Join(",\n", samples.ToArray()) + "\n  ]\n}\n";
            File.WriteAllText(Path.Combine(directory, "game03-shared-motion-arm-only-runtime.json"), json);
            Debug.LogFormat("Game03 arm-only shared motion: samples={0}, max speed={1:F4}/{2:F4} deg/s, " +
                "max acceleration={3:F4}/{4:F4} deg/s^2, max FK residual={5:F9} m, " +
                "max segment residual={6:F9} m, body-anchor drift={7:F9} m.",
                samples.Count, maximumObservedSpeedDegS, maximumSpeedDegS,
                maximumObservedAccelerationDegS2, maximumAccelerationDegS2,
                maximumWristFkResidualM, maximumSegmentResidualM, anchorDriftM);
        }

        static UpperLimbJointInputFrame CreateFrame(
            SeatedHandSide side, string sourceId, string clockId,
            long revision, double timestampS, UpperLimbJointAngles angles) =>
            new UpperLimbJointInputFrame
            {
                recordType = UpperLimbJointInputFrame.RecordTypeValue,
                schemaVersion = UpperLimbJointInputFrame.CurrentSchemaVersion,
                bodyFrame = UpperLimbJointInputFrame.CanonicalBodyFrame,
                angleUnit = "rad",
                elbowFlexionConventionVersion = 1,
                jointIdentitySchema = UpperLimbJointInputFrame.CanonicalJointIdentitySchema,
                side = side,
                epoch = 1,
                revision = revision,
                timestampS = timestampS,
                clockId = clockId,
                provenance = UpperLimbInputProvenance.Simulated,
                sourceId = sourceId,
                originalProvenance = UpperLimbInputProvenance.Unknown,
                originalSourceId = string.Empty,
                jointAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(angles)
            };

        static float MaximumFiniteDifferenceSpeed(
            UpperLimbJointAngles previous, UpperLimbJointAngles current, float deltaTimeS)
        {
            float maximum = 0f;
            for (int joint = 0; joint < 10; joint++)
                maximum = Mathf.Max(maximum,
                    Mathf.Abs(current.Get(joint) - previous.Get(joint)) / deltaTimeS);
            return maximum;
        }

        static float MaximumAbsolute(UpperLimbJointAngles values)
        {
            float maximum = 0f;
            for (int joint = 0; joint < 10; joint++)
                maximum = Mathf.Max(maximum, Mathf.Abs(values.Get(joint)));
            return maximum;
        }

        static float MaxJointAngleDifference(UpperLimbJointAngles a, UpperLimbJointAngles b)
        {
            float maximum = 0f;
            for (int joint = 0; joint < 10; joint++)
                maximum = Mathf.Max(maximum, Mathf.Abs(a.Get(joint) - b.Get(joint)));
            return maximum;
        }

        static string JointJson(UpperLimbJointAngles values)
        {
            string[] names = { "shoulderFlexion", "shoulderAbduction", "shoulderRotation",
                "elbowFlexion", "forearmPronation", "wristFlexion", "wristDeviation",
                "clavicleProtraction", "clavicleElevation", "clavicleAxialRotation" };
            List<string> entries = new List<string>(names.Length);
            for (int i = 0; i < names.Length; i++)
                entries.Add("\"" + names[i] + "\":" + Number(values.Get(i)));
            return "{" + string.Join(",", entries.ToArray()) + "}";
        }

        static string VectorJson(Vector3 value) =>
            "[" + Number(value.x) + "," + Number(value.y) + "," + Number(value.z) + "]";

        static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
#endif
