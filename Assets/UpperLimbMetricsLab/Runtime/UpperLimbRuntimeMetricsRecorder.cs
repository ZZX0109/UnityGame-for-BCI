using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using StreetCrossing.Integration;
using UnityEngine;

namespace Neuralife.UpperLimbMetricsLab
{
    /// <summary>
    /// Read-only observer for the existing Game03 body and R20 upper-limb controller.
    /// It adds no bone writer, Host, Router, or input state machine.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10000)]
    public sealed class UpperLimbRuntimeMetricsRecorder : MonoBehaviour
    {
        const string CandidateBaseCommit = "7e5dbfd35a53f3d6d1bf0df049683b2277a73c00";
        const string RigSceneBaselineCommit = "cad0f9cd250cfe100d21d4b0f95f52bbe89889c6";

        [SerializeField, Min(100)] int maximumSamples = 50000;

        [Serializable]
        public sealed class MotionSample
        {
            public string side;
            public long epoch;
            public long revision;
            public double timestampS;
            public string provenance;
            public string sourceId;
            public string inputFrameStatus;
            public bool seatedPosture;
            public string bodyPoseName;
            public int postureSegmentIndex;
            public bool postureBoundarySample;
            public Vector3 publishedShoulderWorldM;
            public Vector3 publishedElbowWorldM;
            public Vector3 publishedWristWorldM;
            public Vector3 actualShoulderWorldM;
            public Vector3 actualElbowWorldM;
            public Vector3 actualWristWorldM;
            public Quaternion actualShoulderWorldRotation;
            public Quaternion actualElbowWorldRotation;
            public Quaternion actualWristWorldRotation;
            public Vector3 actualShoulderBodySpaceM;
            public Vector3 actualElbowBodySpaceM;
            public Vector3 actualWristBodySpaceM;
            public Vector3 bodySpaceWorldPositionM;
            public Quaternion bodySpaceWorldRotation;
            public UpperLimbJointAngles jointAnglesDeg;
            public UpperLimbJointAngles jointVelocityDegS;
            public UpperLimbJointAngles jointAccelerationDegS2;
            public float maximumAbsJointSpeedDegS;
            public float maximumAbsJointAccelerationDegS2;
            public float postPublishShoulderDisplacementM;
            public float postPublishElbowDisplacementM;
            public float postPublishWristDisplacementM;
            public Vector3 expectedShoulderWorldM;
            public Vector3 expectedElbowWorldM;
            public Vector3 expectedWristWorldM;
            public Vector3 actualOverlayWristWorldM;
            public Vector3 actualHandRootWorldM;
            public float shoulderPositionResidualM;
            public float elbowPositionResidualM;
            public float wristPositionResidualM;
            public float overlayWristPositionResidualM;
            public float overlayWristRotationResidualDeg;
            public float upperArmRotationResidualDeg;
            public float forearmRotationResidualDeg;
            public float wristRotationResidualDeg;
            public float calibratedUpperArmLengthM;
            public float actualUpperArmLengthM;
            public float upperArmLengthDriftM;
            public float calibratedForearmLengthM;
            public float actualForearmLengthM;
            public float forearmLengthDriftM;
            public string handRootName;
            public Vector3 wristPalmBindRelativePositionM;
            public Quaternion wristPalmBindRelativeRotation;
            public Vector3 wristPalmRelativePositionM;
            public Quaternion wristPalmRelativeRotation;
            public Vector3 wristPalmRelativePositionDriftM;
            public float wristPalmRelativeRotationDriftDeg;
            public float elbowPoleRadiusM;
            public Vector3 elbowPoleDirectionWorld;
            public Vector3 elbowPoleDirectionBody;
            public bool hasElbowPoleDirection;
            public bool elbowPoleSingular;
            public bool hasElbowPoleContinuity;
            public float elbowPoleContinuityDot;
            public bool hasWristDynamics;
            public float wristSpeedMPerS;
            public float wristAccelerationMPerS2;
        }

        [Serializable]
        public sealed class SideSummary
        {
            public int sampleCount;
            public float rmsShoulderPositionResidualM;
            public float maxShoulderPositionResidualM;
            public float rmsElbowPositionResidualM;
            public float maxElbowPositionResidualM;
            public float rmsWristPositionResidualM;
            public float maxWristPositionResidualM;
            public float maxOverlayWristPositionResidualM;
            public float maxOverlayWristRotationResidualDeg;
            public float maxUpperArmRotationResidualDeg;
            public float maxForearmRotationResidualDeg;
            public float maxWristRotationResidualDeg;
            public float maxAbsUpperArmLengthDriftM;
            public float maxAbsForearmLengthDriftM;
            public float maxWristPalmRelativePositionDriftM;
            public float maxWristPalmRelativeRotationDriftDeg;
            public float maxWristSpeedMPerS;
            public float maxWristAccelerationMPerS2;
            public int elbowPoleSampleCount;
            public int elbowPoleSingularSampleCount;
            public int elbowPoleContinuityPairCount;
            public int elbowPoleDirectionFlipCount;
            public float minimumElbowPoleRadiusM;
            public float minimumElbowPoleContinuityDot = 1f;
            public bool hasElbowPoleContinuity;
        }

        [Serializable]
        public sealed class SessionDocument
        {
            public int schemaVersion = 6;
            public string baselineCommit = CandidateBaseCommit;
            public string rigSceneBaselineCommit = RigSceneBaselineCommit;
            public string collectorVersion = "R83 posture and bilateral continuity verification";
            public string scenePath = "Assets/UpperLimbMetricsLab/Scenes/UpperLimbMetricsLab.unity";
            public string environment = "Unity software simulation using the saved Game03 body and existing Game04 hand route; not human motion or clinical evidence.";
            public string startedUtc;
            public string stoppedUtc;
            public string timebase = "UpperLimbMotionFrame.timestampS (controller simulation time, seconds).";
            public string thresholdPolicy = "World-space dynamics and applied joint rates are reported; configured joint limits are captured. No clinical interpretation.";
            public float configuredMaximumJointSpeedDegPerSecond;
            public float configuredMaximumJointAccelerationDegPerSecondSquared;
            public int invalidFrameCount;
            public int droppedFrameCount;
            public int postureSegmentCount;
            public int postureTransitionCount;
            public int postureBoundaryFrameCount;
            public SideSummary left = new SideSummary();
            public SideSummary right = new SideSummary();
            public SideSummary leftSeated = new SideSummary();
            public SideSummary leftStanding = new SideSummary();
            public SideSummary rightSeated = new SideSummary();
            public SideSummary rightStanding = new SideSummary();
            public List<MotionSample> samples = new List<MotionSample>();
        }

        sealed class SideRig
        {
            public Transform shoulder;
            public Transform elbow;
            public Transform wrist;
            public Transform overlayWrist;
            public Transform handRoot;
            public Vector3 bindWristPalmOffsetM;
            public Quaternion bindWristPalmRotation = Quaternion.identity;
            public bool hasPreviousTime;
            public double previousTimeS;
            public Vector3 previousWristPosition;
            public bool hasPreviousVelocity;
            public Vector3 previousVelocity;
            public bool hasPreviousElbowPoleDirection;
            public Vector3 previousElbowPoleDirectionBody;
            public int previousElbowPolePostureSegmentIndex = -1;
            public int previousPostureSegmentIndex = -1;
        }

        readonly List<MotionSample> _samples = new List<MotionSample>();
        readonly List<UpperLimbMotionFrame> _pendingFrames = new List<UpperLimbMotionFrame>();
        readonly SideRig _left = new SideRig();
        readonly SideRig _right = new SideRig();
        StreetCrossingFullBodyBinding _binding;
        BilateralUpperLimbController _controller;
        FullBodyPoseController _body;
        bool _bound;
        bool _recording;
        int _invalidFrameCount;
        int _droppedFrameCount;
        string _startedUtc;
        string _stoppedUtc;
        string _lastError = string.Empty;
        string _exportStatus = string.Empty;
        bool _hasPreviousPostureState;
        bool _previousSeatedPosture;
        string _previousBodyPoseName = string.Empty;
        int _postureSegmentIndex;

        public bool IsReady => _bound && _controller && _controller.IsReady;
        public bool IsRecording => _recording;
        public int SampleCount => _samples.Count;
        public int InvalidFrameCount => _invalidFrameCount;
        public int DroppedFrameCount => _droppedFrameCount;
        public string LastError => _lastError;
        public bool HasLeftHandRig => _left.handRoot;
        public bool HasRightHandRig => _right.handRoot;

        IEnumerator Start()
        {
            for (int frame = 0; frame < 300; frame++)
            {
                _binding = FindObjectOfType<StreetCrossingFullBodyBinding>();
                if (_binding && _binding.IsWired && _binding.IsUpperLimbRuntimeReady)
                {
                    Bind(_binding);
                    yield break;
                }
                yield return null;
            }

            if (!_bound)
            {
                _lastError = "The existing Game03 body and upper-limb runtime did not become ready.";
                Debug.LogError("[UpperLimbMetrics] " + _lastError, this);
            }
        }

        public bool Bind(StreetCrossingFullBodyBinding binding)
        {
            if (!binding || !binding.IsWired || !binding.IsUpperLimbRuntimeReady || !binding.UpperLimbController)
                return Fail("Binding rejected: the existing Game03 body and upper-limb route are not ready.");

            BilateralUpperLimbController controller = binding.UpperLimbController;
            FullBodyPoseController body = controller.bodyController;
            ControllerHandPair hands = binding.UpperLimbHandsInstance
                ? binding.UpperLimbHandsInstance.GetComponentInChildren<ControllerHandPair>(true) : null;
            if (!body || !hands || !TryBindSide(body.leftUpperArm, body.leftElbow, body.leftWrist,
                    hands.leftWrist ? hands.leftWrist.transform : null, hands.leftHand, _left) ||
                !TryBindSide(body.rightUpperArm, body.rightElbow, body.rightWrist,
                    hands.rightWrist ? hands.rightWrist.transform : null, hands.rightHand, _right))
                return Fail("Binding rejected: both real hand rigs and the shoulder-elbow-wrist chains are required.");

            if (_controller) _controller.MotionFrameProduced -= OnMotionFrameProduced;
            _binding = binding;
            _controller = controller;
            _body = body;
            _controller.MotionFrameProduced += OnMotionFrameProduced;
            _bound = true;
            _lastError = string.Empty;
            return true;
        }

        static bool TryBindSide(Transform shoulder, Transform elbow, Transform wrist,
            Transform overlayWrist, HandRigDriver hand, SideRig rig)
        {
            if (!shoulder || !elbow || !wrist || !overlayWrist || !hand ||
                !elbow.IsChildOf(shoulder) || !wrist.IsChildOf(elbow))
                return false;
            rig.shoulder = shoulder;
            rig.elbow = elbow;
            rig.wrist = wrist;
            rig.overlayWrist = overlayWrist;
            rig.handRoot = hand.transform;
            rig.bindWristPalmOffsetM = Quaternion.Inverse(overlayWrist.rotation) *
                                       (hand.transform.position - overlayWrist.position);
            rig.bindWristPalmRotation = Quaternion.Inverse(overlayWrist.rotation) * hand.transform.rotation;
            rig.hasPreviousTime = false;
            rig.hasPreviousVelocity = false;
            rig.hasPreviousElbowPoleDirection = false;
            rig.previousElbowPolePostureSegmentIndex = -1;
            rig.previousPostureSegmentIndex = -1;
            return UpperLimbMetricMath.IsFinite(rig.bindWristPalmOffsetM) &&
                   UpperLimbMetricMath.IsFinite(rig.bindWristPalmRotation);
        }

        public bool StartRecording()
        {
            if (!IsReady) return Fail("Recording rejected: the saved body binding is not ready.");
            if (_recording) return Fail("Recording rejected: a metrics session is already active.");
            _samples.Clear();
            _pendingFrames.Clear();
            ResetMeasurementHistory(_left);
            ResetMeasurementHistory(_right);
            _invalidFrameCount = 0;
            _droppedFrameCount = 0;
            _hasPreviousPostureState = false;
            _previousSeatedPosture = false;
            _previousBodyPoseName = string.Empty;
            _postureSegmentIndex = 0;
            _startedUtc = DateTime.UtcNow.ToString("o");
            _stoppedUtc = string.Empty;
            _recording = true;
            _controller.MotionFrameProduced -= OnMotionFrameProduced;
            _controller.MotionFrameProduced += OnMotionFrameProduced;
            _lastError = string.Empty;
            return true;
        }

        public void StopRecording()
        {
            if (!_recording) return;
            _recording = false;
            if (_controller) _controller.MotionFrameProduced -= OnMotionFrameProduced;
            _stoppedUtc = DateTime.UtcNow.ToString("o");
        }

        public SessionDocument BuildDocument()
        {
            StopRecording();
            SessionDocument document = new SessionDocument
            {
                startedUtc = _startedUtc,
                stoppedUtc = _stoppedUtc,
                invalidFrameCount = _invalidFrameCount,
                droppedFrameCount = _droppedFrameCount,
                postureSegmentCount = CountObservedPostureSegments(),
                postureTransitionCount = Mathf.Max(0, CountObservedPostureSegments() - 1),
                postureBoundaryFrameCount = CountPostureBoundaryFrames(),
                configuredMaximumJointSpeedDegPerSecond = _controller
                    ? Mathf.Max(0f, _controller.maximumJointSpeedDegPerSecond) : 0f,
                configuredMaximumJointAccelerationDegPerSecondSquared = _controller
                    ? Mathf.Max(0f, _controller.maximumJointAccelerationDegPerSecondSquared) : 0f,
                left = BuildSummary("Left"),
                right = BuildSummary("Right"),
                leftSeated = BuildSummary("Left", true),
                leftStanding = BuildSummary("Left", false),
                rightSeated = BuildSummary("Right", true),
                rightStanding = BuildSummary("Right", false),
                samples = new List<MotionSample>(_samples)
            };
            return document;
        }

        int CountObservedPostureSegments()
        {
            HashSet<int> observedSegments = new HashSet<int>();
            for (int i = 0; i < _samples.Count; i++)
                observedSegments.Add(_samples[i].postureSegmentIndex);
            return observedSegments.Count;
        }

        int CountPostureBoundaryFrames()
        {
            int boundaryFrameCount = 0;
            for (int i = 0; i < _samples.Count; i++)
                if (_samples[i].postureBoundarySample) boundaryFrameCount++;
            return boundaryFrameCount;
        }

        public bool WriteJson(string path, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "A non-empty output path is required.";
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(path);
                string directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(fullPath, JsonUtility.ToJson(BuildDocument(), true));
                return true;
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
        }

        void OnMotionFrameProduced(UpperLimbMotionFrame frame)
        {
            if (!_recording) return;
            _pendingFrames.Add(frame);
        }

        void LateUpdate()
        {
            // Sample after normal Update/LateUpdate writers so the overlay hand pose
            // and the body bones belong to the same rendered frame as far as possible.
            for (int i = 0; i < _pendingFrames.Count; i++)
                CaptureMotionFrame(_pendingFrames[i]);
            _pendingFrames.Clear();
        }

        void CaptureMotionFrame(UpperLimbMotionFrame frame)
        {
            if (!_recording) return;
            if (_samples.Count >= Mathf.Max(100, maximumSamples))
            {
                _droppedFrameCount++;
                return;
            }

            SideRig rig = frame.side == SeatedHandSide.Left ? _left :
                frame.side == SeatedHandSide.Right ? _right : null;
            if (rig == null || !frame.isValid || !frame.hasPose || !frame.hasKinematicReferencePose ||
                double.IsNaN(frame.timestampS) || double.IsInfinity(frame.timestampS) ||
                (rig.hasPreviousTime && frame.timestampS < rig.previousTimeS))
            {
                if (rig != null) rig.hasPreviousElbowPoleDirection = false;
                _invalidFrameCount++;
                return;
            }

            Transform bodySpace = _body.bodySpace ? _body.bodySpace : _body.transform;
            bool seatedPosture = _body.Seated;
            string bodyPoseName = string.IsNullOrWhiteSpace(_body.CurrentPoseName)
                ? "Unspecified" : _body.CurrentPoseName;
            if (!_hasPreviousPostureState)
            {
                _postureSegmentIndex = 0;
                _hasPreviousPostureState = true;
            }
            else if (_previousSeatedPosture != seatedPosture || _previousBodyPoseName != bodyPoseName)
            {
                _postureSegmentIndex++;
            }
            _previousSeatedPosture = seatedPosture;
            _previousBodyPoseName = bodyPoseName;
            bool postureBoundarySample = rig.previousPostureSegmentIndex >= 0 &&
                                         rig.previousPostureSegmentIndex != _postureSegmentIndex;

            MotionSample sample = new MotionSample
            {
                side = frame.side.ToString(),
                epoch = frame.epoch,
                revision = frame.revision,
                timestampS = frame.timestampS,
                provenance = frame.provenance.ToString(),
                sourceId = frame.sourceId,
                inputFrameStatus = frame.inputFrameStatus.ToString(),
                seatedPosture = seatedPosture,
                bodyPoseName = bodyPoseName,
                postureSegmentIndex = _postureSegmentIndex,
                postureBoundarySample = postureBoundarySample,
                publishedShoulderWorldM = frame.shoulderPositionWorldM,
                publishedElbowWorldM = frame.elbowPositionWorldM,
                publishedWristWorldM = frame.wristPositionWorldM,
                actualShoulderWorldM = rig.shoulder.position,
                actualElbowWorldM = rig.elbow.position,
                actualWristWorldM = rig.wrist.position,
                actualShoulderWorldRotation = rig.shoulder.rotation,
                actualElbowWorldRotation = rig.elbow.rotation,
                actualWristWorldRotation = rig.wrist.rotation,
                actualShoulderBodySpaceM = bodySpace.InverseTransformPoint(rig.shoulder.position),
                actualElbowBodySpaceM = bodySpace.InverseTransformPoint(rig.elbow.position),
                actualWristBodySpaceM = bodySpace.InverseTransformPoint(rig.wrist.position),
                bodySpaceWorldPositionM = bodySpace.position,
                bodySpaceWorldRotation = bodySpace.rotation,
                jointAnglesDeg = frame.jointAngles,
                jointVelocityDegS = frame.jointVelocityDegS,
                jointAccelerationDegS2 = frame.jointAccelerationDegS2,
                maximumAbsJointSpeedDegS = MaximumAbsoluteJointValue(frame.jointVelocityDegS),
                maximumAbsJointAccelerationDegS2 = MaximumAbsoluteJointValue(frame.jointAccelerationDegS2),
                postPublishShoulderDisplacementM = Vector3.Distance(
                    frame.shoulderPositionWorldM, rig.shoulder.position),
                postPublishElbowDisplacementM = Vector3.Distance(
                    frame.elbowPositionWorldM, rig.elbow.position),
                postPublishWristDisplacementM = Vector3.Distance(
                    frame.wristPositionWorldM, rig.wrist.position),
                expectedShoulderWorldM = UpperLimbCoordinateFrames.BodyToWorldPosition(
                    bodySpace, frame.kinematicShoulderPositionBodyM),
                expectedElbowWorldM = UpperLimbCoordinateFrames.BodyToWorldPosition(
                    bodySpace, frame.kinematicElbowPositionBodyM),
                expectedWristWorldM = UpperLimbCoordinateFrames.BodyToWorldPosition(
                    bodySpace, frame.kinematicWristPositionBodyM),
                actualOverlayWristWorldM = rig.overlayWrist.position,
                actualHandRootWorldM = rig.handRoot.position,
                handRootName = rig.handRoot.name,
                calibratedUpperArmLengthM = frame.calibratedUpperArmLengthM,
                calibratedForearmLengthM = frame.calibratedForearmLengthM
            };

            if (!UpperLimbMetricMath.IsFinite(sample.actualShoulderWorldRotation) ||
                !UpperLimbMetricMath.IsFinite(sample.actualElbowWorldRotation) ||
                !UpperLimbMetricMath.IsFinite(sample.actualWristWorldRotation) ||
                !UpperLimbMetricMath.IsFinite(sample.actualShoulderBodySpaceM) ||
                !UpperLimbMetricMath.IsFinite(sample.actualElbowBodySpaceM) ||
                !UpperLimbMetricMath.IsFinite(sample.actualWristBodySpaceM) ||
                !UpperLimbMetricMath.IsFinite(sample.bodySpaceWorldPositionM) ||
                !UpperLimbMetricMath.IsFinite(sample.bodySpaceWorldRotation) ||
                !frame.jointAngles.IsFinite || !frame.jointVelocityDegS.IsFinite ||
                !frame.jointAccelerationDegS2.IsFinite ||
                !UpperLimbMetricMath.TryMeasurePositionResidual(sample.actualShoulderWorldM,
                    sample.expectedShoulderWorldM, out sample.shoulderPositionResidualM) ||
                !UpperLimbMetricMath.TryMeasurePositionResidual(sample.actualElbowWorldM,
                    sample.expectedElbowWorldM, out sample.elbowPositionResidualM) ||
                !UpperLimbMetricMath.TryMeasurePositionResidual(sample.actualWristWorldM,
                    sample.expectedWristWorldM, out sample.wristPositionResidualM) ||
                !UpperLimbMetricMath.TryMeasurePositionResidual(sample.actualOverlayWristWorldM,
                    sample.expectedWristWorldM, out sample.overlayWristPositionResidualM) ||
                !UpperLimbMetricMath.TryMeasureRotationResidual(rig.shoulder.rotation,
                    UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, frame.kinematicUpperArmRotationBody),
                    out sample.upperArmRotationResidualDeg) ||
                !UpperLimbMetricMath.TryMeasureRotationResidual(rig.elbow.rotation,
                    UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, frame.kinematicForearmRotationBody),
                    out sample.forearmRotationResidualDeg) ||
                !UpperLimbMetricMath.TryMeasureRotationResidual(rig.wrist.rotation,
                    UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, frame.kinematicWristRotationBody),
                    out sample.wristRotationResidualDeg) ||
                !UpperLimbMetricMath.TryMeasureRotationResidual(rig.overlayWrist.rotation,
                    UpperLimbCoordinateFrames.BodyToWorldRotation(bodySpace, frame.kinematicWristRotationBody),
                    out sample.overlayWristRotationResidualDeg) ||
                !UpperLimbMetricMath.TryMeasureSegmentLengthDrift(rig.shoulder.position, rig.elbow.position,
                    sample.calibratedUpperArmLengthM, out sample.actualUpperArmLengthM,
                    out sample.upperArmLengthDriftM) ||
                !UpperLimbMetricMath.TryMeasureSegmentLengthDrift(rig.elbow.position, rig.wrist.position,
                    sample.calibratedForearmLengthM, out sample.actualForearmLengthM,
                    out sample.forearmLengthDriftM) ||
                !UpperLimbMetricMath.TryMeasureElbowPole(rig.shoulder.position, rig.elbow.position,
                    rig.wrist.position, out sample.elbowPoleRadiusM,
                    out sample.elbowPoleDirectionWorld, out sample.elbowPoleSingular))
            {
                rig.hasPreviousElbowPoleDirection = false;
                _invalidFrameCount++;
                return;
            }
            sample.hasElbowPoleDirection = !sample.elbowPoleSingular;
            if (sample.hasElbowPoleDirection)
            {
                sample.elbowPoleDirectionBody = Quaternion.Inverse(bodySpace.rotation) *
                                                sample.elbowPoleDirectionWorld;
                if (!UpperLimbMetricMath.IsFinite(sample.elbowPoleDirectionBody))
                {
                    rig.hasPreviousElbowPoleDirection = false;
                    _invalidFrameCount++;
                    return;
                }
                if (rig.hasPreviousElbowPoleDirection)
                {
                    if (rig.previousElbowPolePostureSegmentIndex != sample.postureSegmentIndex)
                        rig.hasPreviousElbowPoleDirection = false;
                }
                if (rig.hasPreviousElbowPoleDirection)
                {
                    sample.elbowPoleContinuityDot = Mathf.Clamp(
                        Vector3.Dot(rig.previousElbowPoleDirectionBody, sample.elbowPoleDirectionBody), -1f, 1f);
                    sample.hasElbowPoleContinuity = UpperLimbMetricMath.IsFinite(sample.elbowPoleContinuityDot);
                }
                rig.previousElbowPoleDirectionBody = sample.elbowPoleDirectionBody;
                rig.previousElbowPolePostureSegmentIndex = sample.postureSegmentIndex;
                rig.hasPreviousElbowPoleDirection = true;
            }
            else
            {
                // A near-collinear elbow has no stable pole direction. Break the
                // pair so its next valid sample cannot create a false flip.
                rig.hasPreviousElbowPoleDirection = false;
            }

            Vector3 currentRelativePosition = Quaternion.Inverse(rig.overlayWrist.rotation) *
                                              (rig.handRoot.position - rig.overlayWrist.position);
            Quaternion currentRelativeRotation = Quaternion.Inverse(rig.overlayWrist.rotation) * rig.handRoot.rotation;
            if (!UpperLimbMetricMath.IsFinite(currentRelativePosition) ||
                !UpperLimbMetricMath.IsFinite(currentRelativeRotation))
            {
                _invalidFrameCount++;
                return;
            }
            sample.wristPalmBindRelativePositionM = rig.bindWristPalmOffsetM;
            sample.wristPalmBindRelativeRotation = rig.bindWristPalmRotation;
            sample.wristPalmRelativePositionM = currentRelativePosition;
            sample.wristPalmRelativeRotation = currentRelativeRotation;
            sample.wristPalmRelativePositionDriftM = currentRelativePosition - rig.bindWristPalmOffsetM;
            sample.wristPalmRelativeRotationDriftDeg = Quaternion.Angle(
                currentRelativeRotation, rig.bindWristPalmRotation);
            if (!UpperLimbMetricMath.IsFinite(sample.wristPalmRelativePositionDriftM) ||
                !UpperLimbMetricMath.IsFinite(sample.wristPalmRelativeRotationDriftDeg))
            {
                _invalidFrameCount++;
                return;
            }

            if (rig.hasPreviousTime)
            {
                double deltaTime = frame.timestampS - rig.previousTimeS;
                if (deltaTime > 0.000001d && deltaTime <= float.MaxValue)
                {
                    Vector3 velocity = (rig.wrist.position - rig.previousWristPosition) / (float)deltaTime;
                    if (!UpperLimbMetricMath.IsFinite(velocity))
                    {
                        _invalidFrameCount++;
                        return;
                    }
                    sample.hasWristDynamics = true;
                    sample.wristSpeedMPerS = velocity.magnitude;
                    if (rig.hasPreviousVelocity)
                    {
                        Vector3 acceleration = (velocity - rig.previousVelocity) / (float)deltaTime;
                        if (!UpperLimbMetricMath.IsFinite(acceleration))
                        {
                            _invalidFrameCount++;
                            return;
                        }
                        sample.wristAccelerationMPerS2 = acceleration.magnitude;
                    }
                    rig.previousVelocity = velocity;
                    rig.hasPreviousVelocity = true;
                }
            }

            rig.previousWristPosition = rig.wrist.position;
            rig.previousTimeS = frame.timestampS;
            rig.hasPreviousTime = true;
            _samples.Add(sample);
            rig.previousPostureSegmentIndex = sample.postureSegmentIndex;
        }

        void OnGUI()
        {
            if (!IsReady) return;
            GUILayout.BeginArea(new Rect(Mathf.Max(16f, Screen.width - 336f), 16f, 320f, 148f),
                "RUNTIME POSE METRICS", GUI.skin.window);
            GUILayout.Label("Observed frames: " + _samples.Count + " | invalid: " + _invalidFrameCount);
            GUILayout.Label(_recording ? "Recording controller frames" : "Session idle");
            GUILayout.BeginHorizontal();
            if (!_recording && GUILayout.Button("Start metrics")) StartRecording();
            if (_recording && GUILayout.Button("Stop metrics")) StopRecording();
            if (!_recording && _samples.Count > 0 && GUILayout.Button("Export JSON"))
            {
                if (WriteJson(DefaultOutputPath(), out string error))
                    _exportStatus = "Saved " + DefaultOutputPath();
                else
                    _exportStatus = "Export failed: " + error;
            }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_exportStatus)) GUILayout.Label(_exportStatus);
            GUILayout.EndArea();
        }

        static string DefaultOutputPath()
        {
#if UNITY_EDITOR
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "R83", "runtime-metrics.json"));
#else
            return Path.Combine(Application.persistentDataPath, "R83", "runtime-metrics.json");
#endif
        }

        static float MaximumAbsoluteJointValue(UpperLimbJointAngles joints)
        {
            float maximum = 0f;
            for (int dof = 0; dof < 10; dof++)
                maximum = Mathf.Max(maximum, Mathf.Abs(joints.Get(dof)));
            return maximum;
        }

        SideSummary BuildSummary(string side)
        {
            return BuildSummary(side, null);
        }

        SideSummary BuildSummary(string side, bool? seatedPosture)
        {
            SideSummary summary = new SideSummary();
            double shoulderSquares = 0d;
            double elbowSquares = 0d;
            double wristSquares = 0d;
            for (int i = 0; i < _samples.Count; i++)
            {
                MotionSample sample = _samples[i];
                if (sample.side != side) continue;
                if (seatedPosture.HasValue && sample.seatedPosture != seatedPosture.Value) continue;
                summary.sampleCount++;
                shoulderSquares += sample.shoulderPositionResidualM * sample.shoulderPositionResidualM;
                elbowSquares += sample.elbowPositionResidualM * sample.elbowPositionResidualM;
                wristSquares += sample.wristPositionResidualM * sample.wristPositionResidualM;
                summary.maxShoulderPositionResidualM = Mathf.Max(summary.maxShoulderPositionResidualM,
                    sample.shoulderPositionResidualM);
                summary.maxElbowPositionResidualM = Mathf.Max(summary.maxElbowPositionResidualM,
                    sample.elbowPositionResidualM);
                summary.maxWristPositionResidualM = Mathf.Max(summary.maxWristPositionResidualM,
                    sample.wristPositionResidualM);
                summary.maxOverlayWristPositionResidualM = Mathf.Max(summary.maxOverlayWristPositionResidualM,
                    sample.overlayWristPositionResidualM);
                summary.maxOverlayWristRotationResidualDeg = Mathf.Max(
                    summary.maxOverlayWristRotationResidualDeg, sample.overlayWristRotationResidualDeg);
                summary.maxUpperArmRotationResidualDeg = Mathf.Max(summary.maxUpperArmRotationResidualDeg,
                    sample.upperArmRotationResidualDeg);
                summary.maxForearmRotationResidualDeg = Mathf.Max(summary.maxForearmRotationResidualDeg,
                    sample.forearmRotationResidualDeg);
                summary.maxWristRotationResidualDeg = Mathf.Max(summary.maxWristRotationResidualDeg,
                    sample.wristRotationResidualDeg);
                summary.maxAbsUpperArmLengthDriftM = Mathf.Max(summary.maxAbsUpperArmLengthDriftM,
                    Mathf.Abs(sample.upperArmLengthDriftM));
                summary.maxAbsForearmLengthDriftM = Mathf.Max(summary.maxAbsForearmLengthDriftM,
                    Mathf.Abs(sample.forearmLengthDriftM));
                summary.maxWristPalmRelativePositionDriftM = Mathf.Max(
                    summary.maxWristPalmRelativePositionDriftM, sample.wristPalmRelativePositionDriftM.magnitude);
                summary.maxWristPalmRelativeRotationDriftDeg = Mathf.Max(
                    summary.maxWristPalmRelativeRotationDriftDeg, sample.wristPalmRelativeRotationDriftDeg);
                summary.maxWristSpeedMPerS = Mathf.Max(summary.maxWristSpeedMPerS, sample.wristSpeedMPerS);
                summary.maxWristAccelerationMPerS2 = Mathf.Max(summary.maxWristAccelerationMPerS2,
                    sample.wristAccelerationMPerS2);
                summary.elbowPoleSampleCount++;
                summary.minimumElbowPoleRadiusM = summary.elbowPoleSampleCount == 1
                    ? sample.elbowPoleRadiusM
                    : Mathf.Min(summary.minimumElbowPoleRadiusM, sample.elbowPoleRadiusM);
                if (sample.elbowPoleSingular) summary.elbowPoleSingularSampleCount++;
                if (sample.hasElbowPoleContinuity)
                {
                    summary.hasElbowPoleContinuity = true;
                    summary.elbowPoleContinuityPairCount++;
                    summary.minimumElbowPoleContinuityDot = summary.elbowPoleContinuityPairCount == 1
                        ? sample.elbowPoleContinuityDot
                        : Mathf.Min(summary.minimumElbowPoleContinuityDot, sample.elbowPoleContinuityDot);
                    if (sample.elbowPoleContinuityDot < 0f) summary.elbowPoleDirectionFlipCount++;
                }
            }

            if (summary.sampleCount > 0)
            {
                summary.rmsShoulderPositionResidualM = (float)Math.Sqrt(shoulderSquares / summary.sampleCount);
                summary.rmsElbowPositionResidualM = (float)Math.Sqrt(elbowSquares / summary.sampleCount);
                summary.rmsWristPositionResidualM = (float)Math.Sqrt(wristSquares / summary.sampleCount);
            }
            return summary;
        }

        bool Fail(string message)
        {
            _lastError = message;
            return false;
        }

        static void ResetMeasurementHistory(SideRig rig)
        {
            rig.hasPreviousTime = false;
            rig.hasPreviousVelocity = false;
            rig.hasPreviousElbowPoleDirection = false;
            rig.previousElbowPolePostureSegmentIndex = -1;
            rig.previousPostureSegmentIndex = -1;
        }

        void OnDisable()
        {
            StopRecording();
            if (_controller) _controller.MotionFrameProduced -= OnMotionFrameProduced;
        }
    }
}
