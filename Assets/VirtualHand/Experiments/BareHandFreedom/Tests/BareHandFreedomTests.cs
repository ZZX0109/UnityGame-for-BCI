using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Hands.ProviderImplementation;
using UnityEngine.XR.OpenXR;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class BareHandFreedomTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandFreedomLab.unity";
        const string DualArmsScenePath = "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity";
        const string FixtureId = "Neuralife Bare Hand Test Provider";

        [Test]
        public void MeasuresEachIndexJointSeparately()
        {
            var hand = new BareHandJointFrame();
            SetWrist(hand);
            SetFinger(hand, 1, 10f, 70f, 24f);

            var bend = hand.GetFingerAngles(1);
            Assert.That(bend.Base, Is.EqualTo(10f).Within(0.02f));
            Assert.That(bend.Middle, Is.EqualTo(70f).Within(0.02f));
            Assert.That(bend.Distal, Is.EqualTo(24f).Within(0.02f));
            Assert.That(float.IsNaN(hand.GetFingerAngles(2).Middle), Is.True);
        }

        [TestCase(HandGestureType.Open)]
        [TestCase(HandGestureType.Fist)]
        [TestCase(HandGestureType.Point)]
        [TestCase(HandGestureType.Pinch)]
        public void RecognizesGesturesFromJointGeometry(HandGestureType expected)
        {
            var hand = new BareHandJointFrame();
            SetWrist(hand);
            for (int i = 1; i <= 4; i++)
            {
                bool curled = expected == HandGestureType.Fist || (expected == HandGestureType.Point && i > 1);
                SetFinger(hand, i, curled ? 27f : 0f, curled ? 70f : 0f, curled ? 40f : 0f);
            }

            if (expected == HandGestureType.Pinch)
            {
                Assert.That(hand.TryGetJoint(XRHandJointID.IndexTip, out Pose tip), Is.True);
                hand.SetJoint(XRHandJointID.ThumbTip, tip);
                Assert.That(hand.PinchDistanceM, Is.Zero);
            }

            Assert.That(hand.Classify(false), Is.EqualTo(expected));
            hand.Expire(1.2, 0.15);
            Assert.That(hand.IsTracked, Is.False);
            Assert.That(hand.Classify(false), Is.EqualTo(HandGestureType.None));
        }

        [Test]
        public void ReadsSdkFramesAndClearsOnlyTheHandThatIsLost()
        {
            var descriptors = new List<XRHandSubsystemDescriptor>();
            SubsystemManager.GetSubsystemDescriptors(descriptors);
            if (descriptors.All(descriptor => descriptor.id != FixtureId))
            {
                XRHandSubsystemDescriptor.Register(new XRHandSubsystemDescriptor.Cinfo
                {
                    id = FixtureId,
                    providerType = typeof(BareHandFixtureProvider)
                });
                SubsystemManager.GetSubsystemDescriptors(descriptors);
            }

            var subsystem = descriptors.Single(descriptor => descriptor.id == FixtureId).Create();
            try
            {
                BareHandFixtureProvider.LeftTracked = true;
                subsystem.Start();
                var flags = subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                var left = new BareHandJointFrame();
                var right = new BareHandJointFrame();
                ReadSides(subsystem, flags, left, right, 1.0);

                Assert.That(left.ValidJointCount, Is.EqualTo(25));
                Assert.That(right.ValidJointCount, Is.EqualTo(26));
                Assert.That(left.TryGetJoint(XRHandJointID.IndexIntermediate, out _), Is.False);
                Assert.That(left.TryGetJoint(XRHandJointID.LittleTip, out Pose trackedTip), Is.True);
                Assert.That(trackedTip.position.x, Is.EqualTo(-0.2f));

                BareHandFixtureProvider.LeftTracked = false;
                flags = subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                ReadSides(subsystem, flags, left, right, 1.01);
                Assert.That(left.IsTracked, Is.False);
                Assert.That(left.ValidJointCount, Is.Zero);
                Assert.That(right.IsTracked, Is.True);
            }
            finally
            {
                subsystem.Destroy();
                BareHandFixtureProvider.LeftTracked = true;
            }
        }

        [Test]
        public void SceneUsesOnlyTheLiveHandSourceAndEnablesTheOpenXrFeature()
        {
            Assert.That(OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone)
                .GetFeature<HandTracking>().enabled, Is.True);

            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                GameObject[] roots = scene.GetRootGameObjects();
                var lab = roots.SelectMany(root => root.GetComponentsInChildren<BareHandFreedomLab>())
                    .Single();
                var source = roots.SelectMany(root => root.GetComponentsInChildren<BareHandTrackingSource>())
                    .Single();
                Assert.That(lab.source, Is.SameAs(source));
                Assert.That(lab.leftReadout.angles, Has.Length.EqualTo(4));
                Assert.That(lab.rightReadout.angles, Has.Length.EqualTo(4));
                Assert.That(roots.SelectMany(root => root.GetComponentsInChildren<HandInputRouter>(true)), Is.Empty);
                Assert.That(roots.SelectMany(root => root.GetComponentsInChildren<Collider>(true)), Is.Empty);
            }
            finally
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SkinnedHandFollowsWristAndFingerPoseAndHidesAfterTrackingLoss(bool left)
        {
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            var trackingSpace = new GameObject("Test tracking space");
            trackingSpace.transform.SetPositionAndRotation(new Vector3(1f, 0.25f, 2f), Quaternion.Euler(0f, 28f, 0f));
            var bakedMesh = new Mesh();
            try
            {
                var lab = scene.GetRootGameObjects().Select(root => root.GetComponent<BareHandFreedomLab>())
                    .Single(component => component);
                Transform mount = Object.Instantiate(left ? lab.leftHandSkin : lab.rightHandSkin,
                                                     trackingSpace.transform, false);
                Assert.That(mount.gameObject.activeSelf, Is.False);
                Assert.That(mount.GetComponentsInChildren<HandRigDriver>(true), Is.Empty);
                var bones = mount.GetComponentsInChildren<Transform>(true);
                var renderers = mount.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var renderer = renderers
                    .First(mesh => mesh.bones.Contains(BareHandSkin.FindBone(bones, XRHandJointID.IndexDistal)));
                var forearm = renderers.Single(mesh => mesh.name.StartsWith("Bare forearm skin"));
                const string skins = "Assets/VirtualHand/Models/ElenaFF/Generated/BareForearms/";
                Assert.That(AssetDatabase.GetAssetPath(renderer.sharedMesh), Is.EqualTo(skins + "ElenaPalms.asset"));
                Assert.That(AssetDatabase.GetAssetPath(forearm.sharedMesh),
                    Is.EqualTo("Assets/VirtualHand/Experiments/BareHandFreedom/" +
                        (left ? "AttachedForearm_L.asset" : "AttachedForearm_R.asset")));
                Assert.That(forearm.sharedMaterial, Is.SameAs(renderer.sharedMaterial));
                Assert.That(AssetDatabase.GetAssetPath(renderer.sharedMaterial),
                    Is.EqualTo("Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbReviewSkin.mat"));
                CollectionAssert.AreEqual(renderer.bones, forearm.bones);
                CollectionAssert.AreEqual(renderer.sharedMesh.bindposes, forearm.sharedMesh.bindposes);
                var hand = new BareHandSkin(mount, left);
                var authoredPositions = bones.Skip(1).Select(bone => bone.localPosition).ToArray();
                var authoredScales = bones.Select(bone => bone.localScale).ToArray();
                Vector3[] reference = Enumerable.Range(0, BareHandJointFrame.JointCount)
                    .Select(XRHandJointIDUtility.FromIndex)
                    .Select(joint => mount.InverseTransformPoint(BareHandSkin.FindBone(bones, joint).position))
                    .ToArray();
                var wrist = new Pose(new Vector3(0.16f, 0.23f, 0.55f), Quaternion.Euler(-15f, 42f, 21f));
                var frame = new BareHandJointFrame();
                SetSkinTestPose(frame, reference, wrist, Quaternion.identity);
                hand.Apply(frame);
                Assert.That(renderer.enabled && renderer.gameObject.activeInHierarchy, Is.True);
                Assert.That(Quaternion.Angle(mount.localRotation, wrist.rotation), Is.LessThan(0.1f));
                renderer.BakeMesh(bakedMesh);
                Vector3[] openVertices = bakedMesh.vertices;
                Assert.That(openVertices, Is.Not.Empty);

                SetSkinTestPose(frame, reference, wrist, Quaternion.Euler(60f, 0f, 0f));
                hand.Apply(frame);
                foreach (var joint in new[] { XRHandJointID.Wrist, XRHandJointID.IndexDistal,
                                              XRHandJointID.IndexTip, XRHandJointID.LittleDistal })
                {
                    Assert.That(frame.TryGetJoint(joint, out Pose pose), Is.True);
                    Vector3 expected = mount.parent.TransformPoint(pose.position);
                    Assert.That(Vector3.Distance(BareHandSkin.FindBone(bones, joint).position, expected),
                                Is.LessThan(0.001f), joint.ToString());
                }
                renderer.BakeMesh(bakedMesh);
                Vector3[] bentVertices = bakedMesh.vertices;
                Assert.That(bentVertices.Length, Is.EqualTo(openVertices.Length));
                Assert.That(bentVertices.Where((point, index) =>
                    Vector3.Distance(point, openVertices[index]) > 0.005f), Is.Not.Empty);

                var largerTrackedHand = reference.Select(position => position * 1.30f).ToArray();
                SetSkinTestPose(frame, largerTrackedHand, wrist, Quaternion.Euler(60f, 0f, 0f));
                hand.Apply(frame);
                Assert.That(mount.gameObject.activeSelf, Is.True);
                CollectionAssert.AreEqual(authoredPositions, bones.Skip(1).Select(bone => bone.localPosition).ToArray());
                CollectionAssert.AreEqual(authoredScales, bones.Select(bone => bone.localScale).ToArray());

                frame.Clear();
                hand.Apply(frame);
                Assert.That(mount.gameObject.activeSelf, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(bakedMesh);
                Object.DestroyImmediate(trackingSpace);
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
            }
        }

        [UnityTest]
        public IEnumerator LiveHandSceneKeepsBothWristSeamsJoinedWhileTheFingersMove()
        {
            yield return new EnterPlayMode();
            EditorSceneManager.LoadSceneInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab = Object.FindObjectOfType<BareHandFreedomLab>();
            Assert.That(lab, Is.Not.Null);
            lab.enabled = false;

            foreach (bool left in new[] { true, false })
            {
                Transform mount = left ? lab.leftHandSkin : lab.rightHandSkin;
                var rig = new BareHandSkin(mount, left);
                var renderers = mount.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var forearm = renderers.Single(mesh => mesh.name.StartsWith("Bare forearm skin"));
                var palm = renderers.Single(renderer => renderer != forearm);
                var wrist = new Pose(new Vector3(left ? -0.12f : 0.12f, 0.1f, 0.35f),
                                     Quaternion.Euler(-31f, 26f, left ? 66f : -66f));
                var frame = new BareHandJointFrame();
                var bones = mount.GetComponentsInChildren<Transform>(true);
                var reference = Enumerable.Range(0, BareHandJointFrame.JointCount)
                    .Select(XRHandJointIDUtility.FromIndex)
                    .Select(joint => mount.InverseTransformPoint(BareHandSkin.FindBone(bones, joint).position))
                    .ToArray();

                foreach (float bend in new[] { 0f, 65f, 88f })
                {
                    SetSkinTestPose(frame, reference, wrist, Quaternion.Euler(bend, 0f, 0f));
                    rig.Apply(frame);
                    yield return null;
                    Assert.That(palm.enabled && forearm.enabled, Is.True);
                    AssertWristRimsMeet(forearm, palm);
                }

                frame.Clear();
                rig.Apply(frame);
                yield return null;
                Assert.That(palm.gameObject.activeInHierarchy || forearm.gameObject.activeInHierarchy, Is.False);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SystemOverlayPausesCaptureWithoutSkippingTasksOrChangingRawTime()
        {
            yield return new EnterPlayMode();
            EditorSceneManager.LoadSceneInPlayMode(DualArmsScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab = Object.FindObjectOfType<BareHandFreedomLab>();
            lab.enabled = false;
            var body = lab.dualArms.GetComponent<FullBodyPoseController>();
            var left = new BareHandJointFrame();
            var right = new BareHandJointFrame();
            SetSkinTestPose(left, DualArmFixtureJoints(body.leftWrist, true, out _),
                new Pose(new Vector3(-.22f, -.29f, .33f), Quaternion.identity), Quaternion.identity);
            SetSkinTestPose(right, DualArmFixtureJoints(body.rightWrist, false, out _),
                new Pose(new Vector3(.22f, -.29f, .33f), Quaternion.identity), Quaternion.identity);
            string folder = Directory.CreateDirectory(Path.Combine(Application.temporaryCachePath,
                System.Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                using (var session = new HandMappingSession(lab.dualArms, folder, false, false, true, false))
                {
                    Assert.IsFalse(session.Step(left, right, 1, false));
                    session.Step(left, right, 2, true);
                    Assert.That(session.Label, Does.StartWith("T01"));
                    session.Step(left, right, 25.5, true);
                    Assert.That(session.Label, Does.StartWith("T05"));
                    Assert.IsFalse(session.Step(left, right, 25.52, false));
                    Assert.IsFalse(session.Step(left, right, 36.5, false));
                    using (var stream = new FileStream(Directory.GetFiles(folder).Single(),
                        FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(stream))
                        Assert.AreEqual(4, reader.ReadToEnd().Count(c => c == '\n'));
                    session.Step(left, right, 36.66, true);
                    Assert.That(session.Label, Does.StartWith("T05"));
                    session.SuspendCapture(); // Android background without any intervening Step
                    session.SuspendCapture();
                    session.Step(left, right, 136.66, true);
                    Assert.That(session.Label, Does.StartWith("T05"));
                    session.Step(left, right, 138.25, true);
                    Assert.That(session.Label, Does.StartWith("T06"));
                    left.Clear();
                    right.Clear();
                    session.Step(left, right, 179, true);
                    Assert.That(session.Label, Does.StartWith("T14"));
                    session.Step(left, right, 184, true);
                    Assert.That(session.Label, Does.StartWith("采集结束"));
                }
                var rows = File.ReadLines(Directory.GetFiles(folder).Single())
                    .Select(line => JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(line)).ToArray();
                Assert.AreEqual(12, rows.Length);
                for (int i = 0; i < rows.Length; i += 2)
                {
                    Assert.AreEqual(rows[i].activeSeconds, rows[i+1].activeSeconds);
                    Assert.AreEqual(rows[i].taskNumber, rows[i+1].taskNumber);
                }
                Assert.AreEqual(36.66, rows[4].time, .0001);
                Assert.AreEqual(136.66, rows[6].time, .0001);
                Assert.AreEqual(23.5, rows[6].activeSeconds, .0001);
                Assert.AreEqual(5, rows[6].taskNumber);
                Assert.AreEqual(14, rows[10].taskNumber);
                Assert.IsFalse(rows[10].valid.Any(v => v));

                // The short, one-hand capture has no guided tasks but uses the same clock.
                SetWrist(left);
                using (var session = new HandMappingSession(lab.dualArms, folder, false, true, false, false))
                {
                    session.Step(left, right, 1, true);
                    session.Step(left, right, 15, true);
                    session.Step(left, right, 15.1, false);
                    session.Step(left, right, 70, true);
                    Assert.That(session.Label, Does.Contain("剩余 1 秒"));
                    session.Step(left, right, 71, true);
                    Assert.That(session.Label, Does.StartWith("采集结束"));
                }
            }
            finally
            {
                foreach (string file in Directory.GetFiles(folder, "live-hands-*.jsonl")) File.Delete(file);
                Directory.Delete(folder);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ReleasedDualArmsFollowTrackedHandsAndKeepBothSkinConnections()
        {
            yield return new EnterPlayMode();
            EditorSceneManager.LoadSceneInPlayMode(DualArmsScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab = Object.FindObjectOfType<BareHandFreedomLab>();
            Assert.That(lab.dualArms, Is.Not.Null);
            lab.enabled = false;
            var body = lab.dualArms.GetComponent<FullBodyPoseController>();
            var twist = body.GetComponent<UpperLimbForearmSkinTwist>();
            Assert.That(twist.IsBound, Is.True);
            var leftPalm = body.leftWrist.GetComponentInChildren<HandRigDriver>().GetComponentInChildren<SkinnedMeshRenderer>();
            var rightPalm = body.rightWrist.GetComponentInChildren<HandRigDriver>().GetComponentInChildren<SkinnedMeshRenderer>();
            var leftUpper = twist.proximalSkin.transform.Find("Left upper arm skin").GetComponent<SkinnedMeshRenderer>();
            var rightUpper = twist.proximalSkin.transform.Find("Right upper arm skin").GetComponent<SkinnedMeshRenderer>();
            Assert.That(leftUpper.sharedMesh.triangles.Length + rightUpper.sharedMesh.triangles.Length,
                Is.EqualTo(twist.proximalSkin.sharedMesh.triangles.Length));
            Assert.That(leftUpper.sharedMaterial, Is.SameAs(leftPalm.sharedMaterial));
            Assert.That(rightUpper.sharedMaterial, Is.SameAs(rightPalm.sharedMaterial));

            var leftBasis = DualArmFixtureJoints(body.leftWrist, true, out Transform leftTrackedWrist);
            var rightBasis = DualArmFixtureJoints(body.rightWrist, false, out Transform rightTrackedWrist);
            float leftLength = Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position);
            float rightLength = Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position);
            float leftForearmLength = Vector3.Distance(body.leftElbow.position, body.leftWrist.position);
            float rightForearmLength = Vector3.Distance(body.rightElbow.position, body.rightWrist.position);
            var left = new BareHandJointFrame();
            var right = new BareHandJointFrame();
            for (int step = 0; step < 3; step++)
            {
                var leftWrist = new Pose(new Vector3(-0.22f, -0.29f + step * 0.045f, 0.33f - step * 0.04f),
                    Quaternion.Euler(-12f - step * 12f, -22f, 44f - step * 31f));
                var rightWrist = new Pose(new Vector3(0.22f, -0.29f + step * 0.030f, 0.32f + step * 0.04f),
                    Quaternion.Euler(-14f + step * 10f, 18f, -42f + step * 27f));
                SetSkinTestPose(left, leftBasis, leftWrist, Quaternion.Euler(28f * step, 0f, 0f));
                SetSkinTestPose(right, rightBasis, rightWrist, Quaternion.identity);
                lab.dualArms.Apply(left, right);
                yield return null;

                if (step == 0)
                {
                    using (var trace = new System.IO.StringWriter())
                    {
                        lab.dualArms.WriteContactFrame(trace, left, right, 1.0);
                        string[] rows = trace.ToString().Split(
                            new[] { '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
                        Assert.That(rows, Has.Length.EqualTo(2));
                        StringAssert.Contains("\"side\":\"Left\"", rows[0]);
                        StringAssert.Contains("\"side\":\"Right\"", rows[1]);
                        StringAssert.Contains("\"tracked\":[", rows[0]);
                        StringAssert.Contains("\"model\":[", rows[0]);
                        StringAssert.Contains("\"modelVisible\":true", rows[0]);
                    }
                }

                Assert.That(body.GetComponentsInChildren<Renderer>().Count(r => r.enabled), Is.EqualTo(6));
                Assert.That(Vector3.Distance(leftWrist.position, leftTrackedWrist.position), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(rightWrist.position, rightTrackedWrist.position), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(body.leftUpperArm.position, body.leftElbow.position),
                    Is.EqualTo(leftLength).Within(0.0001f));
                Assert.That(Vector3.Distance(body.rightUpperArm.position, body.rightElbow.position),
                    Is.EqualTo(rightLength).Within(0.0001f));
                Assert.That(Vector3.Distance(body.leftElbow.position, body.leftWrist.position),
                    Is.EqualTo(leftForearmLength).Within(0.0001f));
                Assert.That(Vector3.Distance(body.rightElbow.position, body.rightWrist.position),
                    Is.EqualTo(rightForearmLength).Within(0.0001f));
                AssertSkinRimsMeet(twist.leftForearmSkin, leftPalm, Vector2.up, true);
                AssertSkinRimsMeet(twist.rightForearmSkin, rightPalm, Vector2.up, true);
                AssertSkinRimsMeet(twist.leftForearmSkin, leftUpper, Vector2.right, true);
                AssertSkinRimsMeet(twist.rightForearmSkin, rightUpper, Vector2.right, true);
                if (step == 1) CaptureDualArmsPreview();
            }

            left.Clear();
            lab.dualArms.Apply(left, right);
            Assert.That(leftUpper.enabled || twist.leftForearmSkin.enabled || leftPalm.enabled, Is.False);
            Assert.That(rightUpper.enabled && twist.rightForearmSkin.enabled && rightPalm.enabled, Is.True);
            // T14. The newly visible hand must not retain a contact or stale twist.
            var recovered = new Pose(new Vector3(-.21f, -.23f, .34f), Quaternion.Euler(-8, 15, 90));
            SetSkinTestPose(left, leftBasis, recovered, Quaternion.identity);
            lab.dualArms.Apply(left, right);
            Assert.That(leftPalm.enabled && rightPalm.enabled, Is.True);
            Assert.That(Vector3.Distance(recovered.position, leftTrackedWrist.position), Is.LessThan(.001f));
            lab.dualArms.DrawOverlay(left, right);
            Assert.That(Object.FindObjectsOfType<LineRenderer>().Count(line =>
                line.enabled && line.sharedMaterial.shader.name == "Neuralife/HandTrackingOverlay"), Is.EqualTo(4));
            left.Clear();
            lab.dualArms.Apply(left, right);
            lab.dualArms.DrawOverlay(left, right);
            Assert.That(Object.FindObjectsOfType<LineRenderer>().Count(line =>
                line.enabled && line.sharedMaterial.shader.name == "Neuralife/HandTrackingOverlay"), Is.EqualTo(2));
            yield return new ExitPlayMode();
        }

        static Vector3[] DualArmFixtureJoints(Transform wrist, bool left, out Transform trackedWrist)
        {
            var bones = wrist.GetComponentInChildren<HandRigDriver>().GetComponentsInChildren<Transform>(true);
            trackedWrist = BareHandSkin.FindBone(bones, XRHandJointID.Wrist);
            Vector3 origin = trackedWrist.position;
            Vector3 middle = BareHandSkin.FindBone(bones, XRHandJointID.MiddleProximal).position;
            Vector3 index = BareHandSkin.FindBone(bones, XRHandJointID.IndexProximal).position;
            Vector3 little = BareHandSkin.FindBone(bones, XRHandJointID.LittleProximal).position;
            Assert.That(BareHandSkin.TryPalmRotation(middle - origin, little - index, left, out Quaternion basis), Is.True);
            var toLocal = Quaternion.Inverse(basis);
            return Enumerable.Range(0, BareHandJointFrame.JointCount)
                .Select(XRHandJointIDUtility.FromIndex)
                .Select(joint => toLocal * (BareHandSkin.FindBone(bones, joint).position - origin)).ToArray();
        }

        static void CaptureDualArmsPreview()
        {
            string path = System.Environment.GetEnvironmentVariable("NEURALIFE_DUAL_ARMS_PREVIEW");
            if (string.IsNullOrWhiteSpace(path)) return;
            var camera = new GameObject("Dual arms evidence camera").AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.046f, 0.074f, 0.115f);
            camera.orthographic = true;
            camera.orthographicSize = 0.32f;
            Vector3 focus = new Vector3(0f, -0.30f, 0.12f);
            Vector3 viewpoint = new Vector3(0.33f, 0.45f, 0.95f);
            camera.transform.SetPositionAndRotation(focus + viewpoint, Quaternion.LookRotation(-viewpoint));
            var target = RenderTexture.GetTemporary(1280, 720, 24);
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            var prior = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                System.IO.File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = prior;
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(image);
                Object.Destroy(camera.gameObject);
            }
        }

        static void AssertWristRimsMeet(SkinnedMeshRenderer forearm, SkinnedMeshRenderer palm) =>
            AssertSkinRimsMeet(forearm, palm, Vector2.up, false);

        static void AssertSkinRimsMeet(SkinnedMeshRenderer forearm, SkinnedMeshRenderer neighbor,
                                       Vector2 rim, bool bakeWithScale)
        {
            var armMesh = new Mesh();
            var adjacentMesh = new Mesh();
            try
            {
                forearm.BakeMesh(armMesh, bakeWithScale);
                neighbor.BakeMesh(adjacentMesh, bakeWithScale);
                var tags = forearm.sharedMesh.uv3;
                var active = neighbor.sharedMesh.triangles.Distinct();
                var adjacentPoints = adjacentMesh.vertices;
                var adjacentWorld = active.Select(index => neighbor.transform.TransformPoint(adjacentPoints[index])).ToArray();
                var armPoints = armMesh.vertices;
                float maxGap = 0f;
                for (int i = 0; i < tags.Length; i++)
                {
                    if (tags[i] != rim) continue;
                    var armPoint = forearm.transform.TransformPoint(armPoints[i]);
                    float closest = adjacentWorld.Min(point => (point - armPoint).sqrMagnitude);
                    maxGap = Mathf.Max(maxGap, Mathf.Sqrt(closest));
                }
                Assert.That(tags.Count(tag => tag == rim), Is.GreaterThan(24));
                Assert.That(maxGap, Is.LessThan(0.001f), forearm.name + " to " + neighbor.name + " gap in metres");
            }
            finally
            {
                Object.Destroy(armMesh);
                Object.Destroy(adjacentMesh);
            }
        }

        static void SetSkinTestPose(BareHandJointFrame frame, Vector3[] reference, Pose wrist, Quaternion bend)
        {
            frame.BeginFrame(1.0);
            Vector3 pivot = reference[XRHandJointID.IndexIntermediate.ToIndex()];
            for (int index = 0; index < reference.Length; index++)
            {
                var joint = XRHandJointIDUtility.FromIndex(index);
                bool bent = joint >= XRHandJointID.IndexIntermediate && joint <= XRHandJointID.IndexTip;
                Vector3 position = bent ? pivot + bend * (reference[index] - pivot) : reference[index];
                var rotation = bent ? wrist.rotation * bend : wrist.rotation;
                frame.SetJoint(joint, new Pose(wrist.position + wrist.rotation * position, rotation));
            }
        }

        static void ReadSides(XRHandSubsystem subsystem, XRHandSubsystem.UpdateSuccessFlags flags,
                              BareHandJointFrame left, BareHandJointFrame right, double time)
        {
            BareHandTrackingSource.ReadHand(subsystem.leftHand, left, flags,
                XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints, time);
            BareHandTrackingSource.ReadHand(subsystem.rightHand, right, flags,
                XRHandSubsystem.UpdateSuccessFlags.RightHandJoints, time);
        }

        static void SetWrist(BareHandJointFrame hand)
        {
            hand.BeginFrame(1.0);
            hand.SetJoint(XRHandJointID.Wrist, Pose.identity);
        }

        static void SetFinger(BareHandJointFrame hand, int finger, float startAngle, float middle, float distal)
        {
            var id = BareHandJointFrame.FingerStarts[finger];
            var position = new Vector3((2.5f - finger) * 0.025f, 0f, 0.012f);
            hand.SetJoint(id, new Pose(position, Quaternion.identity));
            position += Vector3.forward * 0.040f;
            hand.SetJoint(id + 1, new Pose(position, Quaternion.identity));
            float[] angles = { startAngle, startAngle + middle, startAngle + middle + distal };
            for (int i = 0; i < angles.Length; i++)
            {
                position += Quaternion.Euler(angles[i], 0f, 0f) * Vector3.forward * 0.025f;
                hand.SetJoint(id + 2 + i, new Pose(position, Quaternion.identity));
            }
        }
    }

    public sealed class BareHandFixtureProvider : XRHandSubsystemProvider
    {
        internal static bool LeftTracked = true;

        public override void Start() { }
        public override void Stop() { }
        public override void Destroy() { }

        public override void GetHandLayout(NativeArray<bool> jointsInLayout)
        {
            for (int i = 0; i < jointsInLayout.Length; i++) jointsInLayout[i] = true;
        }

        public override XRHandSubsystem.UpdateSuccessFlags TryUpdateHands(XRHandSubsystem.UpdateType updateType,
            ref Pose leftHandRootPose, NativeArray<XRHandJoint> leftHandJoints,
            ref Pose rightHandRootPose, NativeArray<XRHandJoint> rightHandJoints)
        {
            for (int i = 0; i < leftHandJoints.Length; i++)
            {
                var joint = XRHandJointIDUtility.FromIndex(i);
                var validity = joint == XRHandJointID.IndexIntermediate
                    ? XRHandJointTrackingState.None : XRHandJointTrackingState.Pose;
                leftHandJoints[i] = XRHandProviderUtility.CreateJoint(Handedness.Left, validity, joint,
                    new Pose(new Vector3(-0.2f, 0f, 0.5f + i * 0.01f), Quaternion.identity));
                rightHandJoints[i] = XRHandProviderUtility.CreateJoint(Handedness.Right,
                    XRHandJointTrackingState.Pose, joint,
                    new Pose(new Vector3(0.2f, 0f, 0.5f + i * 0.01f), Quaternion.identity));
            }
            leftHandRootPose = new Pose(new Vector3(-0.2f, 0f, 0.5f), Quaternion.identity);
            rightHandRootPose = new Pose(new Vector3(0.2f, 0f, 0.5f), Quaternion.identity);
            return LeftTracked ? XRHandSubsystem.UpdateSuccessFlags.All :
                XRHandSubsystem.UpdateSuccessFlags.RightHandJoints | XRHandSubsystem.UpdateSuccessFlags.RightHandRootPose;
        }
    }
}
