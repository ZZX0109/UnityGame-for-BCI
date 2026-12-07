using System;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.OpenXR;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using Neuralife.XR;

namespace StreetCrossing.Integration
{
    /// <summary>
    /// Drives Game03's Elena avatar from optical OpenXR hand joints. Each side is
    /// independent: optical tracking wins, a physically tracked controller is the
    /// second choice (with synthetic fingers from its grip), and loss of both returns
    /// only that side to its ordinary standing/seated wrist target and open hand.
    ///
    /// XR Hands joint poses are in tracking-space. This component always converts
    /// them through PicoRig.TrackingSpace before passing world positions to the body
    /// solver, so recentering and snap turns stay in the same coordinate contract.
    /// </summary>
    [AddComponentMenu("StreetCrossing/Tracked Hands")]
    [DisallowMultipleComponent]
    public sealed class StreetTrackedHands : MonoBehaviour
    {
        const string OpticalWristSourceId = "Neuralife.StreetTrackedHands.OpenXR";
        const string ControllerWristSourceId = "Neuralife.StreetTrackedHands.XRController";
        const string NaturalRestWristSourceId = "Neuralife.StreetTrackedHands.NaturalRest";
        const string PalmOrientationSourceId = "Neuralife.StreetTrackedHands.PalmOrientation";

        public enum InputSource
        {
            None,
            OpticalHandTracking,
            Controller,
            NaturalRest
        }

        [Header("Runtime binding")]
        public FullBodyPoseController poseController;
        [Tooltip("Tracking-space origin (normally PicoRig.TrackingSpace), not the player root.")]
        public Transform trackingSpace;

        [Header("Controller fallback")]
        public bool useTrackedControllerFallback = true;
        [Range(0.016f, 0.25f)]
        public float controlSmoothingSeconds = 0.06f;

        [Header("Diagnostics")]
        [Tooltip("Log raw XR joints versus the rendered skeleton at ~1 Hz. Off by default; the Hand Sync Lab enables it.")]
        public bool diagnosticsEnabled;

        [Header("Hand orientation calibration")]
        [Tooltip("Optional per-user rotation calibration applied after the tracked wrist/palm orientation.")]
        public Vector3 leftRotationOffsetEuler;
        public Vector3 rightRotationOffsetEuler;

        public InputSource LeftSource => _left.Source;
        public InputSource RightSource => _right.Source;
        public bool RightGestureTracked => isActiveAndEnabled && _right.Source == InputSource.OpticalHandTracking && _right.GestureJointsValid;
        public bool OpticalSubsystemRunning => _subsystem != null && _subsystem.running;

        // XR Hands 1.4 uses Wrist=1, Palm=2. TrackedJoint intentionally preserves
        // the VirtualHand module's older Palm=1, Wrist=2 layout, so map every joint
        // explicitly instead of casting the enum values.
        static readonly XRHandJointID[] SourceJointIds =
        {
            XRHandJointID.Palm, XRHandJointID.Wrist,
            XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal,
            XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip,
            XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal,
            XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip,
            XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal,
            XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip,
            XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal,
            XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip,
            XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal,
            XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip
        };

        static readonly TrackedJoint[] TargetJointIds =
        {
            TrackedJoint.Palm, TrackedJoint.Wrist,
            TrackedJoint.ThumbMetacarpal, TrackedJoint.ThumbProximal,
            TrackedJoint.ThumbDistal, TrackedJoint.ThumbTip,
            TrackedJoint.IndexMetacarpal, TrackedJoint.IndexProximal,
            TrackedJoint.IndexIntermediate, TrackedJoint.IndexDistal, TrackedJoint.IndexTip,
            TrackedJoint.MiddleMetacarpal, TrackedJoint.MiddleProximal,
            TrackedJoint.MiddleIntermediate, TrackedJoint.MiddleDistal, TrackedJoint.MiddleTip,
            TrackedJoint.RingMetacarpal, TrackedJoint.RingProximal,
            TrackedJoint.RingIntermediate, TrackedJoint.RingDistal, TrackedJoint.RingTip,
            TrackedJoint.LittleMetacarpal, TrackedJoint.LittleProximal,
            TrackedJoint.LittleIntermediate, TrackedJoint.LittleDistal, TrackedJoint.LittleTip
        };

        sealed class SideState
        {
            public readonly SeatedHandSide Side;
            public readonly Pose[] JointPoses = new Pose[(int)TrackedJoint.JointCount];
            public readonly bool[] JointValidity = new bool[(int)TrackedJoint.JointCount];
            public readonly float[] Controls = new float[20];
            public HandRigDriver Driver;
            public Transform WristBone;
            public float[] OpenControls;
            public float[] FistControls;
            public Quaternion WristRestLocalRotation;
            public Quaternion PalmFrameInWrist;
            public bool HasPalmFrame;
            public bool GestureJointsValid;
            public float LastDynamicUpdate = float.NegativeInfinity;
            public InputSource Source = InputSource.None;
            public bool WarnedMissingDriver;

            // Last measured side state, for the gated XR-vs-skeleton telemetry.
            public Vector3 LastWristTargetWorld;
            public bool HasWristTarget;
            public Quaternion LastTrackedPalm = Quaternion.identity;
            public bool HasPalmSample;

            // Authored flexion range per channel (index = finger*3+channel, degrees),
            // measured once on this side's actual Elena hand when the driver binds.
            // Authored open clip bend -> control 0, authored closed clip bend -> control 1.
            public float[] AuthoredOpenBend;
            public float[] AuthoredClosedBend;
            public string LastNaturalRestPoseName = string.Empty;
            public bool HasAppliedNaturalRestTarget;

            public SideState(SeatedHandSide side)
            {
                Side = side;
            }
        }

        readonly SideState _left = new SideState(SeatedHandSide.Left);
        readonly SideState _right = new SideState(SeatedHandSide.Right);
        XRHandSubsystem _subsystem;
        TrackedAvatarBodyAligner _bodyAligner;
        HandGestureRecognizer _recognizer;
        BilateralUpperLimbController _upperLimbController;
        float _nextReferenceRetry;

        void Awake()
        {
            ResolveReferences();
        }

        void OnEnable()
        {
            ResolveReferences();
            ConnectSubsystem();
        }

        void OnDisable()
        {
            DisconnectSubsystem();
            InvalidateGesture(_left);
            InvalidateGesture(_right);
            // Component lifecycle boundary: a re-enable or rebind is a genuinely new
            // tracking session; both sides' elbow hints must not survive it.
            if (poseController)
                poseController.ResetTrackedElbowContinuity();
        }

        /// <summary>
        /// Bind the body solver and tracking origin after the host creates the
        /// full-body instance. The tracking origin must be PicoRig.TrackingSpace.
        /// Rebinding is a session boundary: both sides' elbow hints are dropped.
        /// </summary>
        public void Bind(FullBodyPoseController controller, Transform origin)
        {
            poseController = controller;
            trackingSpace = origin;
            if (poseController)
                poseController.ResetTrackedElbowContinuity();
            ResolveReferences();
            ConnectSubsystem();
        }

        void Update()
        {
            if (_bodyAligner) _bodyAligner.AlignNow();
            if ((!poseController || !trackingSpace || !_left.Driver || !_right.Driver) &&
                Time.unscaledTime >= _nextReferenceRetry)
            {
                ResolveReferences();
                _nextReferenceRetry = Time.unscaledTime + 0.5f;
            }
            ConnectSubsystem();
            ResolveUpperLimbRuntime();

            EmitDiagnosticsIfDue();

            if (_subsystem == null || !_subsystem.running)
            {
                ApplyFallback(_left);
                ApplyFallback(_right);
                return;
            }

            // A provider or loader can stop updating without destroying its subsystem.
            // Recover each stale side independently rather than freezing both hands.
            float now = Time.unscaledTime;
            if (now - _left.LastDynamicUpdate > 0.2f)
                ApplyFallback(_left);
            if (now - _right.LastDynamicUpdate > 0.2f)
                ApplyFallback(_right);
        }

        void ResolveReferences()
        {
            if (!_bodyAligner) _bodyAligner = GetComponent<TrackedAvatarBodyAligner>();
            if (!_recognizer) _recognizer = GetComponentInChildren<HandGestureRecognizer>(true);
            if (!poseController)
                poseController = GetComponentInChildren<FullBodyPoseController>(true);
            ResolveUpperLimbRuntime();

            if (!trackingSpace)
            {
                PicoRig rig = GetComponentInParent<PicoRig>();
                if (!rig)
                    rig = FindObjectOfType<PicoRig>();
                if (rig)
                    trackingSpace = rig.TrackingSpace;
            }

            // The controller, bodySpace, and Elena hand roots are not guaranteed to
            // share one branch. This component is bound to BodyInstance, so search that
            // avatar root first and then the explicitly wired rig subtrees.
            var drivers = GetComponentsInChildren<HandRigDriver>(true);
            if (drivers.Length == 0 && poseController && poseController.bodySpace)
                drivers = poseController.bodySpace.GetComponentsInChildren<HandRigDriver>(true);
            if (drivers.Length == 0 && poseController)
                drivers = poseController.GetComponentsInChildren<HandRigDriver>(true);

            HandRigDriver left = null, right = null;
            foreach (var driver in drivers)
            {
                if (!driver)
                    continue;
                if (driver.IsMirrored) left = driver;
                else right = driver;
            }

            BindDriver(_left, left, poseController ? poseController.leftWrist : null);
            BindDriver(_right, right, poseController ? poseController.rightWrist : null);
        }

        void ResolveUpperLimbRuntime()
        {
            if (_upperLimbController || !poseController)
                return;
            _upperLimbController = poseController.GetComponent<BilateralUpperLimbController>();
            if (!_upperLimbController)
                _upperLimbController = poseController.GetComponentInParent<BilateralUpperLimbController>();
            if (!_upperLimbController)
                _upperLimbController = poseController.GetComponentInChildren<BilateralUpperLimbController>(true);
        }

        public bool CanAcceptTrackedWristInput(
            SeatedHandSide side, UpperLimbInputProvenance incomingProvenance)
        {
            if (!_upperLimbController)
                return true;
            if (!_upperLimbController.IsReady ||
                (side != SeatedHandSide.Left && side != SeatedHandSide.Right) ||
                WristProvenancePriority(incomingProvenance) == 0)
                return false;
            return !HasExternalMotionOwner(side, incomingProvenance);
        }

        bool HasExternalMotionOwner(SeatedHandSide side, UpperLimbInputProvenance incomingProvenance)
        {
            if (!_upperLimbController)
                return false;
            if (_upperLimbController.HasActiveJointControlSource(side))
                return true;
            if (!_upperLimbController.HasActiveWristTarget(side))
                return false;

            bool trackedHandsOwnTarget =
                _upperLimbController.IsWristTargetInputSource(side, OpticalWristSourceId) ||
                _upperLimbController.IsWristTargetInputSource(side, ControllerWristSourceId) ||
                _upperLimbController.IsWristTargetInputSource(side, NaturalRestWristSourceId);
            if (trackedHandsOwnTarget)
                return false;
            if (!_upperLimbController.TryGetWristTargetInputMetadata(
                    side, out UpperLimbInputProvenance activeProvenance, out _))
                return true;
            return WristProvenancePriority(incomingProvenance) <=
                   WristProvenancePriority(activeProvenance);
        }

        static int WristProvenancePriority(UpperLimbInputProvenance provenance)
        {
            switch (provenance)
            {
                case UpperLimbInputProvenance.SensorMeasured: return 3;
                case UpperLimbInputProvenance.DeviceEstimate: return 2;
                case UpperLimbInputProvenance.KinematicInference: return 1;
                default: return 0;
            }
        }

        void BindDriver(SideState state, HandRigDriver driver, Transform wristBone)
        {
            bool driverChanged = state.Driver != driver;
            bool wristChanged = state.WristBone != wristBone;
            if (!driverChanged && !wristChanged && state.HasPalmFrame)
                return;

            state.Driver = driver;
            state.WristBone = wristBone;

            if (driverChanged)
            {
                state.OpenControls = PoseLibrary.OpenPose(driver);
                state.FistControls = PoseLibrary.FistPose(driver);
                Array.Copy(state.OpenControls, state.Controls, 20);
            }

            state.HasPalmFrame = false;
            if (wristChanged && wristBone)
                state.WristRestLocalRotation = wristBone.localRotation;
            if (driver && wristBone)
            {
                state.HasPalmFrame = TryCapturePalmFrameInWrist(driver, wristBone, out state.PalmFrameInWrist);
                // One-time per binding: measure what bend angle the authored open and
                // closed clips actually produce on THIS hand's bones, so optical
                // flexion normalizes into the driver's real authored span.
                if (driverChanged || state.AuthoredOpenBend == null)
                    MeasureAuthoredFlexionRange(state, driver);
            }
            if (driver && wristBone && !state.HasPalmFrame)
                Debug.LogWarning($"[StreetTrackedHands] {state.Side} palm frame could not be calibrated from the Elena wrist/middle/index landmarks.");
        }

        /// <summary>
        /// Measures the geometric bend of every flexion triplet on the actual Elena
        /// bones while the driver holds its authored open pose and again at its
        /// authored closed pose, then restores the previous live controls and every
        /// bone transform exactly as they were. Runs once per binding, never per
        /// frame; the arrays are only replaced on success.
        /// </summary>
        static void MeasureAuthoredFlexionRange(SideState state, HandRigDriver driver)
        {
            var openBend = new float[15];
            var closedBend = new float[15];
            if (!TryMeasureClipBends(driver, state, PoseLibrary.OpenPose(driver), openBend) ||
                !TryMeasureClipBends(driver, state, PoseLibrary.FistPose(driver), closedBend))
                return;                                    // keep previous/null calibration

            state.AuthoredOpenBend = openBend;
            state.AuthoredClosedBend = closedBend;
            Debug.Log($"[StreetTrackedHands] {state.Side} authored flexion range calibrated " +
                      $"(index MCP open={openBend[3]:0.#}deg closed={closedBend[3]:0.#}deg).");
        }

        /// <summary>
        /// Applies <paramref name="clipControls"/> through the driver's real control
        /// path, records each flexion triplet's bend from the resulting bone
        /// geometry, then restores the prior controls and bone transforms.
        /// </summary>
        static bool TryMeasureClipBends(HandRigDriver driver, SideState state, float[] clipControls, float[] bends)
        {
            if (clipControls == null || clipControls.Length != 20)
                return false;

            Transform[] bones = driver.GetComponentsInChildren<Transform>(true);
            var rotations = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++) rotations[i] = bones[i].localRotation;
            float[] savedControls = (float[])driver.LastControls.Clone();
            try
            {
                driver.SetControls(clipControls);
                for (int i = 0; i < 15; i++)
                {
                    if (!HandJointRetargeter.TryGetFlexionTriplet(i / 3, i % 3,
                            out TrackedJoint a, out TrackedJoint m, out TrackedJoint b))
                        return false;
                    bends[i] = TripletBendOnBones(driver, a, m, b);
                    if (float.IsNaN(bends[i])) return false;
                }
                return true;
            }
            finally
            {
                driver.SetControls(savedControls);
                for (int i = 0; i < bones.Length; i++) bones[i].localRotation = rotations[i];
            }
        }

        static float TripletBendOnBones(HandRigDriver driver, TrackedJoint a, TrackedJoint m, TrackedJoint b)
        {
            Transform aBone = FindLandmark(driver.transform, HandJointRetargeter.ElenaBoneName(a));
            Transform mBone = FindLandmark(driver.transform, HandJointRetargeter.ElenaBoneName(m));
            Transform bBone = FindLandmark(driver.transform, HandJointRetargeter.ElenaBoneName(b));
            if (!aBone || !mBone || !bBone)
                return float.NaN;
            return HandJointRetargeter.BendDeg(aBone.position, mBone.position, bBone.position);
        }

        void ConnectSubsystem()
        {
            XRHandSubsystem next = HandTracking.subsystem;
            if (_subsystem == next)
                return;

            DisconnectSubsystem();
            _subsystem = next;
            if (_subsystem != null)
                _subsystem.updatedHands += OnHandsUpdated;
        }

        void DisconnectSubsystem()
        {
            if (_subsystem != null)
            {
                _subsystem.updatedHands -= OnHandsUpdated;
                if (poseController) poseController.ResetTrackedElbowContinuity();
            }
            _subsystem = null;
        }

        void OnHandsUpdated(XRHandSubsystem subsystem,
                            XRHandSubsystem.UpdateSuccessFlags updateSuccessFlags,
                            XRHandSubsystem.UpdateType updateType)
        {
            if (subsystem != _subsystem || updateType != XRHandSubsystem.UpdateType.Dynamic)
                return;

            if (_bodyAligner) _bodyAligner.AlignNow();

            float now = Time.unscaledTime;
            _left.LastDynamicUpdate = now;
            _right.LastDynamicUpdate = now;
            const XRHandSubsystem.UpdateSuccessFlags leftRequired =
                XRHandSubsystem.UpdateSuccessFlags.LeftHandRootPose |
                XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints;
            const XRHandSubsystem.UpdateSuccessFlags rightRequired =
                XRHandSubsystem.UpdateSuccessFlags.RightHandRootPose |
                XRHandSubsystem.UpdateSuccessFlags.RightHandJoints;

            // XRHand objects hold mutable native buffers. Only consume a side when
            // this callback reports fresh root AND joint samples; otherwise an old
            // still-isTracked flag or buffer must not be mistaken for a new frame.
            if ((updateSuccessFlags & leftRequired) == leftRequired)
                ProcessHand(_left, subsystem.leftHand);
            else
                ApplyFallback(_left);

            if ((updateSuccessFlags & rightRequired) == rightRequired)
                ProcessHand(_right, subsystem.rightHand);
            else
                ApplyFallback(_right);
        }

        void ProcessHand(SideState state, XRHand hand)
        {
            if (TryApplyOpticalHand(state, hand))
            {
                SetSource(state, InputSource.OpticalHandTracking);
                return;
            }

            ApplyFallback(state);
        }

        bool TryApplyOpticalHand(SideState state, XRHand hand)
        {
            if (!hand.isTracked || !trackingSpace || !poseController)
                return false;

            Array.Clear(state.JointValidity, 0, state.JointValidity.Length);
            for (int i = 0; i < SourceJointIds.Length; i++)
            {
                XRHandJoint joint = hand.GetJoint(SourceJointIds[i]);
                if (!joint.TryGetPose(out Pose localPose))
                    continue;

                Pose worldPose = ToWorldPose(localPose);
                if (!IsFinite(worldPose.position) || !IsFinite(worldPose.rotation))
                    continue;

                int destination = (int)TargetJointIds[i];
                state.JointPoses[destination] = worldPose;
                state.JointValidity[destination] = true;
            }

            int wristIndex = (int)TrackedJoint.Wrist;
            Pose wristPose;
            if (state.JointValidity[wristIndex])
            {
                wristPose = state.JointPoses[wristIndex];
            }
            else
            {
                // XRHand.rootPose is defined at the wrist and points toward the fingers.
                wristPose = ToWorldPose(hand.rootPose);
                if (!IsFinite(wristPose.position) || !IsFinite(wristPose.rotation))
                    return false;
            }

            // OpenXR's Palm joint quaternion uses its own anatomical axes. Build the
            // target from the same three measured points as the Elena model frame so
            // finger direction and the mirrored left-hand normal stay consistent.
            int middleBaseIndex = (int)TrackedJoint.MiddleProximal;
            int indexBaseIndex = (int)TrackedJoint.IndexProximal;
            if (!state.JointValidity[middleBaseIndex] || !state.JointValidity[indexBaseIndex] ||
                !TryBuildPalmFrame(wristPose.position,
                    state.JointPoses[middleBaseIndex].position,
                    state.JointPoses[indexBaseIndex].position,
                    out Quaternion handRotation))
                return false;

            ResetIfSourceChanged(state, InputSource.OpticalHandTracking);
            if (_upperLimbController)
            {
                if (!_upperLimbController.IsReady ||
                    !CanAcceptTrackedWristInput(
                        state.Side, UpperLimbInputProvenance.SensorMeasured) ||
                    !TryGetTrackedWristRotation(state, handRotation, out Quaternion wristRotation) ||
                    !_upperLimbController.TrySetWristTargetWorld(
                        state.Side, wristPose.position, wristRotation,
                        UpperLimbInputProvenance.SensorMeasured, OpticalWristSourceId,
                        out _))
                    return false;
            }
            else if (!poseController.ApplyTrackedWrist(
                         state.Side, wristPose.position, Time.unscaledDeltaTime))
            {
                return false;
            }

            state.HasAppliedNaturalRestTarget = false;
            state.HasWristTarget = true;
            state.LastWristTargetWorld = wristPose.position;
            state.LastTrackedPalm = handRotation;
            state.HasPalmSample = true;

            if (state.Driver)
            {
                if (!_upperLimbController)
                    ApplyTrackedPalmOrientation(state.Side, handRotation);
                float[] fallback = state.Driver.LastControls;
                HandJointRetargeter.FillControls(
                    state.Controls, state.JointPoses, state.JointValidity, fallback,
                    state.AuthoredOpenBend, state.AuthoredClosedBend);
                UpdateControls(state, state.Controls);
                // Partial optical frames can still animate the wrist. Only classify
                // a hand shape when every finger has fresh joint positions.
                state.GestureJointsValid = true;
                for (int i = (int)TrackedJoint.ThumbMetacarpal; i <= (int)TrackedJoint.LittleTip; i++)
                    state.GestureJointsValid &= state.JointValidity[i];
                float palmLength = Vector3.Distance(wristPose.position, state.JointPoses[middleBaseIndex].position);
                float tipGap = Vector3.Distance(state.JointPoses[(int)TrackedJoint.ThumbTip].position,
                                                state.JointPoses[(int)TrackedJoint.IndexTip].position);
                if (_recognizer)
                    _recognizer.SetOpticalTipGap(state.Side, state.GestureJointsValid ? tipGap / palmLength : float.NaN);
            }
            else
            {
                WarnMissingDriver(state);
            }

            return true;
        }

        void InvalidateGesture(SideState state)
        {
            state.GestureJointsValid = false;
            if (_recognizer) _recognizer.SetOpticalTipGap(state.Side, float.NaN);
        }

        /// <summary>
        /// Maps a Unity XR controller grip rotation into the per-side tracked
        /// palm-frame convention that <see cref="TryBuildPalmFrame"/> produces from
        /// optical joints, so the controller fallback and the optical path feed
        /// <see cref="ApplyTrackedPalmOrientation"/> with the same contract.
        ///
        /// Documented inputs (Unity XR CommonUsages.deviceRotation / OpenXR grip):
        /// the SAME axis layout is reported for both hands — +Z points the way the
        /// controller points (≈ finger direction), +Y runs up the handle top where
        /// the thumbs rest, +X completes the right-handed frame. The anatomical
        /// palm normal of a naturally gripped controller points away from the
        /// handle, i.e. along -Y_grip, for both hands.
        ///
        /// The tracked convention, however, is anatomical and mirrored:
        /// cross(fingers, index) points out of the PALM for the right hand (index on
        /// the midline side) and out of the BACK for the left hand (index on the
        /// opposite side). The optical path matches it automatically because the
        /// per-side capture bakes whatever the same formula yields for that side's
        /// joints; a raw grip rotation has no such per-side flip, so:
        ///   right:  palm frame = grip * 180° roll about +Z (up := -Y_grip, out of palm)
        ///   left:   palm frame = grip            (up := +Y_grip, out of the back,
        ///                                   matching the mirrored tracked normal)
        /// With this mapping a common physical controller orientation produces
        /// matching physical palm directions on both hands.
        /// </summary>
        public static Quaternion ControllerGripToPalmFrame(Quaternion gripRotation, SeatedHandSide side)
        {
            return side == SeatedHandSide.Left
                ? gripRotation
                : gripRotation * Quaternion.Euler(0f, 0f, 180f);
        }

        void ApplyFallback(SideState state)
        {
            InvalidateGesture(state);
            bool hasSharedRuntime = _upperLimbController;
            if (hasSharedRuntime && !_upperLimbController.IsReady)
                return;

            if (useTrackedControllerFallback && TryReadTrackedController(state.Side,
                    out Pose controllerPose, out float grip))
            {
                if (hasSharedRuntime && !CanAcceptTrackedWristInput(
                        state.Side, UpperLimbInputProvenance.DeviceEstimate))
                    return;

                // Controller input implies the controller source: clear this side's
                // elbow history BEFORE its first solve of the new source (arm/commit).
                ResetIfSourceChanged(state, InputSource.Controller);
                Quaternion controllerPalm = ControllerGripToPalmFrame(controllerPose.rotation, state.Side);
                bool wristApplied = hasSharedRuntime
                    ? TryGetTrackedWristRotation(state, controllerPalm, out Quaternion controllerWristRotation) &&
                      _upperLimbController.TrySetWristTargetWorld(
                          state.Side, controllerPose.position, controllerWristRotation,
                          UpperLimbInputProvenance.DeviceEstimate, ControllerWristSourceId, out _)
                    : poseController && poseController.ApplyTrackedWrist(
                          state.Side, controllerPose.position, Time.unscaledDeltaTime);
                if (wristApplied)
                {
                    state.HasAppliedNaturalRestTarget = false;
                    state.LastNaturalRestPoseName = string.Empty;
                    state.HasWristTarget = true;
                    state.LastWristTargetWorld = controllerPose.position;
                    state.LastTrackedPalm = controllerPalm;
                    state.HasPalmSample = true;

                    if (state.Driver)
                    {
                        if (!hasSharedRuntime)
                            ApplyTrackedPalmOrientation(state.Side, state.LastTrackedPalm);
                        BlendGripControls(state, grip);
                        UpdateControls(state, state.Controls);
                    }
                    else
                    {
                        WarnMissingDriver(state);
                    }

                    SetSource(state, InputSource.Controller);
                    return;
                }
            }

            if (!poseController)
                return;

            Vector3 restTarget = NaturalWristWorldPosition(state.Side);
            bool enteringNaturalRest = state.Source != InputSource.NaturalRest;
            if (hasSharedRuntime)
            {
                if (!CanAcceptTrackedWristInput(
                        state.Side, UpperLimbInputProvenance.KinematicInference))
                    return;

                string poseName = poseController.CurrentPoseName ?? string.Empty;
                bool hasOwnedRestTarget = _upperLimbController.HasActiveWristTarget(state.Side) &&
                    _upperLimbController.IsWristTargetInputSource(state.Side, NaturalRestWristSourceId);
                bool needsRestTarget = !state.HasAppliedNaturalRestTarget || !hasOwnedRestTarget ||
                    !string.Equals(state.LastNaturalRestPoseName, poseName, StringComparison.Ordinal);
                if (needsRestTarget)
                {
                    Transform wristBone = state.WristBone ? state.WristBone :
                        state.Side == SeatedHandSide.Left ? poseController.leftWrist : poseController.rightWrist;
                    if (!wristBone)
                        return;

                    ResetIfSourceChanged(state, InputSource.NaturalRest);
                    if (!_upperLimbController.TrySetWristTargetWorld(
                            state.Side, restTarget, wristBone.rotation,
                            UpperLimbInputProvenance.KinematicInference,
                            NaturalRestWristSourceId, out _))
                        return;

                    state.HasAppliedNaturalRestTarget = true;
                    state.LastNaturalRestPoseName = poseName;
                    state.HasWristTarget = true;
                    state.LastWristTargetWorld = restTarget;
                    state.HasPalmSample = false;
                }
            }
            else
            {
                ResetIfSourceChanged(state, InputSource.NaturalRest);
                poseController.ApplyTrackedWrist(state.Side, restTarget, Time.unscaledDeltaTime);

                state.HasWristTarget = true;
                state.LastWristTargetWorld = restTarget;
                state.HasPalmSample = false;   // no measured orientation on the rest branch

                if (state.WristBone)
                    state.WristBone.localRotation = state.WristRestLocalRotation;
            }

            if (state.Driver)
            {
                if (!hasSharedRuntime || enteringNaturalRest)
                {
                    Array.Copy(state.OpenControls, state.Controls, 20);
                    UpdateControls(state, state.Controls);
                }
            }
            else
            {
                WarnMissingDriver(state);
            }

            SetSource(state, InputSource.NaturalRest);
        }

        bool TryReadTrackedController(SeatedHandSide side, out Pose worldPose, out float grip)
        {
            worldPose = Pose.identity;
            grip = 0f;
            if (!trackingSpace)
                return false;

            XRNode node = side == SeatedHandSide.Left ? XRNode.LeftHand : XRNode.RightHand;
            InputDevice device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid ||
                (device.characteristics & InputDeviceCharacteristics.Controller) == 0 ||
                (device.characteristics & InputDeviceCharacteristics.HandTracking) != 0)
                return false;

            if (!device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked ||
                !device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState tracking) ||
                (tracking & (InputTrackingState.Position | InputTrackingState.Rotation)) !=
                    (InputTrackingState.Position | InputTrackingState.Rotation) ||
                !device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 localPosition) ||
                !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion localRotation) ||
                !IsFinite(localPosition) || !IsFinite(localRotation))
                return false;

            worldPose = new Pose(
                trackingSpace.TransformPoint(localPosition),
                (trackingSpace.rotation * localRotation).normalized);

            if (!device.TryGetFeatureValue(CommonUsages.grip, out grip) &&
                !device.TryGetFeatureValue(CommonUsages.trigger, out grip))
                grip = 0f;

            grip = float.IsNaN(grip) || float.IsInfinity(grip) ? 0f : Mathf.Clamp01(grip);
            return IsFinite(worldPose.position) && IsFinite(worldPose.rotation);
        }

        Pose ToWorldPose(Pose trackingPose)
        {
            return new Pose(
                trackingSpace.TransformPoint(trackingPose.position),
                (trackingSpace.rotation * trackingPose.rotation).normalized);
        }

        /// <summary>
        /// Applies a world-space tracked palm frame by rotating the body's wrist bone
        /// around its own pivot. The Elena hand root stays at its calibrated wrist
        /// offset and keeps its baked local matrix.
        /// </summary>
        public bool ApplyTrackedPalmOrientation(SeatedHandSide side, Quaternion trackingPalmRotation)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            SideState state = side == SeatedHandSide.Left ? _left : _right;
            if (!state.WristBone || !TryGetTrackedWristRotation(
                    state, trackingPalmRotation, out Quaternion desiredWristRotation))
                return false;

            if (_upperLimbController)
            {
                if (!_upperLimbController.IsReady || !state.HasWristTarget)
                    return false;
                UpperLimbInputProvenance provenance;
                string inputSourceId;
                switch (state.Source)
                {
                    case InputSource.OpticalHandTracking:
                        provenance = UpperLimbInputProvenance.SensorMeasured;
                        inputSourceId = OpticalWristSourceId;
                        break;
                    case InputSource.Controller:
                        provenance = UpperLimbInputProvenance.DeviceEstimate;
                        inputSourceId = ControllerWristSourceId;
                        break;
                    case InputSource.NaturalRest:
                        provenance = UpperLimbInputProvenance.KinematicInference;
                        inputSourceId = NaturalRestWristSourceId;
                        break;
                    default:
                        provenance = UpperLimbInputProvenance.DeviceEstimate;
                        inputSourceId = PalmOrientationSourceId;
                        break;
                }
                if (!CanAcceptTrackedWristInput(side, provenance))
                    return false;
                return _upperLimbController.TrySetWristTargetWorld(
                    side, state.LastWristTargetWorld, desiredWristRotation,
                    provenance, inputSourceId, out _);
            }

            state.WristBone.rotation = desiredWristRotation.normalized;
            return true;
        }

        bool TryGetTrackedWristRotation(
            SideState state, Quaternion trackingPalmRotation, out Quaternion desiredWristRotation)
        {
            desiredWristRotation = Quaternion.identity;
            if (state == null || !state.HasPalmFrame || !IsFinite(trackingPalmRotation))
                return false;

            Vector3 offset = state.Side == SeatedHandSide.Left
                ? leftRotationOffsetEuler
                : rightRotationOffsetEuler;
            Quaternion desiredPalmFrame = trackingPalmRotation.normalized * Quaternion.Euler(offset);
            desiredWristRotation = desiredPalmFrame * Quaternion.Inverse(state.PalmFrameInWrist);
            if (!IsFinite(desiredWristRotation))
                return false;
            desiredWristRotation = desiredWristRotation.normalized;
            return IsFinite(desiredWristRotation);
        }

        static bool TryCapturePalmFrameInWrist(HandRigDriver driver, Transform wristBone,
                                               out Quaternion palmFrameInWrist)
        {
            palmFrameInWrist = Quaternion.identity;
            Transform modelWrist = FindLandmark(driver.transform, "hand.R_02");
            Transform middleBase = FindLandmark(driver.transform, "middle_01.R_025");
            Transform indexBase = FindLandmark(driver.transform, "index_01.R_017");
            if (!modelWrist || !middleBase || !indexBase)
                return false;

            if (!TryBuildPalmFrame(modelWrist.position, middleBase.position,
                                   indexBase.position, out Quaternion modelPalmFrame) ||
                !IsFinite(wristBone.rotation))
                return false;

            palmFrameInWrist =
                (Quaternion.Inverse(wristBone.rotation.normalized) * modelPalmFrame).normalized;
            return IsFinite(palmFrameInWrist);
        }

        static bool TryBuildPalmFrame(Vector3 wrist, Vector3 middleBase, Vector3 indexBase,
                                      out Quaternion palmFrame)
        {
            palmFrame = Quaternion.identity;
            Vector3 forward = middleBase - wrist;
            Vector3 indexAxis = indexBase - wrist;
            Vector3 normal = Vector3.Cross(forward, indexAxis);
            // Build in world space. InverseTransformPoint would also invert the
            // imported wrist scale (centimetre bones plus non-uniform normalization),
            // making this anatomical orientation frame ill-conditioned.
            if (!IsFinite(forward) || !IsFinite(indexAxis) || !IsFinite(normal) ||
                forward.sqrMagnitude < 1e-12f || normal.sqrMagnitude < 1e-12f)
                return false;

            palmFrame = Quaternion.LookRotation(forward, normal);
            return IsFinite(palmFrame);
        }

        static Transform FindLandmark(Transform root, string semanticName)
        {
            if (!root)
                return null;
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(candidate.name, semanticName))
                    return candidate;
            return null;
        }

        void BlendGripControls(SideState state, float grip)
        {
            for (int i = 0; i < state.Controls.Length; i++)
                state.Controls[i] = Mathf.Lerp(state.OpenControls[i], state.FistControls[i], grip);
        }

        void UpdateControls(SideState state, float[] target)
        {
            if (_upperLimbController)
            {
                if (_upperLimbController.IsReady)
                    _upperLimbController.TrySetHandControls(state.Side, target);
                return;
            }
            if (state.Driver)
                state.Driver.UpdateControls(target, controlSmoothingSeconds, Time.deltaTime);
        }

        Vector3 NaturalWristWorldPosition(SeatedHandSide side)
        {
            Vector3 target = FullBodyPoseController.GetBodySpaceWristTarget(
                poseController.CurrentPoseName, side);
            Vector3 pelvis = poseController.bodySpace
                ? poseController.bodySpace.position
                : poseController.transform.position;
            return pelvis + poseController.transform.rotation * target;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) &&
            IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y +
            value.z * value.z + value.w * value.w > 1e-10f;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        // -- XR-vs-skeleton diagnostics -------------------------------------------

        /// <summary>
        /// One telemetry sample for a side: what the XR raw joints measured versus
        /// what the skeleton actually renders. Filled by
        /// <see cref="TryGetDiagnosticsSample"/>; formatted by <see cref="HandDiagnosticLog"/>.
        /// </summary>
        public struct HandDiagnosticsSample
        {
            public InputSource Source;
            public int ValidJointCount;
            public float ThumbCurl, IndexCurl, MiddleCurl, RingCurl, LittleCurl;
            public bool HasWristTarget;
            public Vector3 WristTarget;
            public bool HasWristBone;
            public Vector3 WristBonePosition;
            public bool HasPalmSample;
            public Quaternion TrackedPalm;
            public float PalmAngleErrorDeg;
            public float[] RenderedControls;   // live driver array; read-only use
        }

        /// <summary>
        /// Fills <paramref name="sample"/> from the latest measured side state
        /// without allocating (curls re-run the retargeter math at log rate only).
        /// Returns false when nothing was ever measured on this side.
        /// </summary>
        public bool TryGetDiagnosticsSample(SeatedHandSide side, ref HandDiagnosticsSample sample)
        {
            SideState state = side == SeatedHandSide.Left ? _left : _right;
            if (state.Source == InputSource.None && !state.HasWristTarget)
                return false;

            sample.Source = state.Source;

            sample.ValidJointCount = 0;
            for (int i = 0; i < state.JointValidity.Length; i++)
                if (state.JointValidity[i]) sample.ValidJointCount++;

            sample.ThumbCurl = HandJointRetargeter.FingerCurl(state.JointPoses, state.JointValidity, 0, 90f, float.NaN);
            sample.IndexCurl = HandJointRetargeter.FingerCurl(state.JointPoses, state.JointValidity, 1, 90f, float.NaN);
            sample.MiddleCurl = HandJointRetargeter.FingerCurl(state.JointPoses, state.JointValidity, 2, 90f, float.NaN);
            sample.RingCurl = HandJointRetargeter.FingerCurl(state.JointPoses, state.JointValidity, 3, 90f, float.NaN);
            sample.LittleCurl = HandJointRetargeter.FingerCurl(state.JointPoses, state.JointValidity, 4, 90f, float.NaN);

            sample.HasWristTarget = state.HasWristTarget;
            sample.WristTarget = state.LastWristTargetWorld;

            sample.HasWristBone = state.WristBone;
            sample.WristBonePosition = state.WristBone ? state.WristBone.position : Vector3.zero;

            sample.HasPalmSample = state.HasPalmSample;
            sample.TrackedPalm = state.LastTrackedPalm;
            sample.PalmAngleErrorDeg = float.NaN;
            if (state.HasPalmSample && state.WristBone && state.HasPalmFrame)
            {
                Quaternion skeletonPalm = state.WristBone.rotation * state.PalmFrameInWrist;
                float angle = Quaternion.Angle(skeletonPalm, state.LastTrackedPalm);
                if (IsFinite(angle)) sample.PalmAngleErrorDeg = angle;
            }

            sample.RenderedControls = state.Driver ? state.Driver.LastControls : null;
            return true;
        }

        double _lastDiagEmit = double.NegativeInfinity;

        void EmitDiagnosticsIfDue()
        {
            if (!diagnosticsEnabled) return;
            double now = Time.unscaledTimeAsDouble;
            if (!HandDiagnosticLog.Due(now, _lastDiagEmit, 1.0)) return;

            var left = new HandDiagnosticsSample();
            var right = new HandDiagnosticsSample();
            bool hasLeft = TryGetDiagnosticsSample(SeatedHandSide.Left, ref left);
            bool hasRight = TryGetDiagnosticsSample(SeatedHandSide.Right, ref right);
            // Stay quiet until real hand data exists; the per-side source transitions
            // are already logged by SetSource, so an idle headset must not spam.
            if (!hasLeft && !hasRight) return;
            if (left.Source == InputSource.None && right.Source == InputSource.None) return;

            _lastDiagEmit = now;
            if (hasLeft) Debug.Log("[HandDiag] " + HandDiagnosticLog.Line('L', ref left));
            if (hasRight) Debug.Log("[HandDiag] " + HandDiagnosticLog.Line('R', ref right));
        }

        void ResetIfSourceChanged(SideState state, InputSource source)
        {
            if (state.Source != source && poseController)
                poseController.ResetTrackedElbowContinuity(state.Side);
        }

        void SetSource(SideState state, InputSource source)
        {
            if (state.Source == source)
                return;
            state.Source = source;
            Debug.Log($"[StreetTrackedHands] {state.Side}: {source}");
        }

        void WarnMissingDriver(SideState state)
        {
            if (state.WarnedMissingDriver)
                return;
            state.WarnedMissingDriver = true;
            Debug.LogWarning($"[StreetTrackedHands] {state.Side} HandRigDriver was not found; wrist tracking can run, but the Elena fingers cannot be driven.");
        }
    }
}

