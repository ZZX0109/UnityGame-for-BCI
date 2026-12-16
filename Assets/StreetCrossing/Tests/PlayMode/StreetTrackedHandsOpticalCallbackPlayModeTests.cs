using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using StreetCrossing.Integration;
using Unity.Collections;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.ProviderImplementation;
#if UNITY_EDITOR
using UnityEditor;
#endif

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
        const string DefaultBilateralEvidenceDirectory = "evidence/B1/scene-runtime";

        GameObject _body;
        GameObject _handsInstance;
        GameObject _playerRoot;
        Transform _trackingSpace;
        XRHandSubsystem _subsystem;
        FieldInfo _handTrackingSubsystemField;
        object _previousHandTrackingSubsystem;
        StreetTrackedHands _trackedHands;
        HandGestureRecognizer _recognizer;
        FullBodyPoseController _poseController;
        BilateralUpperLimbController _runtimeController;
        ControllerHandPair _handPair;
        HandInputRouter _router;
        UpperLimbHandPoseProvider _upperLimbProvider;
        HandRigDriver _leftDriver, _rightDriver;
        bool _ownsBody;
        bool _ownsHandsInstance;
        bool _ownsPlayerRoot;
        bool _ownsTrackedHands;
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

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator OpticalCallbackRunsThroughBilateralControllerAndExistingHandRouter()
        {
            CreateSyntheticSubsystem();
            _previousCaptureDeltaTime = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _captureDeltaTimeOverridden = true;

            GameObject bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                StreetCrossingFullBodyBinding.BodyPrefabPath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab");
            Assert.IsNotNull(bodyPrefab, "The shipping Game03 full-body prefab is required.");
            Assert.IsNotNull(handsPrefab, "The existing FirstPersonHands prefab is required.");

            _playerRoot = new GameObject("B1 shared first-person player root");
            _ownsPlayerRoot = true;
            _playerRoot.transform.SetPositionAndRotation(
                new Vector3(0.6f, 0f, -0.8f), Quaternion.Euler(0f, 27f, 0f));
            _body = UnityEngine.Object.Instantiate(bodyPrefab);
            _ownsBody = true;
            _body.transform.SetParent(_playerRoot.transform, false);
            _body.transform.localPosition = Vector3.zero;
            _body.transform.localRotation = Quaternion.identity;
            _poseController = _body.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(_poseController);
            Assert.IsTrue(_poseController.ApplyPose(FullBodyPoseController.PoseDesktopHandsVisible));
            ElenaWristAligner.HealBody(_body.transform);

            foreach (HandRigDriver driver in _body.GetComponentsInChildren<HandRigDriver>(true))
            {
                Assert.IsTrue(driver && driver.CacheBones(),
                    "Both embedded Elena hand rigs must resolve their finger bones.");
                if (driver.IsMirrored) _leftDriver = driver;
                else _rightDriver = driver;
            }
            Assert.IsNotNull(_leftDriver);
            Assert.IsNotNull(_rightDriver);

            _handsInstance = UnityEngine.Object.Instantiate(handsPrefab);
            _ownsHandsInstance = true;
            _handsInstance.transform.SetParent(_playerRoot.transform, false);
            _handsInstance.transform.localPosition = Vector3.zero;
            _handsInstance.transform.localRotation = Quaternion.identity;
            _handsInstance.transform.localScale = Vector3.one;
            _handPair = _handsInstance.GetComponent<ControllerHandPair>();
            _router = _handsInstance.GetComponent<HandInputRouter>();
            Assert.IsNotNull(_handsInstance.GetComponent<VirtualHandHost>());
            Assert.IsNotNull(_router);
            Assert.IsNotNull(_handPair);

            var originObject = new GameObject("B1 synthetic optical tracking origin");
            _trackingSpace = originObject.transform;
            _trackingSpace.SetPositionAndRotation(
                new Vector3(2.4f, 1.2f, -1.1f), Quaternion.Euler(0f, -41f, 0f));

            Assert.IsTrue(BilateralUpperLimbRuntimeInstaller.TryInstall(
                    _body, _handsInstance, _handsInstance.transform,
                    out _runtimeController, out string installError), installError);
            Assert.IsNotNull(_runtimeController);
            _runtimeController.preventProxyPenetration = false;
            _runtimeController.applyNaturalSeatedPoseOnStart = true;
            _runtimeController.maximumJointSpeedDegPerSecond = 1000f;
            _runtimeController.maximumJointAccelerationDegPerSecondSquared = 10000f;

            _trackedHands = _body.AddComponent<StreetTrackedHands>();
            _ownsTrackedHands = true;
            _trackedHands.useTrackedControllerFallback = false;
            _trackedHands.controlSmoothingSeconds = 0.016f;
            _trackedHands.Bind(_poseController, _trackingSpace);

            yield return null;
            yield return null;
            Assert.IsTrue(_runtimeController.IsReady, _runtimeController.LastAdmissionError);
            _upperLimbProvider = _handsInstance.GetComponent<UpperLimbHandPoseProvider>();
            Assert.IsNotNull(_upperLimbProvider,
                "The runtime must add its hand provider to the existing host.");
            Assert.AreEqual(1, _handsInstance.GetComponentsInChildren<VirtualHandHost>(true).Length);
            Assert.AreEqual(1, _handsInstance.GetComponentsInChildren<HandInputRouter>(true).Length);
            Assert.AreEqual(1, _handsInstance.GetComponentsInChildren<UpperLimbHandPoseProvider>(true).Length);

            Vector3 leftStart = _poseController.leftWrist.position;
            Vector3 rightStart = _poseController.rightWrist.position;
            Vector3 leftTarget = leftStart - _body.transform.right * 0.015f;
            Vector3 rightTarget = rightStart + _body.transform.right * 0.015f;
            SetSyntheticHands(leftTarget, rightStart, fist: false);
            for (int i = 0; i < 60; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }

            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.LeftSource);
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.RightSource);
            AssertTrackedWristOwner(SeatedHandSide.Left);
            AssertTrackedWristOwner(SeatedHandSide.Right);
            Assert.Less(Vector3.Distance(_poseController.leftWrist.position, leftTarget), 0.012f,
                "The bilateral solver should drive the saved left wrist to its callback target.");
            Assert.Less(Vector3.Distance(_poseController.rightWrist.position, rightStart), 0.003f,
                "The unchanged right target should not drift during left optical motion.");

            leftStart = _poseController.leftWrist.position;
            rightStart = _poseController.rightWrist.position;
            // Hold the original sensor target. Feeding the solved wrist back as
            // a new target would turn the first IK residual into a second command.
            rightTarget = rightStart + _body.transform.right * 0.015f;
            SetSyntheticHands(leftTarget, rightTarget, fist: false);
            for (int i = 0; i < 60; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }

            AssertTrackedWristOwner(SeatedHandSide.Left);
            AssertTrackedWristOwner(SeatedHandSide.Right);
            Assert.Less(Vector3.Distance(_poseController.rightWrist.position, rightTarget), 0.012f,
                "The bilateral solver should drive the saved right wrist to its callback target.");
            float leftDrift = Vector3.Distance(_poseController.leftWrist.position, leftStart);
            float leftTargetError = Vector3.Distance(_poseController.leftWrist.position, leftTarget);
            Debug.Log($"[OpticalIsolation] fixed left target {leftTarget:F5}, drift={leftDrift:F6} m, target error={leftTargetError:F6} m");
            Assert.Less(leftDrift, 0.003f, "The unchanged left target should not drift during right optical motion.");
            Assert.Less(leftTargetError, 0.012f, "Left target accuracy must also be maintained.");

            SetSyntheticHands(leftTarget, rightTarget, fist: true);
            for (int i = 0; i < 20; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }
            Assert.AreSame(_upperLimbProvider, _router.ActiveProviderLeft,
                "The existing router must select the shared provider for the left callback.");
            Assert.AreSame(_upperLimbProvider, _router.ActiveProviderRight,
                "The existing router must select the shared provider for the right callback.");
            Assert.IsTrue(_upperLimbProvider.TryGetSample(SeatedHandSide.Left,
                out UpperLimbHandPoseProvider.Sample leftHandSample));
            Assert.IsTrue(_upperLimbProvider.TryGetSample(SeatedHandSide.Right,
                out UpperLimbHandPoseProvider.Sample rightHandSample));
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, leftHandSample.provenance);
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, rightHandSample.provenance);
            float leftIndexFistCurl = _upperLimbProvider.GetPose(SeatedHandSide.Left)[4];
            float rightMiddleFistCurl = _upperLimbProvider.GetPose(SeatedHandSide.Right)[8];
            Assert.Greater(leftIndexFistCurl, 0.75f,
                "OpenXR finger joints should reach the existing left-hand router as a fist pose.");
            Assert.Greater(rightMiddleFistCurl, 0.75f,
                "OpenXR finger joints should reach the existing right-hand router as a fist pose.");
            int hiddenEmbeddedHandRendererCount = SetEmbeddedHandRenderersVisible(_body, false);
            Assert.Greater(hiddenEmbeddedHandRendererCount, 0,
                "Routed first-person hands must replace, not overlap, the body's embedded hands.");
            float leftRoutedWristResidualM = Vector3.Distance(_handPair.leftWrist.transform.position,
                _poseController.leftWrist.position);
            float rightRoutedWristResidualM = Vector3.Distance(_handPair.rightWrist.transform.position,
                _poseController.rightWrist.position);
            Assert.Less(leftRoutedWristResidualM, 0.001f);
            Assert.Less(rightRoutedWristResidualM, 0.001f);

            StreetTrackedHandsSyntheticProvider.Left = null;
            StreetTrackedHandsSyntheticProvider.Right = BuildAnatomicalHand(
                SeatedHandSide.Right, rightTarget, fist: false);
            for (int i = 0; i < 3; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }
            Assert.AreEqual(StreetTrackedHands.InputSource.NaturalRest, _trackedHands.LeftSource);
            bool rightContinuedDuringLeftLoss =
                _trackedHands.RightSource == StreetTrackedHands.InputSource.OpticalHandTracking;
            Assert.IsTrue(rightContinuedDuringLeftLoss,
                "Loss on the left must not interrupt fresh right optical input.");

            SetSyntheticHands(leftTarget, rightTarget, fist: false);
            for (int i = 0; i < 8; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.LeftSource,
                "A fresh callback should reclaim the left input after one-sided loss.");
            float leftIndexRecoveredOpen = _upperLimbProvider.GetPose(SeatedHandSide.Left)[4];
            float rightMiddleRecoveredOpen = _upperLimbProvider.GetPose(SeatedHandSide.Right)[8];
            Assert.Less(leftIndexRecoveredOpen, 0.25f,
                "Fresh open-hand input should restore the left finger pose after recovery.");
            Assert.Less(rightMiddleRecoveredOpen, 0.25f,
                "Fresh open-hand input should keep the right finger pose open after recovery.");
            AssertTrackedWristOwner(SeatedHandSide.Left);
            AssertTrackedWristOwner(SeatedHandSide.Right);

            var evidence = new B1OpticalRuntimeEvidence
            {
                schemaVersion = 1,
                unityVersion = Application.unityVersion,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                simulatedSoftwareOnly = true,
                inputSubsystem = "Synthetic XRHandSubsystem through OpenXR HandTracking callback slot",
                bodyPrefabPath = StreetCrossingFullBodyBinding.BodyPrefabPath,
                handsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab",
                hostCount = _handsInstance.GetComponentsInChildren<VirtualHandHost>(true).Length,
                routerCount = _handsInstance.GetComponentsInChildren<HandInputRouter>(true).Length,
                providerCount = _handsInstance.GetComponentsInChildren<UpperLimbHandPoseProvider>(true).Length,
                embeddedHandRenderersHidden = hiddenEmbeddedHandRendererCount > 0,
                hiddenEmbeddedHandRendererCount = hiddenEmbeddedHandRendererCount,
                leftInputSource = _trackedHands.LeftSource.ToString(),
                rightInputSource = _trackedHands.RightSource.ToString(),
                leftWristTargetWorldM = leftTarget,
                rightWristTargetWorldM = rightTarget,
                leftWristActualWorldM = _poseController.leftWrist.position,
                rightWristActualWorldM = _poseController.rightWrist.position,
                leftWristResidualM = Vector3.Distance(leftTarget, _poseController.leftWrist.position),
                rightWristResidualM = Vector3.Distance(rightTarget, _poseController.rightWrist.position),
                leftProviderSelected = ReferenceEquals(_upperLimbProvider, _router.ActiveProviderLeft),
                rightProviderSelected = ReferenceEquals(_upperLimbProvider, _router.ActiveProviderRight),
                leftIndexFistCurl = leftIndexFistCurl,
                rightMiddleFistCurl = rightMiddleFistCurl,
                leftIndexRecoveredOpen = leftIndexRecoveredOpen,
                rightMiddleRecoveredOpen = rightMiddleRecoveredOpen,
                leftRoutedWristResidualM = leftRoutedWristResidualM,
                rightRoutedWristResidualM = rightRoutedWristResidualM,
                leftLossRecovered = _trackedHands.LeftSource == StreetTrackedHands.InputSource.OpticalHandTracking,
                rightContinuedDuringLeftLoss = rightContinuedDuringLeftLoss,
                capturePath = Path.Combine(GetBilateralEvidenceDirectory(), "openxr-bilateral-e2e.png")
                    .Replace('\\', '/')
            };
            string outputRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string jsonPath = Path.Combine(outputRoot,
                GetBilateralEvidenceDirectory(), "openxr-bilateral-e2e.json");
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath));
            File.WriteAllText(jsonPath, JsonUtility.ToJson(evidence, true),
                new System.Text.UTF8Encoding(false));
            CaptureArmComposition(_poseController,
                Path.Combine(outputRoot, evidence.capturePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        static string GetBilateralEvidenceDirectory()
        {
            string configured = Environment.GetEnvironmentVariable("NEURALIFE_OPENXR_E2E_EVIDENCE_DIR");
            return string.IsNullOrWhiteSpace(configured)
                ? DefaultBilateralEvidenceDirectory
                : configured.Trim().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        }

        void AssertTrackedWristOwner(SeatedHandSide side)
        {
            Assert.IsTrue(_runtimeController.TryGetWristTargetInputMetadata(
                side, out UpperLimbInputProvenance provenance, out string sourceId));
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, provenance);
            Assert.AreEqual("Neuralife.StreetTrackedHands.OpenXR", sourceId);
        }

        [UnityTest]
        public IEnumerator ArmOnlyPrefab_OpticalInputRemainsMeasuredWhileArmPoseIsInferred()
        {
            CreateSyntheticSubsystem();
            _previousCaptureDeltaTime = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _captureDeltaTimeOverridden = true;
            CreateArmOnlyIntegrationRig();
            yield return null;
            yield return null;

            Assert.IsTrue(_runtimeController.IsReady, _runtimeController.LastAdmissionError);
            Assert.AreEqual(1, _body.GetComponentsInChildren<FullBodyPoseController>(true).Length,
                "The existing Game03 pose controller must remain the sole skeleton writer.");
            Assert.AreEqual(1, _body.GetComponentsInChildren<BilateralUpperLimbController>(true).Length,
                "The arm-only rig must use one shared bilateral upper-limb runtime.");
            LowerBodyPoseController lowerBodyController =
                _body.GetComponentInChildren<LowerBodyPoseController>(true);
            WalkCycleDriver walkCycleDriver = _body.GetComponentInChildren<WalkCycleDriver>(true);
            Assert.IsNotNull(lowerBodyController);
            Assert.IsNotNull(walkCycleDriver);
            Assert.IsFalse(lowerBodyController.enabled,
                "The arm-only fixture keeps the body as a reference skeleton without lower-body motion.");
            Assert.IsFalse(walkCycleDriver.enabled,
                "The arm-only fixture must not execute gait animation.");
            _upperLimbProvider = _handsInstance.GetComponent<UpperLimbHandPoseProvider>();
            Assert.IsNotNull(_upperLimbProvider,
                "The installed shared runtime should bind its hand pose provider after startup.");

            Transform bodyAnchor = _poseController.bodySpace
                ? _poseController.bodySpace : _poseController.transform;
            Vector3 bodyAnchorPosition = bodyAnchor.position;
            Quaternion bodyAnchorRotation = bodyAnchor.rotation;
            Vector3 rightWristStart = _poseController.rightWrist.position;
            Vector3 leftWristStart = _poseController.leftWrist.position;
            Vector3 leftTarget = leftWristStart + _body.transform.forward * 0.030f +
                _body.transform.up * 0.018f + _body.transform.right * 0.018f;
            Vector3 leftElbowStart = _poseController.leftElbow.position;
            var trace = new List<ArmOnlyOpenXrFrameEvidence>(36);
            UpperLimbMotionFrame leftMotion = default;
            bool sawFreshMotion = false;

            SetSyntheticHands(leftTarget, rightWristStart, fist: false);
            for (int i = 0; i < 36; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
                if (_runtimeController.TryGetMotionFrame(SeatedHandSide.Left,
                        out UpperLimbMotionFrame current) &&
                    current.inputFrameStatus == UpperLimbInputFrameStatus.Fresh)
                {
                    leftMotion = current;
                    sawFreshMotion = true;
                    trace.Add(new ArmOnlyOpenXrFrameEvidence
                    {
                        frame = i,
                        shoulderWorldM = _poseController.leftUpperArm.position,
                        elbowWorldM = _poseController.leftElbow.position,
                        wristWorldM = _poseController.leftWrist.position,
                        wristTargetWorldM = leftTarget,
                        oppositeWristWorldM = _poseController.rightWrist.position,
                        wristResidualM = Vector3.Distance(
                            leftTarget, _poseController.leftWrist.position),
                        outputProvenance = current.provenance.ToString(),
                        inputProvenance = current.originalProvenance.ToString(),
                        inputSourceId = current.originalSourceId,
                        inputFrameStatus = current.inputFrameStatus.ToString()
                    });
                }
            }

            Assert.IsTrue(sawFreshMotion, "The OpenXR callback did not reach a fresh arm motion frame.");
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.LeftSource);
            Assert.AreEqual(StreetTrackedHands.InputSource.OpticalHandTracking, _trackedHands.RightSource);
            AssertTrackedWristOwner(SeatedHandSide.Left);
            AssertTrackedWristOwner(SeatedHandSide.Right);
            Assert.AreEqual(UpperLimbInputProvenance.KinematicInference, leftMotion.provenance,
                "Shoulder, elbow, and wrist angles solved from a measured wrist pose are inferred outputs.");
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, leftMotion.originalProvenance);
            Assert.IsTrue(leftMotion.hasOriginalInputMetadata);
            Assert.AreEqual("Neuralife.StreetTrackedHands.OpenXR", leftMotion.originalSourceId);
            Assert.Less(Vector3.Distance(leftTarget, _poseController.leftWrist.position), 0.012f);
            Assert.Greater(Vector3.Distance(leftWristStart, _poseController.leftWrist.position), 0.015f,
                "The wrist must move to the newly tracked target.");
            Assert.Greater(Vector3.Distance(leftElbowStart, _poseController.leftElbow.position), 0.005f,
                "The arm-only fixture must show a real elbow response to the tracked wrist target.");
            Assert.Less(Vector3.Distance(rightWristStart, _poseController.rightWrist.position), 0.003f,
                "Left optical input must leave the opposite wrist independent.");
            Assert.Less(Vector3.Distance(bodyAnchorPosition, bodyAnchor.position), 0.0001f,
                "The torso/body-space anchor is a fixed reference for this arm-only test.");
            Assert.Less(Quaternion.Angle(bodyAnchorRotation, bodyAnchor.rotation), 0.01f);

            SetSyntheticHands(leftTarget, rightWristStart, fist: true);
            for (int i = 0; i < 20; i++)
            {
                _subsystem.TryUpdateHands(XRHandSubsystem.UpdateType.Dynamic);
                yield return null;
            }
            Assert.IsTrue(_upperLimbProvider.TryGetSample(
                SeatedHandSide.Left, out UpperLimbHandPoseProvider.Sample leftHandSample));
            Assert.AreEqual(UpperLimbInputProvenance.SensorMeasured, leftHandSample.provenance);
            Assert.Greater(_upperLimbProvider.GetPose(SeatedHandSide.Left)[4], 0.75f,
                "The measured XR finger joints should reach the existing hand pose provider.");

            string outputRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string evidenceDirectory = Path.Combine(outputRoot, "evidence", "GAME03-ARM-ONLY-R1");
            Directory.CreateDirectory(evidenceDirectory);
            var evidence = new ArmOnlyOpenXrRuntimeEvidence
            {
                schemaVersion = 1,
                unityVersion = Application.unityVersion,
                baselineCommit = "3066e1d52f2a983b8c293f1adbae4f990add3b85",
                simulatedSoftwareOnly = true,
                actualHardwareUsed = false,
                bodyPrefab = "Assets/StreetCrossing/Resources/UpperLimbArmOnly.prefab",
                handRigPrefab = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab",
                skeletonWriterCount = _body.GetComponentsInChildren<FullBodyPoseController>(true).Length,
                sharedArmRuntimeCount = _body.GetComponentsInChildren<BilateralUpperLimbController>(true).Length,
                inputSource = "Neuralife.StreetTrackedHands.OpenXR",
                wristInputProvenance = leftMotion.originalProvenance.ToString(),
                solvedArmOutputProvenance = leftMotion.provenance.ToString(),
                wristResidualM = Vector3.Distance(leftTarget, _poseController.leftWrist.position),
                elbowDisplacementM = Vector3.Distance(leftElbowStart, _poseController.leftElbow.position),
                oppositeWristDriftM = Vector3.Distance(rightWristStart, _poseController.rightWrist.position),
                bodyAnchorPositionDriftM = Vector3.Distance(bodyAnchorPosition, bodyAnchor.position),
                bodyAnchorRotationDriftDeg = Quaternion.Angle(bodyAnchorRotation, bodyAnchor.rotation),
                leftIndexFistCurl = _upperLimbProvider.GetPose(SeatedHandSide.Left)[4],
                frames = trace
            };
            string evidencePath = Path.Combine(evidenceDirectory, "game03-openxr-arm-only-runtime.json");
            File.WriteAllText(evidencePath, JsonUtility.ToJson(evidence, true),
                new System.Text.UTF8Encoding(false));
            TestContext.WriteLine(
                $"Arm-only OpenXR path: wrist residual={evidence.wristResidualM:F6} m; " +
                $"elbow displacement={evidence.elbowDisplacementM:F6} m; " +
                $"opposite wrist drift={evidence.oppositeWristDriftM:F6} m; " +
                $"input={evidence.wristInputProvenance}; output={evidence.solvedArmOutputProvenance}; " +
                $"trace={evidencePath}");
        }

        void CreateArmOnlyIntegrationRig()
        {
            GameObject armOnlyPrefab = Resources.Load<GameObject>("UpperLimbArmOnly");
            Assert.IsNotNull(armOnlyPrefab, "The saved Game03 arm-only development prefab is required.");
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab");
            Assert.IsNotNull(handsPrefab, "The existing Game03 first-person hand rig is required.");

            _playerRoot = new GameObject("Arm-only OpenXR test player root");
            _ownsPlayerRoot = true;
            _playerRoot.transform.SetPositionAndRotation(
                new Vector3(0.6f, 0f, -0.8f), Quaternion.Euler(0f, 27f, 0f));
            _body = UnityEngine.Object.Instantiate(armOnlyPrefab);
            _ownsBody = true;
            _body.transform.SetParent(_playerRoot.transform, false);
            _body.transform.localPosition = Vector3.zero;
            _body.transform.localRotation = Quaternion.identity;

            _poseController = _body.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(_poseController);
            Assert.IsTrue(_poseController.enabled);
            foreach (HandRigDriver driver in _body.GetComponentsInChildren<HandRigDriver>(true))
            {
                Assert.IsTrue(driver && driver.CacheBones(),
                    "The saved Elena hand rigs must resolve their existing finger bones.");
                if (driver.IsMirrored) _leftDriver = driver;
                else _rightDriver = driver;
            }
            Assert.IsNotNull(_leftDriver);
            Assert.IsNotNull(_rightDriver);

            _handsInstance = UnityEngine.Object.Instantiate(handsPrefab);
            _ownsHandsInstance = true;
            _handsInstance.transform.SetParent(_playerRoot.transform, false);
            _handsInstance.transform.localPosition = Vector3.zero;
            _handsInstance.transform.localRotation = Quaternion.identity;
            _handsInstance.transform.localScale = Vector3.one;
            _handPair = _handsInstance.GetComponent<ControllerHandPair>();
            _router = _handsInstance.GetComponent<HandInputRouter>();

            var originObject = new GameObject("Arm-only synthetic OpenXR tracking origin");
            _trackingSpace = originObject.transform;
            _trackingSpace.SetPositionAndRotation(
                new Vector3(2.4f, 1.2f, -1.1f), Quaternion.Euler(0f, -41f, 0f));
            Assert.IsTrue(BilateralUpperLimbRuntimeInstaller.TryInstall(
                    _body, _handsInstance, _trackingSpace,
                    out _runtimeController, out string installError), installError);
            _runtimeController.preventProxyPenetration = false;
            _runtimeController.maximumJointSpeedDegPerSecond = 1000f;
            _runtimeController.maximumJointAccelerationDegPerSecondSquared = 10000f;

            _trackedHands = _body.AddComponent<StreetTrackedHands>();
            _ownsTrackedHands = true;
            _trackedHands.useTrackedControllerFallback = false;
            _trackedHands.controlSmoothingSeconds = 0.016f;
            _trackedHands.Bind(_poseController, _trackingSpace);
        }

        [Serializable]
        sealed class ArmOnlyOpenXrRuntimeEvidence
        {
            public int schemaVersion;
            public string unityVersion;
            public string baselineCommit;
            public bool simulatedSoftwareOnly;
            public bool actualHardwareUsed;
            public string bodyPrefab;
            public string handRigPrefab;
            public int skeletonWriterCount;
            public int sharedArmRuntimeCount;
            public string inputSource;
            public string wristInputProvenance;
            public string solvedArmOutputProvenance;
            public float wristResidualM;
            public float elbowDisplacementM;
            public float oppositeWristDriftM;
            public float bodyAnchorPositionDriftM;
            public float bodyAnchorRotationDriftDeg;
            public float leftIndexFistCurl;
            public List<ArmOnlyOpenXrFrameEvidence> frames;
        }

        [Serializable]
        sealed class ArmOnlyOpenXrFrameEvidence
        {
            public int frame;
            public Vector3 shoulderWorldM;
            public Vector3 elbowWorldM;
            public Vector3 wristWorldM;
            public Vector3 wristTargetWorldM;
            public Vector3 oppositeWristWorldM;
            public float wristResidualM;
            public string outputProvenance;
            public string inputProvenance;
            public string inputSourceId;
            public string inputFrameStatus;
        }

        static void CaptureArmComposition(FullBodyPoseController body, string path)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return;
            const int width = 1280;
            const int height = 720;
            Transform bodySpace = body.bodySpace ? body.bodySpace : body.transform;
            Vector3 center = (body.leftUpperArm.position + body.rightUpperArm.position +
                body.leftWrist.position + body.rightWrist.position) * 0.25f;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            GameObject cameraObject = new GameObject("B1 OpenXR end-to-end evidence camera");
            GameObject lightObject = new GameObject("B1 OpenXR end-to-end evidence light");
            Camera camera = cameraObject.AddComponent<Camera>();
            Light light = lightObject.AddComponent<Light>();
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D image = null;
            RenderTexture previous = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            UnityEngine.Rendering.AmbientMode previousAmbientMode = RenderSettings.ambientMode;
            Color previousAmbientLight = RenderSettings.ambientLight;
            Color previousAmbientSky = RenderSettings.ambientSkyColor;
            Color previousAmbientEquator = RenderSettings.ambientEquatorColor;
            Color previousAmbientGround = RenderSettings.ambientGroundColor;
            try
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.48f, 0.52f, 0.60f);
                RenderSettings.ambientEquatorColor = new Color(0.34f, 0.34f, 0.38f);
                RenderSettings.ambientGroundColor = new Color(0.20f, 0.20f, 0.23f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
                camera.fieldOfView = 48f;
                camera.aspect = width / (float)height;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20f;
                camera.cullingMask = ~0;
                camera.transform.position = center + bodySpace.forward * 1.25f + bodySpace.up * 0.04f;
                camera.transform.rotation = Quaternion.LookRotation(center - camera.transform.position, bodySpace.up);
                light.type = LightType.Directional;
                light.intensity = 1.8f;
                light.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previous;
                RenderSettings.ambientMode = previousAmbientMode;
                RenderSettings.ambientLight = previousAmbientLight;
                RenderSettings.ambientSkyColor = previousAmbientSky;
                RenderSettings.ambientEquatorColor = previousAmbientEquator;
                RenderSettings.ambientGroundColor = previousAmbientGround;
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
                if (image) UnityEngine.Object.DestroyImmediate(image);
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        static int SetEmbeddedHandRenderersVisible(GameObject body, bool visible)
        {
            int count = 0;
            string[] handRoots = { "ElenaHand_L", "ElenaHand_R" };
            Transform[] transforms = body.GetComponentsInChildren<Transform>(true);
            for (int side = 0; side < handRoots.Length; side++)
            {
                Transform handRoot = null;
                for (int i = 0; i < transforms.Length; i++)
                {
                    if (transforms[i].name == handRoots[side])
                    {
                        handRoot = transforms[i];
                        break;
                    }
                }
                if (!handRoot) continue;
                Renderer[] renderers = handRoot.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    renderers[i].enabled = visible;
                    count++;
                }
            }
            return count;
        }

        [Serializable]
        sealed class B1OpticalRuntimeEvidence
        {
            public int schemaVersion;
            public string unityVersion;
            public string graphicsDeviceType;
            public bool simulatedSoftwareOnly;
            public string inputSubsystem;
            public string bodyPrefabPath;
            public string handsPrefabPath;
            public int hostCount;
            public int routerCount;
            public int providerCount;
            public bool embeddedHandRenderersHidden;
            public int hiddenEmbeddedHandRendererCount;
            public string leftInputSource;
            public string rightInputSource;
            public Vector3 leftWristTargetWorldM;
            public Vector3 rightWristTargetWorldM;
            public Vector3 leftWristActualWorldM;
            public Vector3 rightWristActualWorldM;
            public float leftWristResidualM;
            public float rightWristResidualM;
            public bool leftProviderSelected;
            public bool rightProviderSelected;
            public float leftIndexFistCurl;
            public float rightMiddleFistCurl;
            public float leftIndexRecoveredOpen;
            public float rightMiddleRecoveredOpen;
            public float leftRoutedWristResidualM;
            public float rightRoutedWristResidualM;
            public bool leftLossRecovered;
            public bool rightContinuedDuringLeftLoss;
            public string capturePath;
        }
#endif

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
            _ownsBody = true;
            _trackingSpace.SetPositionAndRotation(new Vector3(2.4f, 1.2f, -1.1f), Quaternion.Euler(0f, -41f, 0f));

            _trackedHands = _body.AddComponent<StreetTrackedHands>();
            _ownsTrackedHands = true;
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
            if (_ownsTrackedHands && _trackedHands)
                _trackedHands.enabled = false;
            if (_handTrackingSubsystemField != null)
                _handTrackingSubsystemField.SetValue(null, _previousHandTrackingSubsystem);
            StreetTrackedHandsSyntheticProvider.Left = StreetTrackedHandsSyntheticProvider.Right = null;
            if (_ownsTrackedHands && _trackedHands) UnityEngine.Object.Destroy(_trackedHands);
            if (_ownsHandsInstance && _handsInstance) UnityEngine.Object.Destroy(_handsInstance);
            if (_ownsBody && _body) UnityEngine.Object.Destroy(_body);
            if (_ownsPlayerRoot && _playerRoot) UnityEngine.Object.Destroy(_playerRoot);
            if (_trackingSpace) UnityEngine.Object.Destroy(_trackingSpace.gameObject);
            if (_subsystem != null)
            {
                if (_subsystem.running) _subsystem.Stop();
                _subsystem.Destroy();
            }
            _body = null;
            _handsInstance = null;
            _trackedHands = null;
            _trackingSpace = null;
            _runtimeController = null;
            _handPair = null;
            _router = null;
            _upperLimbProvider = null;
            _leftDriver = _rightDriver = null;
            _ownsBody = false;
            _ownsHandsInstance = false;
            _ownsPlayerRoot = false;
            _ownsTrackedHands = false;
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
