using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using StreetCrossing.Integration;
using Unity.Collections;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.ProviderImplementation;

namespace StreetCrossing.Tests.PlayMode
{
    /// <summary>
    /// Exercises the shipped Elena prefab through XRHandSubsystem.updatedHands,
    /// using anatomical samples in a non-identity tracking origin. This covers the
    /// live data/callback path, not only the position-to-control math helpers.
    /// </summary>
    public sealed class StreetTrackedHandsOpticalCallbackPlayModeTests
    {
        const string BodyResource = "FirstPersonFullBody";
        const string HandTrackingFeatureType = "UnityEngine.XR.Hands.OpenXR.HandTracking";

        GameObject _body;
        Transform _trackingSpace;
        XRHandSubsystem _subsystem;
        FieldInfo _handTrackingSubsystemField;
        object _previousHandTrackingSubsystem;
        StreetTrackedHands _trackedHands;
        HandGestureRecognizer _recognizer;
        FullBodyPoseController _poseController;
        HandRigDriver _leftDriver, _rightDriver;
        float _previousCaptureDeltaTime;
        bool _captureDeltaTimeOverridden;

        [UnityTest]
        public IEnumerator OpticalCallbackKeepsSidePlacementAndOpenFistPosesOnThePrefab()
        {
            CreateSyntheticSubsystem();
            CreatePrefabRig();
            // This test advances the XR callback manually once per yielded frame.
            // Fix the simulated frame duration so driver smoothing receives the
            // same elapsed time on fast and slow editor/test-runner machines.
            _previousCaptureDeltaTime = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _captureDeltaTimeOverridden = true;
            yield return null;

            Vector3 leftTarget = _poseController.leftWrist.position - _body.transform.right * 0.012f;
            Vector3 rightTarget = _poseController.rightWrist.position + _body.transform.right * 0.012f;

            SetSyntheticHands(leftTarget, rightTarget, fist: false);
            for (int i = 0; i < 16; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }

            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.LeftSource);
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.RightSource);
            AssertWristFollows(_poseController.leftWrist, leftTarget, _leftDriver, "left");
            AssertWristFollows(_poseController.rightWrist, rightTarget, _rightDriver, "right");
            Assert.Less(_leftDriver.LastControls[4], 0.25f, "open index MCP should remain extended");
            Assert.Less(_rightDriver.LastControls[8], 0.25f, "open middle MCP should remain extended");

            _recognizer.confirmSeconds = 0f;
            _recognizer.TickClassify(0.1f);
            _recognizer.TickClassify(0.1f);
            Assert.AreEqual(HandGestureType.Open, _recognizer.LeftGesture.type);
            Assert.AreEqual(HandGestureType.Open, _recognizer.RightGesture.type);

            SetSyntheticHands(leftTarget, rightTarget, fist: true);
            for (int i = 0; i < 16; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }

            Assert.Greater(_leftDriver.LastControls[4], 0.75f, "left index MCP should curl for a fist");
            Assert.Greater(_rightDriver.LastControls[8], 0.75f, "right middle MCP should curl for a fist");
            _recognizer.TickClassify(0.1f);
            _recognizer.TickClassify(0.1f);
            Assert.AreEqual(HandGestureType.Fist, _recognizer.LeftGesture.type);
            Assert.AreEqual(HandGestureType.Fist, _recognizer.RightGesture.type);

            // Drop only the left-hand update. The right sample remains fresh, while
            // the left side must use natural rest and clear its gesture immediately.
            StreetTrackedHandsSyntheticProvider.Left = null;
            for (int i = 0; i < 3; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }
            Assert.AreEqual(StreetTrackedHands.InputSource.NaturalRest, _trackedHands.LeftSource);
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.RightSource);
            Assert.AreEqual(HandGestureType.None, _recognizer.LeftGesture.type,
                "loss on one side must clear that side's stale gesture");
            Assert.AreEqual(HandGestureType.Fist, _recognizer.RightGesture.type,
                "loss on one side must not disturb the other hand");

            SetSyntheticHands(leftTarget, rightTarget, fist: false);
            for (int i = 0; i < 16; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.LeftSource);
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.RightSource);
            Assert.AreEqual(HandGestureType.Open, _recognizer.LeftGesture.type,
                "the left hand should recover from fresh optical samples");
        }

        void CreateSyntheticSubsystem()
        {
            string id = "neuralife.street.hands-test." + Guid.NewGuid().ToString("N");
            XRHandSubsystemDescriptor.Register(new XRHandSubsystemDescriptor.Cinfo
            {
                id = id,
                providerType = typeof(StreetTrackedHandsSyntheticProvider)
            });

            var descriptors = new List<XRHandSubsystemDescriptor>();
            SubsystemManager.GetSubsystemDescriptors(descriptors);
            XRHandSubsystemDescriptor descriptor = descriptors.Find(item => item.id == id);
            Assert.IsNotNull(descriptor, "The synthetic XR Hands provider descriptor should register.");
            _subsystem = descriptor.Create();
            Assert.IsNotNull(_subsystem, "The synthetic XR Hands subsystem should be creatable.");
            _subsystem.Start();

            Type featureType = typeof(XRHandSubsystem).Assembly.GetType(HandTrackingFeatureType, true);
            _handTrackingSubsystemField = featureType.GetField("s_Subsystem", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(_handTrackingSubsystemField, "The OpenXR HandTracking feature should expose its subsystem slot.");
            _previousHandTrackingSubsystem = _handTrackingSubsystemField.GetValue(null);
            _handTrackingSubsystemField.SetValue(null, _subsystem);
        }

        void CreatePrefabRig()
        {
            GameObject prefab = Resources.Load<GameObject>(BodyResource);
            Assert.IsNotNull(prefab, "The test requires the delivered FirstPersonFullBody prefab.");
            _body = UnityEngine.Object.Instantiate(prefab);
            _body.transform.SetPositionAndRotation(new Vector3(0.6f, 0f, -0.8f), Quaternion.Euler(0f, 27f, 0f));

            _poseController = _body.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(_poseController);
            Assert.IsTrue(_poseController.ApplyPose(FullBodyPoseController.PoseDesktopHandsVisible));
            ElenaWristAligner.HealBody(_body.transform);

            foreach (HandRigDriver driver in _body.GetComponentsInChildren<HandRigDriver>(true))
            {
                Assert.IsTrue(driver && driver.CacheBones(), "Both native Elena hand rigs must resolve their finger bones.");
                if (driver.IsMirrored) _leftDriver = driver;
                else _rightDriver = driver;
            }
            Assert.IsNotNull(_leftDriver);
            Assert.IsNotNull(_rightDriver);

            _recognizer = _body.GetComponentInChildren<HandGestureRecognizer>(true);
            if (!_recognizer) _recognizer = _body.AddComponent<HandGestureRecognizer>();
            _recognizer.leftHand = _leftDriver;
            _recognizer.rightHand = _rightDriver;

            var originObject = new GameObject("Synthetic tracking origin");
            _trackingSpace = originObject.transform;
            _trackingSpace.SetPositionAndRotation(new Vector3(2.4f, 1.2f, -1.1f), Quaternion.Euler(0f, -41f, 0f));

            _trackedHands = _body.AddComponent<StreetTrackedHands>();
            _trackedHands.useTrackedControllerFallback = false;
            _trackedHands.controlSmoothingSeconds = 0.016f;
            _trackedHands.Bind(_poseController, _trackingSpace);
        }

        void SetSyntheticHands(Vector3 leftWrist, Vector3 rightWrist, bool fist)
        {
            StreetTrackedHandsSyntheticProvider.Left = BuildAnatomicalHand(SeatedHandSide.Left, leftWrist, fist);
            StreetTrackedHandsSyntheticProvider.Right = BuildAnatomicalHand(SeatedHandSide.Right, rightWrist, fist);
        }

        StreetTrackedHandsSyntheticFrame BuildAnatomicalHand(SeatedHandSide side, Vector3 wrist, bool fist)
        {
            Vector3 forward = _body.transform.forward;
            Vector3 lateral = _body.transform.right;
            Vector3 up = _body.transform.up;
            float indexSide = side == SeatedHandSide.Left ? 1f : -1f;
            var frame = new StreetTrackedHandsSyntheticFrame(XRHandJointID.EndMarker.ToIndex());

            AddJoint(frame, XRHandJointID.Wrist, wrist, Quaternion.LookRotation(forward, up));
            AddJoint(frame, XRHandJointID.Palm, wrist + forward * 0.025f, Quaternion.LookRotation(forward, up));

            Vector3 thumbOut = -lateral * indexSide;
            Vector3 thumbDirection = (forward * 0.8f + thumbOut * 0.6f).normalized;
            Vector3 thumb = wrist + thumbDirection * 0.015f;
            Quaternion thumbRotation = Quaternion.LookRotation(thumbDirection, up);
            AddJoint(frame, XRHandJointID.ThumbMetacarpal, thumb, thumbRotation);
            thumb += thumbDirection * 0.022f;
            AddJoint(frame, XRHandJointID.ThumbProximal, thumb, thumbRotation);
            thumb += CurlDirection(thumbDirection, up, fist ? 60f : 0f) * 0.020f;
            AddJoint(frame, XRHandJointID.ThumbDistal, thumb, thumbRotation);
            thumb += CurlDirection(thumbDirection, up, fist ? 120f : 0f) * 0.018f;
            AddJoint(frame, XRHandJointID.ThumbTip, thumb, thumbRotation);

            AddFinger(frame, XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal,
                XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip,
                wrist + forward * 0.030f + lateral * indexSide * 0.025f, forward, up, fist);
            AddFinger(frame, XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal,
                XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip,
                wrist + forward * 0.035f, forward, up, fist);
            AddFinger(frame, XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal,
                XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip,
                wrist + forward * 0.032f - lateral * indexSide * 0.012f, forward, up, fist);
            AddFinger(frame, XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal,
                XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip,
                wrist + forward * 0.025f - lateral * indexSide * 0.025f, forward, up, fist);

            frame.RootPose = ToTrackingPose(wrist, Quaternion.LookRotation(forward, up));
            return frame;
        }

        void AddFinger(StreetTrackedHandsSyntheticFrame frame, XRHandJointID metacarpal,
            XRHandJointID proximal, XRHandJointID intermediate, XRHandJointID distal,
            XRHandJointID tip, Vector3 basePosition, Vector3 forward, Vector3 up, bool fist)
        {
            Vector3 p = basePosition;
            AddJoint(frame, metacarpal, p, Quaternion.LookRotation(forward, up));
            Vector3 first = forward;
            Vector3 second = fist ? CurlDirection(forward, up, 80f) : forward;
            Vector3 third = fist ? CurlDirection(forward, up, 160f) : forward;
            Vector3 fourth = fist ? CurlDirection(forward, up, 240f) : forward;
            p += first * 0.022f; AddJoint(frame, proximal, p, Quaternion.LookRotation(forward, up));
            p += second * 0.022f; AddJoint(frame, intermediate, p, Quaternion.LookRotation(forward, up));
            p += third * 0.020f; AddJoint(frame, distal, p, Quaternion.LookRotation(forward, up));
            p += fourth * 0.018f; AddJoint(frame, tip, p, Quaternion.LookRotation(forward, up));
        }

        static Vector3 CurlDirection(Vector3 forward, Vector3 up, float degrees)
        {
            float angle = degrees * Mathf.Deg2Rad;
            return (Mathf.Cos(angle) * forward - Mathf.Sin(angle) * up).normalized;
        }

        void AddJoint(StreetTrackedHandsSyntheticFrame frame, XRHandJointID joint, Vector3 worldPosition, Quaternion worldRotation)
        {
            frame.Joints[joint.ToIndex()] = ToTrackingPose(worldPosition, worldRotation);
        }

        Pose ToTrackingPose(Vector3 worldPosition, Quaternion worldRotation)
        {
            return new Pose(_trackingSpace.InverseTransformPoint(worldPosition),
                (Quaternion.Inverse(_trackingSpace.rotation) * worldRotation).normalized);
        }

        static void AssertWristFollows(Transform wrist, Vector3 target, HandRigDriver driver, string side)
        {
            Assert.Less(Vector3.Distance(wrist.position, target), 0.012f, side + " wrist should follow its own tracked target.");
            Transform landmark = FindLandmark(driver.transform, "hand.R_02");
            Assert.IsNotNull(landmark);
            Assert.Less(Vector3.Distance(landmark.position, wrist.position), 0.02f,
                side + " skin wrist landmark should stay attached to the solved wrist bone.");
        }

        static Transform FindLandmark(Transform root, string name)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(candidate.name, name)) return candidate;
            return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_captureDeltaTimeOverridden)
            {
                Time.captureDeltaTime = _previousCaptureDeltaTime;
                _captureDeltaTimeOverridden = false;
            }
            if (_handTrackingSubsystemField != null)
                _handTrackingSubsystemField.SetValue(null, _previousHandTrackingSubsystem);
            StreetTrackedHandsSyntheticProvider.Left = StreetTrackedHandsSyntheticProvider.Right = null;
            if (_body) UnityEngine.Object.Destroy(_body);
            if (_trackingSpace) UnityEngine.Object.Destroy(_trackingSpace.gameObject);
            if (_subsystem != null)
            {
                if (_subsystem.running) _subsystem.Stop();
                _subsystem.Destroy();
            }
            yield return null;
        }

        // ==================================================================
        // Source-boundary reset timing: the elbow history must be dropped
        // BEFORE the first solve of the new source, not a frame later.
        //
        // Fixture: targets derive from the ACTUAL shoulder positions (reachable
        // by construction). History is created with single real callback beats
        // (overhead then common), so the pre-boundary elbow still sits on the
        // transported non-natural bend plane when the boundary hits. The
        // discrimination margin is measured, not assumed: a no-reset cold clone
        // reproducing the old path must land >1 cm from a plain cold solve.
        // ==================================================================

        Vector3 ArmTarget(SeatedHandSide side, bool overhead = false)
        {
            Vector3 shoulder = side == SeatedHandSide.Left ? _poseController.leftUpperArm.position : _poseController.rightUpperArm.position;
            if (overhead) return shoulder + _body.transform.up * .32f + _body.transform.forward * .08f;
            return shoulder + _body.transform.forward * .18f + _body.transform.up * .15f +
                _body.transform.right * (side == SeatedHandSide.Left ? .18f : -.18f);
        }

        void PushOptical(Vector3? left, Vector3? right)
        {
            StreetTrackedHandsSyntheticProvider.Left = left.HasValue ? BuildAnatomicalHand(SeatedHandSide.Left, left.Value, false) : null;
            StreetTrackedHandsSyntheticProvider.Right = right.HasValue ? BuildAnatomicalHand(SeatedHandSide.Right, right.Value, false) : null;
            _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
        }

        FullBodyPoseController ReferenceRig(out GameObject owner)
        {
            owner = UnityEngine.Object.Instantiate(Resources.Load<GameObject>(BodyResource));
            owner.transform.SetPositionAndRotation(_body.transform.position, _body.transform.rotation);
            var controller = owner.GetComponentInChildren<FullBodyPoseController>(true);
            controller.ApplyPose(FullBodyPoseController.PoseDesktopHandsVisible);
            ElenaWristAligner.HealBody(owner.transform);
            return controller;
        }

        Vector3 ReferenceElbow(SeatedHandSide side, params Vector3[] targets)
        {
            var controller = ReferenceRig(out GameObject owner);
            try
            {
                foreach (Vector3 target in targets)
                    Assert.IsTrue(controller.ApplyTrackedWrist(side, target, Time.unscaledDeltaTime));
                return side == SeatedHandSide.Left ? controller.leftElbow.position : controller.rightElbow.position;
            }
            finally { UnityEngine.Object.Destroy(owner); }
        }

        [UnityTest]
        public IEnumerator RecoveryFirstFrameStartsFromNaturalPoleNotTransportedHistory()
        {
            CreateSyntheticSubsystem(); CreatePrefabRig();
            yield return null;
            Vector3 common = ArmTarget(SeatedHandSide.Left);
            Vector3 right = ArmTarget(SeatedHandSide.Right);
            PushOptical(ArmTarget(SeatedHandSide.Left, true), right);
            PushOptical(common, right);
            PushOptical(null, right);
            Assert.AreEqual(StreetTrackedHands.InputSource.NaturalRest, _trackedHands.LeftSource);
            Assert.IsTrue(_poseController.TryGetSolvedArm(SeatedHandSide.Left, out var rest));
            Vector3 pelvis = _poseController.bodySpace ? _poseController.bodySpace.position : _poseController.transform.position;
            Vector3 restTarget = pelvis + _poseController.transform.rotation * rest.WristPositionMeters;
            Vector3 cold = ReferenceElbow(SeatedHandSide.Left, common);
            Vector3 warm = ReferenceElbow(SeatedHandSide.Left, restTarget, common);
            Assert.Greater(Vector3.Distance(cold, warm), .01f, "negative control must distinguish a missing reset by >1 cm");
            // Read immediately after the callback: no subsequent frame may hide a late reset.
            PushOptical(common, right);
            Assert.Less(Vector3.Distance(_poseController.leftElbow.position, cold), .001f);
            Assert.IsTrue(_poseController.TryGetSolvedArm(SeatedHandSide.Left, out var solved));
            Assert.AreEqual(SeatedArmReachStatus.Reachable, solved.ReachStatus);
        }

        [UnityTest]
        public IEnumerator DisableEnableWithSameSourceResetsHistoryBeforeFirstSolve()
        {
            CreateSyntheticSubsystem(); CreatePrefabRig();
            yield return null;
            Vector3 common = ArmTarget(SeatedHandSide.Left), right = ArmTarget(SeatedHandSide.Right);
            PushOptical(ArmTarget(SeatedHandSide.Left, true), right);
            PushOptical(common, right);
            Vector3 cold = ReferenceElbow(SeatedHandSide.Left, common);
            Assert.Greater(Vector3.Distance(_poseController.leftElbow.position, cold), .01f, "history must be non-natural before disable");
            _trackedHands.enabled = false;
            _trackedHands.enabled = true;
            PushOptical(common, right);
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.LeftSource);
            Assert.Less(Vector3.Distance(_poseController.leftElbow.position, cold), .001f);
        }

        [UnityTest]
        public IEnumerator LeftLossAndRecoveryDoesNotDisturbContinuousRightTracking()
        {
            CreateSyntheticSubsystem(); CreatePrefabRig();
            yield return null;
            var reference = ReferenceRig(out GameObject owner);
            try
            {
                Vector3 common = ArmTarget(SeatedHandSide.Right), overhead = ArmTarget(SeatedHandSide.Right, true);
                Vector3 left = ArmTarget(SeatedHandSide.Left);
                // Each real callback and reference solve receives exactly the same dt
                // and wrist sample. No direct solve is injected into the tracked rig.
                PushOptical(left, overhead);
                reference.ApplyTrackedWrist(SeatedHandSide.Right, overhead, Time.unscaledDeltaTime);
                PushOptical(left, common);
                reference.ApplyTrackedWrist(SeatedHandSide.Right, common, Time.unscaledDeltaTime);
                Assert.Less(Vector3.Distance(_poseController.rightElbow.position, reference.rightElbow.position), .001f, "paired histories must initially agree");
                Assert.Greater(Vector3.Distance(_poseController.rightElbow.position, ReferenceElbow(SeatedHandSide.Right, common)), .01f, "right history must be non-natural");
                PushOptical(null, common);
                reference.ApplyTrackedWrist(SeatedHandSide.Right, common, Time.unscaledDeltaTime);
                Assert.Less(Vector3.Distance(_poseController.rightElbow.position, reference.rightElbow.position), .001f, "left loss must not reset right history");
                PushOptical(left, common);
                reference.ApplyTrackedWrist(SeatedHandSide.Right, common, Time.unscaledDeltaTime);
                Assert.Less(Vector3.Distance(_poseController.rightElbow.position, reference.rightElbow.position), .001f, "left recovery must not reset right history");
            }
            finally { UnityEngine.Object.Destroy(owner); }
        }
    }

    public sealed class StreetTrackedHandsSyntheticFrame
    {
        public Pose RootPose;
        public readonly Pose[] Joints;

        public StreetTrackedHandsSyntheticFrame(int jointCount)
        {
            Joints = new Pose[jointCount];
            for (int i = 0; i < Joints.Length; i++) Joints[i] = Pose.identity;
        }
    }

    /// <summary>A test-only provider that delivers controlled samples through XR Hands' real update event.</summary>
    public sealed class StreetTrackedHandsSyntheticProvider : XRHandSubsystemProvider
    {
        public static StreetTrackedHandsSyntheticFrame Left, Right;

        public override void Start() { }
        public override void Stop() { }
        public override void Destroy() { }

        public override void GetHandLayout(NativeArray<bool> handJointsInLayout)
        {
            for (int i = 0; i < handJointsInLayout.Length; i++) handJointsInLayout[i] = true;
        }

        public override XRHandSubsystem.UpdateSuccessFlags TryUpdateHands(
            XRHandSubsystem.UpdateType updateType,
            ref Pose leftHandRootPose,
            NativeArray<XRHandJoint> leftHandJoints,
            ref Pose rightHandRootPose,
            NativeArray<XRHandJoint> rightHandJoints)
        {
            XRHandSubsystem.UpdateSuccessFlags flags = XRHandSubsystem.UpdateSuccessFlags.None;
            if (Left != null)
            {
                leftHandRootPose = Left.RootPose;
                Fill(Handedness.Left, Left, leftHandJoints);
                flags |= XRHandSubsystem.UpdateSuccessFlags.LeftHandRootPose |
                         XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints;
            }
            if (Right != null)
            {
                rightHandRootPose = Right.RootPose;
                Fill(Handedness.Right, Right, rightHandJoints);
                flags |= XRHandSubsystem.UpdateSuccessFlags.RightHandRootPose |
                         XRHandSubsystem.UpdateSuccessFlags.RightHandJoints;
            }
            return flags;
        }

        static void Fill(Handedness side, StreetTrackedHandsSyntheticFrame frame, NativeArray<XRHandJoint> joints)
        {
            for (int i = 0; i < joints.Length; i++)
            {
                XRHandJointID id = XRHandJointIDUtility.FromIndex(i);
                joints[i] = XRHandProviderUtility.CreateJoint(
                    side, XRHandJointTrackingState.Pose, id, frame.Joints[i]);
            }
        }
    }
}
