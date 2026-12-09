#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class ElbowSkinTwistPlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string Evidence = "NEURALIFE_ELBOW_REVIEW_EVIDENCE";

        [Serializable]
        sealed class Report
        {
            public UpperLimbJointAngles leftRequested;
            public UpperLimbJointAngles rightRequested;
            public int elbowVertices;
            public List<Sample> samples = new List<Sample>();
        }

        [Serializable]
        sealed class Sample
        {
            public float requestedPronationDeg;
            public UpperLimbJointAngles actualLeft;
            public UpperLimbJointAngles actualRight;
            public float originalElbowRmsMm;
            public float distributedElbowRmsMm;
            public float forearmJoinMaxMm;
            public float wristPositionDifferenceMm;
            public float wristOrientationDifferenceDeg;
        }

        [Serializable]
        sealed class WristReport
        {
            public UpperLimbJointAngles leftRequested;
            public UpperLimbJointAngles rightRequested;
            public List<WristSample> samples = new List<WristSample>();
        }

        [Serializable]
        sealed class WristSample
        {
            public UpperLimbJointAngles actualLeft;
            public float neutralSectionRadiusMm;
            public float originalSectionRadiusMm;
            public float correctedSectionRadiusMm;
            public float forearmJoinMaxMm;
            public float palmJoinMaxMm;
            public float wristPositionDifferenceMm;
            public float wristOrientationDifferenceDeg;
        }

        [UnityTest]
        public IEnumerator ScreenshotElbowAtBothLimitsKeepsItsShapeAndActualWristPose()
        {
            float previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            var baked = new Mesh();
            try
            {
                yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
                var controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                Assert.That(controller, Is.Not.Null);
                for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
                Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);

                var distribution = controller.GetComponent<UpperLimbForearmSkinTwist>();
                Assert.That(distribution != null && distribution.IsBound, Is.True);
                distribution.enabled = false;
                yield return null;
                var body = controller.bodyController;
                var skin = distribution.proximalSkin;
                var graft = distribution.leftForearmSkin;

                var screenshot = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 55.7f, shoulderAbductionDeg = 25.5f,
                    shoulderRotationDeg = 3f, elbowFlexionDeg = 18.5f,
                    forearmPronationDeg = 90f
                };
                var rightRequested = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 15f, shoulderAbductionDeg = -15f,
                    shoulderRotationDeg = 90f, elbowFlexionDeg = 29.5f
                };
                Assert.That(controller.TrySetJointAngles(SeatedHandSide.Right, rightRequested, out _, out _),
                    Is.True, controller.LastAdmissionError);
                var untwisted = screenshot;
                untwisted.forearmPronationDeg = 0f;
                var shouldersFirst = untwisted;
                shouldersFirst.elbowFlexionDeg = controller.LeftCurrent.elbowFlexionDeg;
                yield return Settle(controller, shouldersFirst);
                yield return Settle(controller, untwisted);

                Vector3[] neutralMesh = BakeWorld(skin, baked);
                int[] nearElbow = ElbowBand(skin, body.leftElbow, body.leftWrist);
                Assert.That(nearElbow.Length, Is.GreaterThanOrEqualTo(8),
                    "The comparison needs rendered vertices weighted to the left elbow.");
                int[] activeSkinVertices = skin.sharedMesh.triangles.Distinct().ToArray();
                var report = new Report { leftRequested = screenshot, rightRequested = rightRequested,
                    elbowVertices = nearElbow.Length };
                string directory = Environment.GetEnvironmentVariable(Evidence);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                foreach (float rotation in new[] { 90f, -90f })
                {
                    distribution.enabled = false;
                    yield return null;
                    var requested = untwisted;
                    requested.forearmPronationDeg = rotation;
                    yield return Settle(controller, requested);
                    Vector3 wristPosition = body.leftWrist.position;
                    Quaternion wristRotation = body.leftWrist.rotation;
                    Vector3[] previous = BakeWorld(skin, baked);
                    if (rotation > 0 && !string.IsNullOrEmpty(directory))
                        Capture(body, Path.Combine(directory, "before.png"));

                    distribution.enabled = true;
                    yield return null;
                    yield return null;
                    Assert.That(distribution.IsBound, Is.True);
                    Assert.That(controller.LeftCurrent.ApproximatelyEquals(requested, 0.15f), Is.True);
                    Vector3[] updated = BakeWorld(skin, baked);
                    var sample = new Sample
                    {
                        requestedPronationDeg = rotation,
                        actualLeft = controller.LeftCurrent,
                        actualRight = controller.RightCurrent,
                        originalElbowRmsMm = RmsMm(neutralMesh, previous, nearElbow),
                        distributedElbowRmsMm = RmsMm(neutralMesh, updated, nearElbow),
                        forearmJoinMaxMm = GapMm(graft, BakeWorld(graft, baked), updated, activeSkinVertices),
                        wristPositionDifferenceMm = 1000f * Vector3.Distance(wristPosition, body.leftWrist.position),
                        wristOrientationDifferenceDeg = Quaternion.Angle(wristRotation, body.leftWrist.rotation)
                    };
                    report.samples.Add(sample);
                    if (rotation > 0 && !string.IsNullOrEmpty(directory))
                        Capture(body, Path.Combine(directory, "after.png"));
                    if (!string.IsNullOrEmpty(directory))
                        File.WriteAllText(Path.Combine(directory, "elbow-review.json"),
                            JsonUtility.ToJson(report, true));

                    Assert.That(sample.originalElbowRmsMm, Is.GreaterThan(2f));
                    Assert.That(sample.distributedElbowRmsMm, Is.LessThan(sample.originalElbowRmsMm * 0.55f),
                        "Twist should move less skin immediately next to the elbow.");
                    Assert.That(sample.forearmJoinMaxMm, Is.LessThan(0.5f));
                    Assert.That(sample.wristPositionDifferenceMm, Is.LessThan(0.2f));
                    Assert.That(sample.wristOrientationDifferenceDeg, Is.LessThan(0.05f));
                }
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                Object.DestroyImmediate(baked);
            }
        }

        [UnityTest]
        public IEnumerator ScreenshotWristAtExtensionAndFlexionKeepsItsThicknessAndSeams()
        {
            float previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            var baked = new Mesh();
            try
            {
                yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
                var controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                Assert.That(controller, Is.Not.Null);
                for (int i = 0; i < 180 && !controller.IsReady; i++) yield return null;
                Assert.That(controller.IsReady, Is.True, controller.LastAdmissionError);

                var roll = controller.GetComponent<UpperLimbForearmSkinTwist>();
                Assert.That(roll != null && roll.IsBound, Is.True);
                var graft = roll.leftForearmSkin;
                var bend = graft.GetComponent<UpperLimbWristSkinBend>();
                Assert.That(bend != null && bend.IsBound, Is.True, "The wrist skin did not bind.");
                var wrist = controller.bodyController.leftWrist;
                var palm = wrist.GetComponentInChildren<HandRigDriver>().GetComponentInChildren<SkinnedMeshRenderer>();
                bend.enabled = false;
                yield return null;

                var report = new WristReport
                {
                    leftRequested = new UpperLimbJointAngles
                    {
                        shoulderFlexionDeg = 55.7f, shoulderAbductionDeg = 25.5f, shoulderRotationDeg = 3f,
                        elbowFlexionDeg = 18.5f, forearmPronationDeg = 90f, wristFlexionDeg = -70f
                    },
                    rightRequested = new UpperLimbJointAngles
                    {
                        shoulderFlexionDeg = 15f, shoulderAbductionDeg = -15f,
                        shoulderRotationDeg = 90f, elbowFlexionDeg = 29.5f
                    }
                };
                Assert.That(controller.TrySetJointAngles(SeatedHandSide.Right, report.rightRequested, out _, out _),
                    Is.True, controller.LastAdmissionError);
                var straight = report.leftRequested;
                straight.wristFlexionDeg = 0f;
                straight.forearmPronationDeg = 0f;
                var shouldersFirst = straight;
                shouldersFirst.elbowFlexionDeg = controller.LeftCurrent.elbowFlexionDeg;
                yield return Settle(controller, shouldersFirst);
                yield return Settle(controller, straight);
                straight.forearmPronationDeg = report.leftRequested.forearmPronationDeg;
                yield return Settle(controller, straight);

                var weights = graft.sharedMesh.boneWeights;
                int[] section = Enumerable.Range(0, weights.Length)
                    .Where(i => Mathf.Abs(ForearmWeight(weights[i]) - 0.5f) < 0.025f).ToArray();
                Assert.That(section.Length, Is.GreaterThanOrEqualTo(24));
                float neutralRadius = SectionRadiusMm(BakeWorld(graft, baked), section);
                int[] donorVertices = roll.proximalSkin.sharedMesh.triangles.Distinct().ToArray();
                int[] palmVertices = palm.sharedMesh.triangles.Distinct().ToArray();
                string directory = Environment.GetEnvironmentVariable(Evidence);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                foreach (float angle in new[] { -70f, 60f })
                {
                    bend.enabled = false;
                    var target = straight;
                    target.wristFlexionDeg = angle;
                    yield return Settle(controller, target);
                    Vector3 wristPosition = wrist.position;
                    Quaternion wristRotation = wrist.rotation;
                    float originalRadius = SectionRadiusMm(BakeWorld(graft, baked), section);
                    if (angle < 0 && !string.IsNullOrEmpty(directory))
                        Capture(controller.bodyController, Path.Combine(directory, "wrist-before.png"), true);

                    bend.enabled = true;
                    yield return null;
                    yield return null;
                    Assert.That(bend.IsBound, Is.True);
                    Vector3[] updated = BakeWorld(graft, baked);
                    var sample = new WristSample
                    {
                        actualLeft = controller.LeftCurrent,
                        neutralSectionRadiusMm = neutralRadius,
                        originalSectionRadiusMm = originalRadius,
                        correctedSectionRadiusMm = SectionRadiusMm(updated, section),
                        forearmJoinMaxMm = GapMm(graft, updated, BakeWorld(roll.proximalSkin, baked), donorVertices),
                        palmJoinMaxMm = GapMm(graft, updated, BakeWorld(palm, baked), palmVertices, Vector2.up),
                        wristPositionDifferenceMm = 1000f * Vector3.Distance(wristPosition, wrist.position),
                        wristOrientationDifferenceDeg = Quaternion.Angle(wristRotation, wrist.rotation)
                    };
                    report.samples.Add(sample);
                    if (angle < 0 && !string.IsNullOrEmpty(directory))
                        Capture(controller.bodyController, Path.Combine(directory, "wrist-after.png"), true);
                    if (!string.IsNullOrEmpty(directory))
                        File.WriteAllText(Path.Combine(directory, "wrist-review.json"), JsonUtility.ToJson(report, true));

                    Assert.That(sample.actualLeft.ApproximatelyEquals(target, 0.10f), Is.True);
                    Assert.That(sample.correctedSectionRadiusMm, Is.GreaterThan(sample.originalSectionRadiusMm),
                        "The skin section must retain more of its thickness when the wrist bends.");
                    Assert.That(sample.forearmJoinMaxMm, Is.LessThan(0.5f));
                    Assert.That(sample.palmJoinMaxMm, Is.LessThan(0.5f));
                    Assert.That(sample.wristPositionDifferenceMm, Is.LessThan(0.2f));
                    Assert.That(sample.wristOrientationDifferenceDeg, Is.LessThan(0.05f));
                }
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                Object.DestroyImmediate(baked);
            }
        }

        static IEnumerator Settle(BilateralUpperLimbController controller, UpperLimbJointAngles requested)
        {
            Assert.That(controller.TrySetJointAngles(SeatedHandSide.Left, requested, out _, out bool clamped),
                Is.True, controller.LastAdmissionError);
            Assert.That(clamped, Is.False);
            for (int i = 0; i < 360; i++)
            {
                yield return null;
                if (controller.LeftCurrent.ApproximatelyEquals(requested, 0.04f)) yield break;
            }
            Assert.Fail("Screenshot target not reached. Requested " + JsonUtility.ToJson(requested) +
                ", applied " + JsonUtility.ToJson(controller.LeftCurrent));
        }

        static int[] ElbowBand(SkinnedMeshRenderer skin, Transform elbow, Transform wrist)
        {
            var mesh = skin.sharedMesh;
            int elbowIndex = Array.IndexOf(skin.bones, elbow);
            int wristIndex = Array.IndexOf(skin.bones, wrist);
            Vector3 elbowBind = mesh.bindposes[elbowIndex].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 wristBind = mesh.bindposes[wristIndex].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 axisOverLength = (wristBind - elbowBind) / (wristBind - elbowBind).sqrMagnitude;
            var points = mesh.vertices;
            var weights = mesh.boneWeights;
            return mesh.triangles.Distinct().Where(i =>
            {
                float axial = Vector3.Dot(points[i] - elbowBind, axisOverLength);
                BoneWeight influence = weights[i];
                float elbowWeight = (influence.boneIndex0 == elbowIndex ? influence.weight0 : 0f) +
                    (influence.boneIndex1 == elbowIndex ? influence.weight1 : 0f) +
                    (influence.boneIndex2 == elbowIndex ? influence.weight2 : 0f) +
                    (influence.boneIndex3 == elbowIndex ? influence.weight3 : 0f);
                return axial > -0.12f && axial < 0.16f && elbowWeight > 0.2f;
            }).ToArray();
        }

        static Vector3[] BakeWorld(SkinnedMeshRenderer skin, Mesh target)
        {
            skin.BakeMesh(target, true);
            return target.vertices.Select(skin.transform.TransformPoint).ToArray();
        }

        static float RmsMm(Vector3[] a, Vector3[] b, int[] band) =>
            1000f * Mathf.Sqrt(band.Sum(i => (a[i] - b[i]).sqrMagnitude) / band.Length);

        static float ForearmWeight(BoneWeight weight) =>
            (weight.boneIndex0 == 0 ? weight.weight0 : 0f) + (weight.boneIndex1 == 0 ? weight.weight1 : 0f) +
            (weight.boneIndex2 == 0 ? weight.weight2 : 0f) + (weight.boneIndex3 == 0 ? weight.weight3 : 0f);

        static float SectionRadiusMm(Vector3[] vertices, int[] section)
        {
            Vector3 center = section.Aggregate(Vector3.zero, (sum, i) => sum + vertices[i]) / section.Length;
            return 1000f * Mathf.Sqrt(section.Sum(i => (vertices[i] - center).sqrMagnitude) / section.Length);
        }

        static float GapMm(SkinnedMeshRenderer graft, Vector3[] graftVertices, Vector3[] donorVertices,
            int[] activeDonorVertices, Vector2? role = null)
        {
            Vector2[] roles = graft.sharedMesh.uv3;
            float maximum = 0;
            int count = 0;
            for (int i = 0; i < roles.Length; i++)
            {
                if (roles[i] != (role ?? Vector2.right)) continue;
                count++;
                float nearest = float.PositiveInfinity;
                foreach (int j in activeDonorVertices)
                    nearest = Mathf.Min(nearest, (graftVertices[i] - donorVertices[j]).sqrMagnitude);
                maximum = Mathf.Max(maximum, Mathf.Sqrt(nearest));
            }
            Assert.That(count, Is.GreaterThan(24));
            return 1000f * maximum;
        }

        static void Capture(FullBodyPoseController body, string path, bool wrist = false)
        {
            var labCamera = Object.FindObjectOfType<UpperLimbLabCamera>().controlledCamera;
            foreach (string marker in new[] { "LabFloor", "LeftWristTarget", "RightWristTarget",
                "LeftSpatialTouchGoal", "RightSpatialTouchGoal" })
            {
                GameObject item = GameObject.Find(marker);
                if (item && item.TryGetComponent(out Renderer renderer))
                    renderer.enabled = false;
            }
            var camera = new GameObject("Elbow review evidence camera").AddComponent<Camera>();
            camera.CopyFrom(labCamera);
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.075f, 0.10f, 0.15f);
            camera.orthographic = true;
            camera.orthographicSize = wrist ? 0.14f : 0.24f;
            Vector3 aim = Vector3.LerpUnclamped(body.leftElbow.position, body.leftWrist.position, wrist ? 1.07f : 0.22f);
            Vector3 offset = wrist ? new Vector3(-0.22f, 0.12f, 0.83f) : new Vector3(-0.45f, 0.18f, 0.80f);
            camera.transform.SetPositionAndRotation(aim + offset, Quaternion.LookRotation(-offset));
            var surface = new RenderTexture(1100, 660, 24) { antiAliasing = 4 };
            var pixels = new Texture2D(surface.width, surface.height, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                camera.targetTexture = surface;
                camera.Render();
                RenderTexture.active = surface;
                pixels.ReadPixels(new Rect(0, 0, surface.width, surface.height), 0, 0);
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(surface);
                Object.DestroyImmediate(pixels);
            }
        }
    }
}
#endif
