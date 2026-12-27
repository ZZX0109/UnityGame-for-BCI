using System.Collections;
using System.Collections.Generic;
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

                BareHandFixtureProvider.LeftTracked = true;
                flags = subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                ReadSides(subsystem, flags, left, right, 1.02);
                Assert.That(left.IsTracked && right.IsTracked, Is.True);
                Assert.That(left.ValidJointCount, Is.EqualTo(25));
                Assert.That(right.ValidJointCount, Is.EqualTo(26));
                Assert.That(left.TryGetJoint(XRHandJointID.LittleTip, out Pose restored), Is.True);
                Assert.That(restored.position, Is.EqualTo(trackedTip.position));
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
            var lines=Object.FindObjectsOfType<LineRenderer>().Where(line =>
                line.enabled && line.sharedMaterial.shader.name == "Neuralife/HandTrackingOverlay").ToArray();
            Assert.That(lines.Length, Is.EqualTo(4));
            using(var audit=new System.IO.StringWriter())
            {
                lab.dualArms.WriteContactFrame(audit,left,right,2.0);
                var frames=audit.ToString().Split(new[]{'\n'},System.StringSplitOptions.RemoveEmptyEntries);
                Assert.AreEqual(2,frames.Length);
                var row=JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(frames[0]);
                Assert.AreEqual("Left",row.side);
                Assert.AreEqual(26,row.rawBoneM.Length);
                Assert.AreEqual(26,row.modelBoneM.Length);
                Assert.AreEqual(left.Sequence,row.dynamicSequence);
                Assert.Greater(row.rawPalmWidthM,.01f);
                Assert.Greater(row.modelPalmWidthM,.01f);
                Assert.AreEqual(26,row.preDisplay.Length);
                Assert.AreEqual(26,row.corrected.Length);
                Assert.True(row.isRigidOrigin);
            }
            // Both real rig branches have rendered and all 26 model bones are bound.
            Assert.IsNull(lab.dualArms.CrossReport(true));
            lab.dualArms.measureCrossPalm=true;
            lab.dualArms.Apply(left,right);
            Assert.AreEqual("unpaired",lab.dualArms.CrossReport(true).status);
            SetSkinTestPose(right,rightBasis,new Pose(new Vector3(.22f,-.23f,.24f),
                Quaternion.Euler(-14,18,-18)),Quaternion.identity);
            lab.dualArms.Apply(left,right);
            var passive=lab.dualArms.CrossReport(true);
            Assert.AreEqual("paired",passive.status);
            Assert.False(passive.enabled);
            Assert.AreEqual(0f,passive.displacementMm);
            Assert.True(left.TryGetJoint(XRHandJointID.IndexTip,out var rawTip));
            lab.dualArms.correctCrossPalm=true;
            lab.dualArms.Apply(left,right);
            Assert.True(lab.dualArms.CrossReport(true).enabled);
            Assert.True(left.TryGetJoint(XRHandJointID.IndexTip,out var untouched));
            Assert.AreEqual(rawTip,untouched);
            lab.dualArms.HideOverlay();
            Assert.IsTrue(lines.All(l=>!l.enabled));
            lab.dualArms.DrawOverlay(left,right);
            Assert.IsTrue(lines.All(l=>l.enabled));
            left.Clear();
            lab.dualArms.Apply(left, right);
            Assert.AreEqual("hidden",lab.dualArms.CrossReport(false).status);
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

        [UnityTest]
        public IEnumerator TrainingWristPreview()
        {
            yield return new EnterPlayMode();
            EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity",new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab=Object.FindObjectOfType<BareHandFreedomLab>();
            lab.enabled=false;
            var check=Object.FindObjectOfType<BareHandContactCheck>();
            check.StartTraining();
            var eye=new Pose(new Vector3(.15f,0,-.13f),Quaternion.Euler(27,31,0));
            var yaw=Quaternion.Euler(0,31,0);
            check.ObserveHead(new Pose(Vector3.zero,Quaternion.Euler(0,0,180)),true,0);
            Assert.False(check.space.Find("Contact check table").gameObject.activeSelf);
            check.ObserveHead(eye,true,1);
            Assert.False(check.space.Find("Contact check table").gameObject.activeSelf);
            check.ObserveHead(eye,true,1.8);
            var table=check.space.Find("Contact check table");
            var panel=lab.trackingStatus.GetComponentInParent<Canvas>().transform;
            Assert.That(panel.parent,Is.EqualTo(check.space));
            Assert.Less(Vector3.Distance(table.localPosition,eye.position+yaw*new Vector3(0,-.445f,.4f)),.001f);
            var fixedPanel=panel.position;
            var fixedDesk=table.position;
            check.ObserveHead(new Pose(Vector3.up,Quaternion.Euler(0,-30,0)),true,2);
            Assert.AreEqual(fixedDesk,table.position);
            Assert.AreEqual(fixedPanel,panel.position);
            var rig=lab.dualArms;
            // Isolate props for the stream close-up. The pose fixture below is not
            // the source of the simulated pad inputs and should not appear as such.
            if(!string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("NEURALIFE_DUAL_ARMS_PREVIEW")))
            {
                var cameraPose=new Pose(eye.position+yaw*new Vector3(-.272f,-.158f,.108f),yaw*Quaternion.Euler(23,31,0));
                PreviewStream(rig.Desk,check.space,cameraPose);
                rig.Desk.Select(0);
            }
            var body=rig.GetComponent<FullBodyPoseController>();
            var twist=rig.GetComponent<UpperLimbForearmSkinTwist>();
            var left=new BareHandJointFrame();
            var right=new BareHandJointFrame();
            var a=DualArmFixtureJoints(body.leftWrist,true,out _);
            var b=DualArmFixtureJoints(body.rightWrist,false,out _);
            SetSkinTestPose(left,a,new Pose(eye.position+yaw*new Vector3(-.15f,-.29f,.23f),yaw*Quaternion.Euler(-12,-22,34)),Quaternion.Euler(32,0,0));
            SetSkinTestPose(right,b,new Pose(eye.position+yaw*new Vector3(.15f,-.28f,.23f),yaw*Quaternion.Euler(-8,18,-52)),Quaternion.Euler(35,0,0));
            rig.Apply(left,right,eye);
            yield return null;
            foreach(var upper in twist.proximalSkin.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (upper.name.EndsWith("upper arm skin")) Assert.True(upper.forceRenderingOff);
            rig.Desk.Step(0,false);
            CaptureDualArmsPreview(check.space,eye);
            for(int task=1;task<=4;task++)
            {
                rig.Desk.Select(task);
                rig.Desk.Step(task,false);
                yield return null;
                CaptureDualArmsPreview(check.space,eye,"task"+task+".png");
            }
            foreach (var arm in new[]{twist.leftForearmSkin,twist.rightForearmSkin})
            {
                var mesh=new Mesh();
                arm.BakeMesh(mesh);
                var wrist=arm==twist.leftForearmSkin?body.leftWrist:body.rightWrist;
                var elbow=arm==twist.leftForearmSkin?body.leftElbow:body.rightElbow;
                var axis=(elbow.position-wrist.position).normalized;
                float depth=mesh.vertices.Max(v=>Vector3.Dot(arm.transform.TransformPoint(v)-wrist.position,axis));
                Debug.Log("Training wrist length "+depth);
                Assert.That(depth,Is.InRange(.055f,.085f));
                AssertSkinRimsMeet(arm,rig.VisiblePalm(arm==twist.leftForearmSkin),Vector2.up,true);
                Object.Destroy(mesh);
            }
            int beforeResume=rig.Desk.Attempt;
            check.ObserveHead(new Pose(Vector3.zero,Quaternion.Euler(0,0,180)),true,3);
            Assert.False(table.gameObject.activeSelf);
            var seated=new Pose(new Vector3(-.58f,.48f,.09f),Quaternion.Euler(38,6,0));
            check.ObserveHead(seated,true,4);
            check.ObserveHead(seated,true,4.8);
            Assert.AreEqual(beforeResume+1,rig.Desk.Attempt,"Resume must never reuse trial IDs in the same log");
            Assert.That(table.localPosition.y,Is.EqualTo(.035f).Within(.001f));
            Assert.That(Quaternion.Angle(table.localRotation,Quaternion.Euler(0,6,0)),Is.LessThan(.01f));
            yield return new ExitPlayMode();
        }

        // Keep the closure outside the coroutine: EnterPlayMode reloads managed state.
        static void PreviewStream(TrackedTasks.TrackedDesk desk,Transform space,Pose camera) =>
            KitchenMotionTests.PreviewPour(desk,()=>CaptureDualArmsPreview(space,camera,"milk.png"));

        static void CaptureDualArmsPreview(Transform space=null,Pose eye=default,string suffix="desk.png")
        {
            string path = System.Environment.GetEnvironmentVariable("NEURALIFE_DUAL_ARMS_PREVIEW");
            if (string.IsNullOrWhiteSpace(path)) return;
            if(space) path=System.IO.Path.ChangeExtension(path,suffix);
            var camera = new GameObject("Dual arms evidence camera").AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.046f, 0.074f, 0.115f);
            camera.orthographic = true;
            camera.orthographicSize = 0.32f;
            Vector3 focus = new Vector3(0f, -0.30f, 0.12f);
            Vector3 viewpoint = new Vector3(0.33f, 0.45f, 0.95f);
            camera.transform.SetPositionAndRotation(focus + viewpoint, Quaternion.LookRotation(-viewpoint));
            if (space)
            {
                camera.orthographic=false;
                camera.fieldOfView=suffix=="milk.png"?50:86;
                camera.nearClipPlane=Camera.main.nearClipPlane;
                camera.transform.SetPositionAndRotation(space.TransformPoint(eye.position),space.rotation*eye.rotation);
            }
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
