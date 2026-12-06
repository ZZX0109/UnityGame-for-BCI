#if UNITY_EDITOR
using System.Collections;
using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class UpperLimbR58IntegrationPlayModeTests
    {
        const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        GameObject _root;
        float _previousCaptureDelta;
        bool _captureDeltaChanged;

        [UnityTest]
        public IEnumerator SavedBodyAndExistingHandRouterDriveBilateralMotionAndTheWristSeam()
        {
            _previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 30f;
            _captureDeltaChanged = true;

            GameObject bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BodyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            Assert.IsNotNull(bodyPrefab, "The clean Game03 body prefab is missing.");
            Assert.IsNotNull(handsPrefab, "The existing Elena hands prefab is missing.");

            _root = new GameObject("R58 isolated integration test");
            GameObject bodyInstance = Object.Instantiate(bodyPrefab, _root.transform);
            GameObject handsInstance = Object.Instantiate(handsPrefab, _root.transform);
            FullBodyPoseController body = bodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
            VirtualHandHost host = handsInstance.GetComponent<VirtualHandHost>();
            HandInputRouter router = handsInstance.GetComponent<HandInputRouter>();
            ControllerHandPair handPair = handsInstance.GetComponent<ControllerHandPair>();
            Assert.IsNotNull(body);
            Assert.IsNotNull(host);
            Assert.IsNotNull(router);
            Assert.IsNotNull(handPair);

            var priorProvider = handsInstance.AddComponent<R58InactiveHandPoseProvider>();
            router.providers = new IHandPoseProvider[] { priorProvider };

            BilateralUpperLimbController controller = _root.AddComponent<BilateralUpperLimbController>();
            controller.bodyController = body;
            controller.handHost = host;
            controller.bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            controller.trackingOrigin = handsInstance.transform;
            controller.applyNaturalSeatedPoseOnStart = true;
            controller.preventProxyPenetration = false;
            controller.maximumJointSpeedDegPerSecond = 1000f;
            controller.maximumJointAccelerationDegPerSecondSquared = 10000f;

            yield return null;
            yield return null;
            Assert.IsTrue(controller.IsReady, controller.LastAdmissionError);
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry));
            Assert.IsTrue(body.TryGetUpperLimbGeometry(SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry));
            Assert.IsTrue(RouterContains(router, priorProvider), "Existing router providers were removed.");
            UpperLimbHandPoseProvider provider = handsInstance.GetComponent<UpperLimbHandPoseProvider>();
            Assert.IsNotNull(provider, "The additive provider was not attached to the existing host object.");
            Assert.IsTrue(RouterContains(router, provider));

            Transform leftUpper = body.leftUpperArm;
            Transform leftElbow = body.leftElbow;
            Transform leftWrist = body.leftWrist;
            Transform rightUpper = body.rightUpperArm;
            Transform rightElbow = body.rightElbow;
            Transform rightWrist = body.rightWrist;
            Vector3 leftWristBefore = leftWrist.position;
            Vector3 rightUpperBeforeLeftMove = rightUpper.position;
            Vector3 rightElbowBeforeLeftMove = rightElbow.position;
            Vector3 rightWristBeforeLeftMove = rightWrist.position;

            UpperLimbJointAngles leftTarget = controller.LeftCurrent;
            leftTarget.shoulderFlexionDeg += 24f;
            leftTarget.shoulderAbductionDeg += 8f;
            leftTarget.elbowFlexionDeg = Mathf.Max(leftGeometry.restElbowFlexionDeg, leftTarget.elbowFlexionDeg) + 12f;
            Assert.IsTrue(controller.TrySetJointAngles(
                SeatedHandSide.Left, leftTarget, out _, out _), controller.LastAdmissionError);
            for (int i = 0; i < 60; i++) yield return null;

            float leftWristMoveM = Vector3.Distance(leftWrist.position, leftWristBefore);
            float rightOppositeWristM = Vector3.Distance(rightWrist.position, rightWristBeforeLeftMove);
            float leftUpperLengthErrorM = Mathf.Abs(
                Vector3.Distance(leftUpper.position, leftElbow.position) - leftGeometry.upperArmLengthM);
            float leftForearmLengthErrorM = Mathf.Abs(
                Vector3.Distance(leftElbow.position, leftWrist.position) - leftGeometry.forearmLengthM);
            Assert.That(leftWristMoveM, Is.GreaterThan(0.01f));
            Assert.That(Vector3.Distance(rightUpper.position, rightUpperBeforeLeftMove), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(rightElbow.position, rightElbowBeforeLeftMove), Is.LessThan(0.001f));
            Assert.That(rightOppositeWristM, Is.LessThan(0.001f));
            Assert.That(leftUpperLengthErrorM, Is.LessThan(0.001f));
            Assert.That(leftForearmLengthErrorM, Is.LessThan(0.001f));

            Vector3 leftUpperBeforeRightMove = leftUpper.position;
            Vector3 leftElbowBeforeRightMove = leftElbow.position;
            Vector3 leftWristBeforeRightMove = leftWrist.position;
            Vector3 rightElbowBeforeRightMove = rightElbow.position;
            Vector3 rightWristBeforeRightMove = rightWrist.position;
            Quaternion rightUpperRotationBeforeRightMove = rightUpper.rotation;
            UpperLimbJointAngles rightTarget = controller.RightCurrent;
            rightTarget.shoulderFlexionDeg += 22f;
            rightTarget.shoulderAbductionDeg -= 7f;
            rightTarget.elbowFlexionDeg = Mathf.Max(rightGeometry.restElbowFlexionDeg, rightTarget.elbowFlexionDeg) + 10f;
            Assert.IsTrue(controller.TrySetJointAngles(
                SeatedHandSide.Right, rightTarget, out _, out _), controller.LastAdmissionError);
            for (int i = 0; i < 60; i++) yield return null;
            float rightElbowMoveM = Vector3.Distance(rightElbow.position, rightElbowBeforeRightMove);
            float rightWristMoveM = Vector3.Distance(rightWrist.position, rightWristBeforeRightMove);
            float leftOppositeWristM = Vector3.Distance(leftWrist.position, leftWristBeforeRightMove);
            float rightUpperLengthErrorM = Mathf.Abs(
                Vector3.Distance(rightUpper.position, rightElbow.position) - rightGeometry.upperArmLengthM);
            float rightForearmLengthErrorM = Mathf.Abs(
                Vector3.Distance(rightElbow.position, rightWrist.position) - rightGeometry.forearmLengthM);
            float rightUpperRotationDeg = Quaternion.Angle(rightUpper.rotation, rightUpperRotationBeforeRightMove);
            Assert.That(Vector3.Distance(rightUpper.position, rightUpperBeforeLeftMove), Is.LessThan(0.001f));
            Assert.That(rightUpperRotationDeg, Is.GreaterThan(1f));
            Assert.That(rightElbowMoveM, Is.GreaterThan(0.01f));
            Assert.That(rightWristMoveM, Is.GreaterThan(0.01f));
            Assert.That(Vector3.Distance(leftUpper.position, leftUpperBeforeRightMove), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(leftElbow.position, leftElbowBeforeRightMove), Is.LessThan(0.001f));
            Assert.That(leftOppositeWristM, Is.LessThan(0.001f));
            Assert.That(rightUpperLengthErrorM, Is.LessThan(0.001f));
            Assert.That(rightForearmLengthErrorM, Is.LessThan(0.001f));

            float[] leftControls = OpenHandControls();
            leftControls[5] = 0.92f;
            Assert.IsTrue(controller.TrySetHandControls(SeatedHandSide.Left, leftControls));
            for (int i = 0; i < 3; i++) yield return null;

            Assert.AreSame(provider, router.ActiveProviderLeft,
                "The existing router did not route the active left finger-control source.");
            Assert.AreNotSame(provider, router.ActiveProviderRight,
                "A left-only source must not capture the other hand.");
            Assert.IsTrue(controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame motion));
            Assert.IsTrue(motion.isValid);
            Assert.Greater(motion.epoch, 0);
            Assert.Greater(motion.revision, 0);
            Assert.Greater(motion.timestampS, 0d);
            Assert.IsTrue(provider.TryGetSample(SeatedHandSide.Left, out UpperLimbHandPoseProvider.Sample sample));
            Assert.IsTrue(sample.isValid);
            Assert.AreEqual("manual", sample.sourceCategory);
            Assert.AreEqual(controller.sourceId, sample.sourceId);
            Assert.AreEqual(motion.epoch, sample.epoch);
            Assert.AreEqual(motion.revision, sample.revision);
            Assert.IsTrue(sample.hasWrist);
            float wristHandResidualM = Vector3.Distance(handPair.leftWrist.transform.position, leftWrist.position);
            Assert.That(wristHandResidualM, Is.LessThan(0.001f),
                "The existing Elena hand wrist did not follow the solved body wrist.");

            var evidence = new UpperLimbR58PlayModeEvidence
            {
                schemaVersion = 1,
                unityVersion = Application.unityVersion,
                baselineCommit = "50a69610f9e31c1f588e11db49360a1c883a38ef",
                sourceCommit = "10feb1a62dea89160c8570dbb1bcfacdf23d96d3",
                simulatedSoftwareOnly = true,
                leftWristMoveM = leftWristMoveM,
                rightElbowMoveM = rightElbowMoveM,
                rightWristMoveM = rightWristMoveM,
                leftOppositeWristDriftDuringRightM = leftOppositeWristM,
                rightOppositeWristDriftDuringLeftM = rightOppositeWristM,
                leftUpperLengthErrorM = leftUpperLengthErrorM,
                leftForearmLengthErrorM = leftForearmLengthErrorM,
                rightUpperLengthErrorM = rightUpperLengthErrorM,
                rightForearmLengthErrorM = rightForearmLengthErrorM,
                wristHandResidualM = wristHandResidualM,
                rightUpperRotationDeg = rightUpperRotationDeg,
                routePreservedExistingProvider = RouterContains(router, priorProvider),
                leftProviderSelected = ReferenceEquals(provider, router.ActiveProviderLeft),
                rightProviderNotCaptured = !ReferenceEquals(provider, router.ActiveProviderRight),
                inputSourceId = sample.sourceId,
                inputSourceCategory = sample.sourceCategory,
                inputProvenance = sample.provenance.ToString(),
                epoch = sample.epoch,
                revision = sample.revision,
                timestampS = sample.timestampS,
                fingerControls20 = sample.controls20
            };
            string evidencePath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "evidence", "R58", "upper-limb-r58-playmode-evidence.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(evidencePath));
            File.WriteAllText(evidencePath, JsonUtility.ToJson(evidence, true));

            Assert.IsTrue(controller.CancelHandControls(SeatedHandSide.Left));
            Assert.IsTrue(provider.TryGetSample(SeatedHandSide.Left, out sample));
            Assert.IsTrue(sample.isCancelled);
            Assert.AreEqual("Upper-limb hand-control cancellation.", sample.cancellationReason);
            yield return null;
            yield return null;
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
        }

        static bool RouterContains(HandInputRouter router, IHandPoseProvider provider)
        {
            if (!router || router.providers == null) return false;
            for (int i = 0; i < router.providers.Length; i++)
                if (ReferenceEquals(router.providers[i], provider)) return true;
            return false;
        }

        static float[] OpenHandControls()
        {
            var result = new float[20];
            result[3] = result[7] = result[11] = result[15] = result[19] = 0.5f;
            return result;
        }

    }

    [Serializable]
    public sealed class UpperLimbR58PlayModeEvidence
    {
        public int schemaVersion;
        public string unityVersion;
        public string baselineCommit;
        public string sourceCommit;
        public bool simulatedSoftwareOnly;
        public float leftWristMoveM;
        public float rightElbowMoveM;
        public float rightWristMoveM;
        public float leftOppositeWristDriftDuringRightM;
        public float rightOppositeWristDriftDuringLeftM;
        public float leftUpperLengthErrorM;
        public float leftForearmLengthErrorM;
        public float rightUpperLengthErrorM;
        public float rightForearmLengthErrorM;
        public float wristHandResidualM;
        public float rightUpperRotationDeg;
        public bool routePreservedExistingProvider;
        public bool leftProviderSelected;
        public bool rightProviderNotCaptured;
        public string inputSourceId;
        public string inputSourceCategory;
        public string inputProvenance;
        public long epoch;
        public long revision;
        public double timestampS;
        public float[] fingerControls20;
    }

    public sealed class R58InactiveHandPoseProvider : MonoBehaviour, IHandPoseProvider
    {
        public string ProviderName => "R58 preservation sentinel";
        public bool IsActive => false;
        public string SourceCategory => "manual";
        public float[] GetPose(SeatedHandSide side) => null;
        public bool TryGetWrist(SeatedHandSide side, out Vector3 worldPosition, out Quaternion worldRotation)
        {
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            return false;
        }
    }
}
#endif
