using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Hands.ProviderImplementation;
using UnityEngine.XR.OpenXR;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class BareHandFreedomTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandFreedomLab.unity";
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
