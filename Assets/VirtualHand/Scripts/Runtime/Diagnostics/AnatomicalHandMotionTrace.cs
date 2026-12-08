using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    public sealed partial class AnatomicalHandResponseLab
    {
        const int MotionTraceChannelCount = 20;
        const int MotionTraceJointCount = TrackedJointSourceSeam.JointCount;
        const int DefaultMotionTraceFrameLimit = 1800;
        const int MaxMotionTraceFrameLimit = 3600;

        [Serializable]
        public sealed class MotionTraceBundle
        {
            public string schema;
            public string evidenceGrade;
            public string interpretationLimit;
            public string trialId;
            public string targetedSide;
            public int targetedControlChannel;
            public int frameLimit;
            public string capturedUtc;
            public string unityVersion;
            public string sceneName;
            public string observationClock;
            public string sourceClockRule;
            public string coordinateAndUnitRule;
            public string measurementLayer;
            public string[] metricDefinitions;
            public string[] unavailableMetrics;
            public MotionTraceSideMetadata[] sides;
            public MotionTraceFrame[] frames;
            public MotionTraceReplayTimingSample[] replayTimingSamples;
        }

        [Serializable]
        public sealed class MotionTraceReplayTimingSample
        {
            public int sourceFrameIndex;
            public double sourceElapsedRealtimeS;
            public double sourceFrameDeltaS;
            public double scheduledRealtimeS;
            public double submitObservedRealtimeS;
            public double submissionLatenessS;
            public bool leftAdmitted;
            public bool rightAdmitted;
            public bool bilateralRouted;
            public double bilateralRouteObservedRealtimeS;
            public double bilateralRouteLatenessS;
        }

        [Serializable]
        public sealed class MotionTraceSideMetadata
        {
            public string side;
            public string[] bonePaths;
            public string[] targetBonePaths;
            public string[] expectedPositionMotionBonePaths;
            public string[] bilateralCrossTalkBonePaths;
            public MotionTraceControlBinding[] controlBindings;
            public int boneCount;
            public bool baselineRouteAvailable;
            public string baselineRouteSource;
            public string baselineRouteSourceId;
            public long baselineRouteEpoch;
            public long baselineRouteRevision;
            public bool baselineAppliedControls20Available;
            public float[] baselineAppliedControls20;
            public bool baselineBoneLocalRotationsAvailable;
            public string baselineBoneLocalRotationCoordinateFrame;
            public float[] baselineBoneLocalRotationsXyzw;
            public string boneWristLocalPositionCoordinateFrame;
            public bool[] baselineBoneWristLocalPositionValid;
            public float[] baselineBoneWristLocalPositionsUnityUnits;
        }

        [Serializable]
        public sealed class MotionTraceControlBinding
        {
            public int control;
            public string bonePath;
            public bool centered;
            public float influence;
        }

        [Serializable]
        public sealed class MotionTraceFrame
        {
            public long frameIndex;
            public double observedRealtimeS;
            public double elapsedRealtimeS;
            public float frameDeltaS;
            public MotionTraceSideFrame left;
            public MotionTraceSideFrame right;
        }

        [Serializable]
        public sealed class MotionTraceSideFrame
        {
            public string side;
            public bool snapshotAvailable;
            public bool inputActive;
            public bool routed;
            public string source;
            public string sourceId;
            public string provenance;
            public string lastRefusal;
            public long epoch;
            public long revision;
            public long routedEpoch;
            public long routedRevision;
            public bool acceptedInputObservedRealtimeAvailable;
            public double acceptedInputObservedRealtimeS;
            public bool actualBoneReadbackAvailable;
            public double actualBoneReadbackObservedRealtimeS;
            public bool acceptedInputToActualBoneReadbackLatencyValid;
            public int acceptedInputToActualBoneReadbackLatencyDenominator;
            public double acceptedInputToActualBoneReadbackLatencyS;
            public bool sourceSequenceAvailable;
            public long sourceSequence;
            public double sourceTimestampS;
            public string sourceTimestampClockDomain;
            public long productionWrites;
            public bool hasWrist;
            public float[] wristPositionM;
            public float[] wristRotationXyzw;
            public string wristTargetCoordinateFrame;
            public bool appliedWristReadbackAvailable;
            public float[] appliedWristPositionTrackingOriginM;
            public float[] appliedWristRotationTrackingOriginXyzw;
            public bool wristPoseErrorAvailable;
            public float[] wristPositionResidualTrackingOriginM;
            public float wristPositionErrorMagnitudeM;
            public float wristRotationErrorDeg;
            public int wristPoseErrorDenominator;
            public float[] composedControls20;
            public string sourceLane;
            public bool sourceLaneControls20Available;
            public float[] sourceLaneControls20;
            public float[] appliedControls20;
            public float[] controlErrorByChannel20;
            public bool controlErrorValid;
            public int controlErrorDenominator;
            public float controlErrorRmsNormalized;
            public bool controlSlewRateValid;
            public int controlSlewRateDenominator;
            public float controlSlewRateRmsNormalizedPerSecond;
            public bool controlJitterProxyValid;
            public int controlJitterProxyDenominator;
            public float controlJitterProxyRmsNormalizedPerSecond2;
            // Schema-v1 compatibility: these legacy fields contain control slew rate,
            // not a jitter measurement. New readers should use controlSlewRate*.
            public bool controlJitterValid;
            public int controlJitterDenominator;
            public float controlJitterRmsNormalizedPerSecond;
            public bool isTargetSide;
            public float targetBoneRotationDeltaRmsDeg;
            public int targetBoneRotationDenominator;
            public bool targetBoneRotationValid;
            public float nonTargetBoneRotationDeltaRmsDeg;
            public int nonTargetBoneRotationDenominator;
            public bool nonTargetBoneRotationValid;
            public bool oppositeHandControlDeviationValid;
            public int oppositeHandControlDeviationDenominator;
            public float oppositeHandControlDeviationRmsNormalized;
            public bool oppositeHandBoneCrossTalkValid;
            public int oppositeHandBoneCrossTalkDenominator;
            public float oppositeHandBoneCrossTalkRotationRmsDeg;
            public float[] boneLocalRotationsXyzw;
            public float[] boneLocalPositionsUnityUnits;
            public float[] boneWorldPositionsUnityUnits;
            public bool boneLocalAngularVelocityValid;
            public int boneLocalAngularVelocityDenominator;
            public float boneLocalAngularVelocityRmsDegreesPerSecond;
            public bool boneLocalAngularAccelerationValid;
            public int boneLocalAngularAccelerationDenominator;
            public float boneLocalAngularAccelerationRmsDegreesPerSecondSquared;
            public bool boneWristLocalPositionsAvailable;
            public bool[] boneWristLocalPositionValid;
            public float[] boneWristLocalPositionsUnityUnits;
            public bool nonTargetBonePositionDisplacementValid;
            public int nonTargetBonePositionDisplacementDenominator;
            public float nonTargetBonePositionDisplacementRmsUnityUnits;
            public bool boneWristLocalOriginLinearVelocityValid;
            public int boneWristLocalOriginLinearVelocityDenominator;
            public float boneWristLocalOriginLinearVelocityRmsUnityUnitsPerSecond;
            public bool boneWristLocalOriginLinearAccelerationValid;
            public int boneWristLocalOriginLinearAccelerationDenominator;
            public float boneWristLocalOriginLinearAccelerationRmsUnityUnitsPerSecond2;
            public bool manualSynergyAvailable;
            public int manualSynergyRank;
            public bool manualSynergyBasisSynthetic;
            public string manualSynergyBasisSha256;
            public float[] manualSynergyCoefficients;
            public bool manualSynergyDecodedControls20Available;
            public float[] manualSynergyDecodedControls20;
            public bool manualSynergyOutputErrorValid;
            public int manualSynergyOutputErrorDenominator;
            public float manualSynergyOutputErrorRmsNormalized;
            public float[] manualSynergyOutputErrorByChannel20;
            public bool trackedJointFrameAvailable;
            public bool trackedJointFrameFresh;
            public bool trackedJointSourceRunning;
            public bool trackingRecoveryMetricAvailable;
            public double trackedJointValidityWindowS;
            public bool trackingLossActive;
            public bool trackingLossDetected;
            public double trackingLossElapsedObservedS;
            public bool trackingRecoveryEvent;
            public double trackingRecoveryDurationObservedS;
            public bool trackedJointTimestampAvailable;
            public double trackedJointTimestampS;
            public string trackedJointTimestampClockDomain;
            public string trackedJointTrackingOriginId;
            public string trackedJointInputSource;
            public bool trackedJointSourceEpochAvailable;
            public long trackedJointSourceEpoch;
            public bool trackedJointSourceSequenceAvailable;
            public long trackedJointSourceSequence;
            public bool trackedJointIsMirrored;
            public bool trackedJointValidity26Available;
            public bool[] trackedJointValidity26;
            public int trackedJointValidityDenominator;
            public int trackedJointValidCount26;
            public float trackedJointValidityRatio;
            public bool[] trackedJointPoseFinite26;
            public float[] trackedJointPositionsTrackingOriginSourceUnits;
            public float[] trackedJointRotationsTrackingOriginXyzw;
            public bool fingertipTargetsAvailable;
            public int fingertipTargetCount;
            public int[] fingertipTargetDigits;
            public float[] fingertipTargetsWorldUnityUnits;
            public bool fingertipSolverPredictedAvailable;
            public float[] fingertipSolverPredictedAchievedWorldUnityUnits;
            public bool fingertipSolverLiveEndpointCalibrationUsed;
            public int fingertipSolverLiveEndpointReadbackCount;
            public bool fingertipSolverUsedLiveIndexEndpointReadback;
            public bool fingertipActualReadbackAvailable;
            public string fingertipActualReadbackStatus;
            public float[] fingertipActualAchievedWorldUnityUnits;
            public float[] fingertipActualResidualWorldUnityUnits;
            public bool ikActualResidualAvailable;
            public int ikActualResidualDenominator;
            public float ikActualResidualRmsWorldUnityUnits;
            public float ikActualResidualMaxWorldUnityUnits;
            public string fingertipTargetCoordinateFrame;
            public string fingertipTargetPositionUnit;
            public string fingertipResidualCoordinateFrame;
            public float[] fingertipResidualSolverFrameM;
            public bool[] fingertipReached;
            public string[] fingertipRefusals;
            public float[] fingertipTargetsWorldM;
            public bool ikResultAvailable;
            public bool ikInputRouted;
            public string ikStatus;
            public bool ikResidualAvailable;
            public int ikResidualDenominator;
            public float ikResidualRmsM;
            public float ikResidualMaxM;
            public int ikReachedCount;
            public int ikRefusalCount;
            public int ikUnreachableCount;
            public float ikReachedRate;
            public bool ikFrameSequenceAvailable;
            public long ikFrameSequence;
            public float[] fingertipResidualWorldM;
        }

        [SerializeField, Range(1, MaxMotionTraceFrameLimit)] int motionTraceFrameLimit = DefaultMotionTraceFrameLimit;

        readonly List<MotionTraceFrame> _motionTraceFrames = new List<MotionTraceFrame>();
        readonly float[][] _motionTraceBaselineControls = new float[2][];
        readonly Quaternion[][] _motionTraceBaselineRotations = new Quaternion[2][];
        readonly Vector3[][] _motionTraceBaselineWristLocalPositions = new Vector3[2][];
        readonly bool[][] _motionTraceBaselineWristLocalPositionValid = new bool[2][];
        readonly bool[][] _motionTraceTargetBoneMasks = new bool[2][];
        readonly bool[][] _motionTraceExpectedPositionBoneMasks = new bool[2][];
        readonly bool[][] _motionTraceCrossTalkBoneMasks = new bool[2][];
        readonly AuthorizedHandInputSource[] _motionTraceBaselineSources = new AuthorizedHandInputSource[2];
        readonly string[] _motionTraceBaselineSourceIds = new string[2];
        readonly long[] _motionTraceBaselineEpochs = new long[2];
        readonly long[] _motionTraceBaselineRevisions = new long[2];
        readonly bool[] _motionTraceLatencyKeyAvailable = new bool[2];
        readonly AuthorizedHandInputSource[] _motionTraceLatencySource =
            new AuthorizedHandInputSource[2];
        readonly string[] _motionTraceLatencySourceId = new string[2];
        readonly long[] _motionTraceLatencyEpoch = new long[2];
        readonly long[] _motionTraceLatencyRevision = new long[2];
        readonly float[][] _motionTracePreviousControls = new float[2][];
        readonly float[][] _motionTracePreviousControlRates =
        {
            new float[MotionTraceChannelCount], new float[MotionTraceChannelCount],
        };
        readonly bool[][] _motionTracePreviousControlRateValid =
        {
            new bool[MotionTraceChannelCount], new bool[MotionTraceChannelCount],
        };
        readonly float[][] _motionTraceCurrentControlRates =
        {
            new float[MotionTraceChannelCount], new float[MotionTraceChannelCount],
        };
        readonly bool[][] _motionTraceCurrentControlRateValid =
        {
            new bool[MotionTraceChannelCount], new bool[MotionTraceChannelCount],
        };
        readonly double[] _motionTracePreviousControlRateDeltaS = new double[2];
        readonly bool[] _motionTracePreviousControlRateAvailable = new bool[2];
        readonly bool[] _motionTracePreviousRouteValid = new bool[2];
        readonly long[] _motionTracePreviousEpoch = new long[2];
        readonly string[] _motionTracePreviousSourceId = new string[2];
        readonly AuthorizedHandInputSource[] _motionTracePreviousSource = new AuthorizedHandInputSource[2];
        readonly ITrackedJointSource[] _motionTraceTrackedSourceIdentity = new ITrackedJointSource[2];
        readonly string[] _motionTraceTrackedSourceLabels = new string[2];
        readonly string[] _motionTraceTrackedOriginIds = new string[2];
        readonly long[] _motionTraceTrackedSourceEpochs = new long[2];
        readonly bool[] _motionTraceTrackedSourceEpochAvailable = new bool[2];
        readonly double[] _motionTraceLastFreshObservedRealtimeS = { -1d, -1d };
        readonly bool[] _motionTraceTrackingLossActive = new bool[2];
        readonly double[] _motionTraceTrackingLossStartedRealtimeS = { -1d, -1d };

        bool _motionTraceRecording;
        bool _motionTracePanelExpanded;
        string _motionTraceTrialId = "unpreset-motion-trial";
        string _motionTraceStatus = string.Empty;
        string _motionTraceLastPath = string.Empty;
        string _motionTraceLastSha256 = string.Empty;
        int _motionTraceTargetSideIndex;
        int _motionTraceTargetControlChannel = -1;
        long _motionTraceFrameIndex;
        double _motionTraceStartedRealtimeS;

        public bool IsMotionTraceRecording => _motionTraceRecording;
        public int MotionTraceFrameCount => _motionTraceFrames.Count;
        public string MotionTraceLastPath => _motionTraceLastPath;
        public string MotionTraceLastSha256 => _motionTraceLastSha256;

        /// <summary>
        /// Starts read-only frame sampling of both actual Elena rigs. A channel
        /// of -1 denotes a whole-hand stimulus such as synergy; 0..19 denotes a
        /// single-channel trial. The method never submits input or writes bones.
        /// </summary>
        public bool TryBeginMotionTrace(string trialId, SeatedHandSide targetedSide,
            int targetedControlChannel, out string error)
        {
            error = string.Empty;
            if (_motionTraceRecording)
                return TraceFail("A motion trace is already recording.", out error);
            if (!_ready || _host == null)
                return TraceFail("The existing Host, Router and Elena rigs are not ready.", out error);
            if (!TrySideIndex(targetedSide, out int targetSideIndex))
                return TraceFail("The target side must be Left or Right.", out error);
            if (targetedControlChannel < -1 || targetedControlChannel >= MotionTraceChannelCount)
                return TraceFail("The target control must be -1 (whole hand) or a channel in [0, 19].", out error);

            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
                SideRig rig = _sides[sideIndex];
                if (rig == null || !rig.Driver || rig.Bones == null || rig.Bones.Length == 0)
                    return TraceFail("The " + side + " Elena rig is not bound to the existing driver.", out error);
                for (int boneIndex = 0; boneIndex < rig.Bones.Length; boneIndex++)
                    if (rig.Bones[boneIndex] == null || rig.Bones[boneIndex].Transform == null)
                        return TraceFail("The " + side + " Elena rig has an unbound bone at index " + boneIndex + ".", out error);
                if (!_host.TryGetAuthorizedInputSnapshot(side, out var snapshot) ||
                    !snapshot.Active || snapshot.Epoch != snapshot.RoutedEpoch ||
                    snapshot.Revision != snapshot.RoutedRevision)
                    return TraceFail("The " + side + " side has no currently routed authorized frame.", out error);
                _motionTraceBaselineSources[sideIndex] = snapshot.Source;
                _motionTraceBaselineSourceIds[sideIndex] = snapshot.SourceId ?? string.Empty;
                _motionTraceBaselineEpochs[sideIndex] = snapshot.Epoch;
                _motionTraceBaselineRevisions[sideIndex] = snapshot.Revision;
                _motionTraceLatencyKeyAvailable[sideIndex] = true;
                _motionTraceLatencySource[sideIndex] = snapshot.Source;
                _motionTraceLatencySourceId[sideIndex] = snapshot.SourceId ?? string.Empty;
                _motionTraceLatencyEpoch[sideIndex] = snapshot.Epoch;
                _motionTraceLatencyRevision[sideIndex] = snapshot.Revision;
                if (!HasTraceControlFrame(snapshot.ComposedControls20) ||
                    !HasTraceControlFrame(rig.Driver.LastControls))
                    return TraceFail("The " + side + " side does not expose exactly 20 controls at the route and driver boundaries.", out error);
            }

            _motionTraceTargetSideIndex = targetSideIndex;
            _motionTraceTargetControlChannel = targetedControlChannel;
            _motionTraceFrames.Clear();
            _motionTraceFrameIndex = 0;
            _motionTraceStartedRealtimeS = Time.realtimeSinceStartupAsDouble;
            _motionTraceLastPath = string.Empty;
            _motionTraceLastSha256 = string.Empty;

            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                SideRig rig = _sides[sideIndex];
                _motionTraceBaselineControls[sideIndex] = TraceClone(rig.Driver.LastControls);
                _motionTraceBaselineRotations[sideIndex] = new Quaternion[rig.Bones.Length];
                _motionTraceBaselineWristLocalPositions[sideIndex] = new Vector3[rig.Bones.Length];
                _motionTraceBaselineWristLocalPositionValid[sideIndex] = new bool[rig.Bones.Length];
                _motionTraceTargetBoneMasks[sideIndex] = new bool[rig.Bones.Length];
                _motionTraceExpectedPositionBoneMasks[sideIndex] = new bool[rig.Bones.Length];
                _motionTraceCrossTalkBoneMasks[sideIndex] = new bool[rig.Bones.Length];
                BuildTargetBoneMask(rig, targetedControlChannel,
                    _motionTraceCrossTalkBoneMasks[sideIndex]);
                _motionTracePreviousControls[sideIndex] = null;
                _motionTracePreviousRouteValid[sideIndex] = false;
                _motionTracePreviousEpoch[sideIndex] = 0;
                _motionTracePreviousSourceId[sideIndex] = string.Empty;
                _motionTracePreviousSource[sideIndex] = default;
                ResetMotionTraceTrackingState(sideIndex, null);

                Transform wristFrame = rig.Wrist != null ? rig.Wrist.transform : null;
                for (int boneIndex = 0; boneIndex < rig.Bones.Length; boneIndex++)
                {
                    Transform bone = rig.Bones[boneIndex].Transform;
                    _motionTraceBaselineRotations[sideIndex][boneIndex] = bone.localRotation;
                    if (wristFrame == null)
                        continue;
                    Vector3 wristLocalPosition = wristFrame.InverseTransformPoint(bone.position);
                    if (!TraceIsFinite(wristLocalPosition))
                        continue;
                    _motionTraceBaselineWristLocalPositions[sideIndex][boneIndex] = wristLocalPosition;
                    _motionTraceBaselineWristLocalPositionValid[sideIndex][boneIndex] = true;
                }

                if (sideIndex == targetSideIndex)
                {
                    BuildTargetBoneMask(rig, targetedControlChannel,
                        _motionTraceTargetBoneMasks[sideIndex]);
                    BuildExpectedPositionMotionBoneMask(rig,
                        _motionTraceTargetBoneMasks[sideIndex],
                        _motionTraceExpectedPositionBoneMasks[sideIndex]);
                    if (targetedControlChannel >= 0 &&
                        !ContainsTrue(_motionTraceTargetBoneMasks[sideIndex]))
                        return TraceFail("UNSUPPORTED: the selected control has no mapped Elena bone in this rig profile.", out error);
                }
            }

            _motionTraceTrialId = string.IsNullOrWhiteSpace(trialId)
                ? "unpreset-motion-trial" : trialId.Trim();
            _motionTraceStatus = "Recording both Elena hands; vary only the declared target, then stop to export.";
            _motionTraceRecording = true;
            error = string.Empty;
            return true;
        }

        /// <summary>Stops sampling and writes one hashed JSON trajectory under persistentDataPath.</summary>
        public bool TryEndMotionTrace(out string jsonPath, out string sha256, out string error)
        {
            jsonPath = string.Empty;
            sha256 = string.Empty;
            error = string.Empty;
            if (!_motionTraceRecording)
                return TraceFail("No motion trace is recording.", out error);

            _motionTraceRecording = false;
            if (_motionTraceFrames.Count == 0)
                return TraceFail("The trace stopped without any sampled frames.", out error);

            try
            {
                var bundle = BuildMotionTraceBundle();
                string root = Path.Combine(Application.persistentDataPath,
                    "Neuralife", "HandMotionTraces");
                Directory.CreateDirectory(root);
                string safeTrial = SafeTraceFileName(_motionTraceTrialId);
                string stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
                string path = Path.Combine(root, "AnatomicalHandMotion-" + stamp + "-" + safeTrial + ".json");
                File.WriteAllText(path, JsonUtility.ToJson(bundle, true), new UTF8Encoding(false));
                sha256 = TraceFileSha256(path);
                jsonPath = path;
                _motionTraceLastPath = path;
                _motionTraceLastSha256 = sha256;
                _motionTraceReplayPath = path;
                _motionTraceReplayExpectedSha256 = sha256;
                _motionTraceStatus = "Saved " + path + " (SHA256 " + sha256 + ")";
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                return TraceFail("Could not export the motion trace: " + exception.Message, out error);
            }
        }

        void LateUpdate()
        {
            if (!_motionTraceRecording)
                return;
            if (_motionTraceFrames.Count >= Mathf.Clamp(motionTraceFrameLimit, 1, MaxMotionTraceFrameLimit))
            {
                if (TryEndMotionTrace(out _, out _, out string error))
                    _motionTraceStatus = "Frame limit reached; " + _motionTraceStatus;
                else
                    _motionTraceStatus = error;
                return;
            }

            double observed = Time.realtimeSinceStartupAsDouble;
            double elapsed = Math.Max(0d, observed - _motionTraceStartedRealtimeS);
            double delta = _motionTraceFrames.Count == 0
                ? 0d : Math.Max(0d, observed - _motionTraceFrames[_motionTraceFrames.Count - 1].observedRealtimeS);
            var frame = new MotionTraceFrame
            {
                frameIndex = _motionTraceFrameIndex++,
                observedRealtimeS = observed,
                elapsedRealtimeS = elapsed,
                frameDeltaS = (float)delta,
                left = CaptureMotionTraceSide(0, observed, delta),
                right = CaptureMotionTraceSide(1, observed, delta),
            };
            CaptureOppositeHandBoneCrossTalk(frame);
            _motionTraceFrames.Add(frame);
        }

        void CaptureOppositeHandBoneCrossTalk(MotionTraceFrame frame)
        {
            if (frame == null || frame.left == null || frame.right == null)
                return;

            int targetIndex = _motionTraceTargetSideIndex;
            int oppositeIndex = targetIndex == 0 ? 1 : 0;
            MotionTraceSideFrame target = targetIndex == 0 ? frame.left : frame.right;
            MotionTraceSideFrame opposite = oppositeIndex == 0 ? frame.left : frame.right;
            string targetSourceId = _motionTraceBaselineSourceIds[targetIndex] ?? string.Empty;
            string oppositeSourceId = _motionTraceBaselineSourceIds[oppositeIndex] ?? string.Empty;
            string targetSource = _motionTraceBaselineSources[targetIndex].ToString();
            string oppositeSource = _motionTraceBaselineSources[oppositeIndex].ToString();

            bool softwareTargetAdvanced = target.routed &&
                (target.source == AuthorizedHandInputSource.Manual.ToString() ||
                 target.source == AuthorizedHandInputSource.Replay.ToString()) &&
                target.source == targetSource &&
                string.Equals(target.sourceId, targetSourceId, StringComparison.Ordinal) &&
                target.epoch == _motionTraceBaselineEpochs[targetIndex] &&
                target.routedEpoch == target.epoch && target.routedRevision == target.revision &&
                target.revision > _motionTraceBaselineRevisions[targetIndex];
            bool oppositeStayedAtBaseline = opposite.routed &&
                opposite.source == oppositeSource &&
                string.Equals(opposite.sourceId, oppositeSourceId, StringComparison.Ordinal) &&
                opposite.epoch == _motionTraceBaselineEpochs[oppositeIndex] &&
                opposite.revision == _motionTraceBaselineRevisions[oppositeIndex] &&
                opposite.routedEpoch == opposite.epoch && opposite.routedRevision == opposite.revision;
            if (!softwareTargetAdvanced || !oppositeStayedAtBaseline)
                return;

            SideRig rig = _sides[oppositeIndex];
            bool[] mask = _motionTraceCrossTalkBoneMasks[oppositeIndex];
            Quaternion[] baseline = _motionTraceBaselineRotations[oppositeIndex];
            if (rig == null || rig.Bones == null || mask == null || baseline == null)
                return;

            double squaredDegrees = 0d;
            int denominator = 0;
            int count = Math.Min(rig.Bones.Length, Math.Min(mask.Length, baseline.Length));
            for (int i = 0; i < count; i++)
            {
                if (!mask[i] || rig.Bones[i].Transform == null)
                    continue;
                float deltaDegrees = Quaternion.Angle(
                    baseline[i], rig.Bones[i].Transform.localRotation);
                if (!TraceIsFinite(deltaDegrees))
                    continue;
                squaredDegrees += deltaDegrees * deltaDegrees;
                denominator++;
            }

            opposite.oppositeHandBoneCrossTalkDenominator = denominator;
            opposite.oppositeHandBoneCrossTalkValid = denominator > 0;
            opposite.oppositeHandBoneCrossTalkRotationRmsDeg = denominator > 0
                ? (float)Math.Sqrt(squaredDegrees / denominator) : 0f;
        }

        MotionTraceSideFrame CaptureMotionTraceSide(int sideIndex,
            double observedRealtimeS, double deltaS)
        {
            SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
            SideRig rig = _sides[sideIndex];
            AuthorizedHandInputSnapshot snapshot = default;
            bool snapshotAvailable = _host != null &&
                _host.TryGetAuthorizedInputSnapshot(side, out snapshot);

            float[] composed = snapshotAvailable ? TraceClone(snapshot.ComposedControls20) : Array.Empty<float>();
            float[] applied = rig != null && rig.Driver ? TraceClone(rig.Driver.LastControls) : Array.Empty<float>();
            bool routed = snapshotAvailable && snapshot.Active &&
                snapshot.Epoch == snapshot.RoutedEpoch && snapshot.Revision == snapshot.RoutedRevision;
            double acceptedInputObservedRealtimeS = -1d;
            bool acceptedInputObservedRealtimeAvailable = routed &&
                TryGetAcceptedInputObservedRealtime(snapshot,
                    out acceptedInputObservedRealtimeS);

            var sample = new MotionTraceSideFrame
            {
                side = side.ToString(),
                snapshotAvailable = snapshotAvailable,
                inputActive = snapshotAvailable && snapshot.Active,
                routed = routed,
                source = snapshotAvailable ? snapshot.Source.ToString() : string.Empty,
                sourceId = snapshotAvailable ? snapshot.SourceId ?? string.Empty : string.Empty,
                provenance = snapshotAvailable ? snapshot.Source.ToString() : "UNAVAILABLE",
                lastRefusal = snapshotAvailable ? snapshot.LastRefusal.ToString() : "SNAPSHOT_UNAVAILABLE",
                epoch = snapshotAvailable ? snapshot.Epoch : 0,
                revision = snapshotAvailable ? snapshot.Revision : 0,
                routedEpoch = snapshotAvailable ? snapshot.RoutedEpoch : 0,
                routedRevision = snapshotAvailable ? snapshot.RoutedRevision : 0,
                acceptedInputObservedRealtimeAvailable =
                    acceptedInputObservedRealtimeAvailable,
                acceptedInputObservedRealtimeS = acceptedInputObservedRealtimeAvailable
                    ? acceptedInputObservedRealtimeS : 0d,
                actualBoneReadbackAvailable = false,
                actualBoneReadbackObservedRealtimeS = 0d,
                acceptedInputToActualBoneReadbackLatencyValid = false,
                acceptedInputToActualBoneReadbackLatencyDenominator = 0,
                acceptedInputToActualBoneReadbackLatencyS = 0d,
                sourceSequenceAvailable = false,
                sourceSequence = 0,
                sourceTimestampS = snapshotAvailable ? snapshot.TimestampS : 0d,
                sourceTimestampClockDomain = "UNDECLARED; do not subtract from observedRealtimeS",
                productionWrites = snapshotAvailable ? snapshot.ProductionWrites : 0,
                hasWrist = snapshotAvailable && snapshot.HasWrist,
                wristPositionM = snapshotAvailable && snapshot.HasWrist
                    ? TraceVector(snapshot.WristPositionM) : Array.Empty<float>(),
                wristRotationXyzw = snapshotAvailable && snapshot.HasWrist
                    ? TraceQuaternion(snapshot.WristRotationXyzw) : Array.Empty<float>(),
                wristTargetCoordinateFrame = snapshotAvailable && snapshot.HasWrist
                    ? "UNDECLARED_BY_CURRENT_WRIST_SOURCE" : "NOT_PROVIDED",
                appliedWristReadbackAvailable = false,
                appliedWristPositionTrackingOriginM = Array.Empty<float>(),
                appliedWristRotationTrackingOriginXyzw = Array.Empty<float>(),
                wristPoseErrorAvailable = false,
                wristPositionResidualTrackingOriginM = Array.Empty<float>(),
                wristPositionErrorMagnitudeM = 0f,
                wristRotationErrorDeg = 0f,
                wristPoseErrorDenominator = 0,
                composedControls20 = composed,
                sourceLane = string.Empty,
                sourceLaneControls20Available = false,
                sourceLaneControls20 = Array.Empty<float>(),
                appliedControls20 = applied,
                controlErrorByChannel20 = new float[MotionTraceChannelCount],
                targetBoneRotationDeltaRmsDeg = 0f,
                nonTargetBoneRotationDeltaRmsDeg = 0f,
                boneWristLocalPositionsAvailable = false,
                boneWristLocalPositionValid = Array.Empty<bool>(),
                boneWristLocalPositionsUnityUnits = Array.Empty<float>(),
                boneLocalAngularVelocityValid = false,
                boneLocalAngularVelocityDenominator = 0,
                boneLocalAngularVelocityRmsDegreesPerSecond = 0f,
                boneLocalAngularAccelerationValid = false,
                boneLocalAngularAccelerationDenominator = 0,
                boneLocalAngularAccelerationRmsDegreesPerSecondSquared = 0f,
                nonTargetBonePositionDisplacementValid = false,
                nonTargetBonePositionDisplacementDenominator = 0,
                nonTargetBonePositionDisplacementRmsUnityUnits = 0f,
                boneWristLocalOriginLinearVelocityValid = false,
                boneWristLocalOriginLinearVelocityDenominator = 0,
                boneWristLocalOriginLinearVelocityRmsUnityUnitsPerSecond = 0f,
                boneWristLocalOriginLinearAccelerationValid = false,
                boneWristLocalOriginLinearAccelerationDenominator = 0,
                boneWristLocalOriginLinearAccelerationRmsUnityUnitsPerSecond2 = 0f,
                oppositeHandControlDeviationRmsNormalized = 0f,
                oppositeHandBoneCrossTalkValid = false,
                oppositeHandBoneCrossTalkDenominator = 0,
                oppositeHandBoneCrossTalkRotationRmsDeg = 0f,
                controlSlewRateRmsNormalizedPerSecond = 0f,
                controlJitterProxyRmsNormalizedPerSecond2 = 0f,
                manualSynergyDecodedControls20Available = false,
                manualSynergyDecodedControls20 = Array.Empty<float>(),
                manualSynergyOutputErrorValid = false,
                manualSynergyOutputErrorDenominator = 0,
                manualSynergyOutputErrorRmsNormalized = 0f,
                manualSynergyOutputErrorByChannel20 = new float[MotionTraceChannelCount],
                trackedJointFrameAvailable = false,
                trackedJointFrameFresh = false,
                trackedJointSourceRunning = false,
                trackingRecoveryMetricAvailable = false,
                trackedJointValidityWindowS = 0d,
                trackingLossActive = false,
                trackingLossDetected = false,
                trackingLossElapsedObservedS = 0d,
                trackingRecoveryEvent = false,
                trackingRecoveryDurationObservedS = 0d,
                trackedJointTimestampAvailable = false,
                trackedJointTimestampS = 0d,
                trackedJointTimestampClockDomain = string.Empty,
                trackedJointTrackingOriginId = string.Empty,
                trackedJointInputSource = string.Empty,
                trackedJointSourceEpochAvailable = false,
                trackedJointSourceEpoch = 0,
                trackedJointSourceSequenceAvailable = false,
                trackedJointSourceSequence = 0,
                trackedJointIsMirrored = false,
                trackedJointValidity26Available = false,
                trackedJointValidity26 = Array.Empty<bool>(),
                trackedJointValidityDenominator = 0,
                trackedJointValidCount26 = 0,
                trackedJointValidityRatio = 0f,
                trackedJointPoseFinite26 = Array.Empty<bool>(),
                trackedJointPositionsTrackingOriginSourceUnits = Array.Empty<float>(),
                trackedJointRotationsTrackingOriginXyzw = Array.Empty<float>(),
                fingertipTargetsAvailable = false,
                fingertipTargetCount = 0,
                fingertipTargetDigits = Array.Empty<int>(),
                fingertipTargetsWorldUnityUnits = Array.Empty<float>(),
                fingertipSolverPredictedAvailable = false,
                fingertipSolverPredictedAchievedWorldUnityUnits = Array.Empty<float>(),
                fingertipSolverLiveEndpointCalibrationUsed = false,
                fingertipSolverLiveEndpointReadbackCount = 0,
                fingertipSolverUsedLiveIndexEndpointReadback = false,
                fingertipActualReadbackAvailable = false,
                fingertipActualReadbackStatus = "NOT_CAPTURED",
                fingertipActualAchievedWorldUnityUnits = Array.Empty<float>(),
                fingertipActualResidualWorldUnityUnits = Array.Empty<float>(),
                ikActualResidualAvailable = false,
                ikActualResidualDenominator = 0,
                ikActualResidualRmsWorldUnityUnits = 0f,
                ikActualResidualMaxWorldUnityUnits = 0f,
                fingertipTargetCoordinateFrame = "UNITY_WORLD",
                fingertipTargetPositionUnit = "Unity units; no metres conversion inferred",
                fingertipResidualCoordinateFrame = "SOLVER_BIND_FRAME",
                fingertipResidualSolverFrameM = Array.Empty<float>(),
                fingertipReached = Array.Empty<bool>(),
                fingertipRefusals = Array.Empty<string>(),
                // Legacy schema-v1 aliases remain empty because world
                // Transform coordinates are not assumed to be metres.
                fingertipTargetsWorldM = Array.Empty<float>(),
                ikResultAvailable = false,
                ikInputRouted = false,
                ikStatus = string.Empty,
                ikResidualAvailable = false,
                ikResidualDenominator = 0,
                ikResidualRmsM = 0f,
                ikResidualMaxM = 0f,
                ikReachedCount = 0,
                ikRefusalCount = 0,
                ikUnreachableCount = 0,
                ikReachedRate = 0f,
                ikFrameSequenceAvailable = false,
                ikFrameSequence = 0,
                fingertipResidualWorldM = Array.Empty<float>(),
            };

            sample.controlErrorValid = routed && TryComputeControlError(
                composed, applied, sample.controlErrorByChannel20,
                out sample.controlErrorRmsNormalized,
                out sample.controlErrorDenominator);
            CaptureWristPoseMetrics(sample, side, snapshot, routed);
            CaptureAuthorizedSourceLaneControls(sample, snapshot, routed);
            CaptureFingertipIkMetrics(sample, side, snapshot, routed);
            CaptureTrackedJointFrame(sample, side, sideIndex, observedRealtimeS);

            bool sameSourceEpoch = routed && _motionTracePreviousRouteValid[sideIndex] &&
                snapshot.Epoch == _motionTracePreviousEpoch[sideIndex] &&
                snapshot.Source == _motionTracePreviousSource[sideIndex] &&
                string.Equals(snapshot.SourceId ?? string.Empty,
                    _motionTracePreviousSourceId[sideIndex] ?? string.Empty, StringComparison.Ordinal);
            bool controlRateValid = sameSourceEpoch && deltaS > 0d &&
                TryComputeControlRate(_motionTracePreviousControls[sideIndex], applied,
                    deltaS, _motionTraceCurrentControlRates[sideIndex],
                    _motionTraceCurrentControlRateValid[sideIndex],
                    out sample.controlSlewRateRmsNormalizedPerSecond,
                    out sample.controlSlewRateDenominator);
            sample.controlSlewRateValid = controlRateValid;
            sample.controlJitterValid = controlRateValid;
            sample.controlJitterDenominator = sample.controlSlewRateDenominator;
            sample.controlJitterRmsNormalizedPerSecond =
                sample.controlSlewRateRmsNormalizedPerSecond;

            sample.controlJitterProxyValid = controlRateValid &&
                _motionTracePreviousControlRateAvailable[sideIndex] &&
                TryComputeControlJitterProxy(
                    _motionTracePreviousControlRates[sideIndex],
                    _motionTracePreviousControlRateValid[sideIndex],
                    _motionTracePreviousControlRateDeltaS[sideIndex],
                    _motionTraceCurrentControlRates[sideIndex],
                    _motionTraceCurrentControlRateValid[sideIndex], deltaS,
                    out sample.controlJitterProxyRmsNormalizedPerSecond2,
                    out sample.controlJitterProxyDenominator);

            if (controlRateValid)
            {
                Array.Copy(_motionTraceCurrentControlRates[sideIndex],
                    _motionTracePreviousControlRates[sideIndex], MotionTraceChannelCount);
                Array.Copy(_motionTraceCurrentControlRateValid[sideIndex],
                    _motionTracePreviousControlRateValid[sideIndex], MotionTraceChannelCount);
                _motionTracePreviousControlRateDeltaS[sideIndex] = deltaS;
                _motionTracePreviousControlRateAvailable[sideIndex] = true;
            }
            else
            {
                Array.Clear(_motionTracePreviousControlRateValid[sideIndex], 0,
                    MotionTraceChannelCount);
                _motionTracePreviousControlRateAvailable[sideIndex] = false;
                _motionTracePreviousControlRateDeltaS[sideIndex] = 0d;
            }

            sample.isTargetSide = sideIndex == _motionTraceTargetSideIndex;
            if (rig != null && rig.Bones != null)
                CaptureBoneMotion(sample, sideIndex, rig);
            sample.actualBoneReadbackAvailable = HasActualBoneReadback(sample, rig);
            sample.actualBoneReadbackObservedRealtimeS =
                Time.realtimeSinceStartupAsDouble;
            CaptureAcceptedInputToBoneReadbackLatency(sample, sideIndex,
                snapshot, routed, composed, applied);
            CaptureBoneOriginKinematics(sample, sideIndex, deltaS);
            CaptureBoneLocalAngularKinematics(sample, sideIndex, deltaS);

            if (sideIndex != _motionTraceTargetSideIndex &&
                _motionTraceBaselineControls[sideIndex] != null)
            {
                sample.oppositeHandControlDeviationValid = TryComputeControlError(
                    _motionTraceBaselineControls[sideIndex], applied, null,
                    out sample.oppositeHandControlDeviationRmsNormalized,
                    out sample.oppositeHandControlDeviationDenominator);
            }

            ManualSynergyInput synergy = _acceptedManualSynergyInput[sideIndex];
            if (synergy != null)
            {
                sample.manualSynergyAvailable = true;
                sample.manualSynergyRank = synergy.Rank;
                sample.manualSynergyBasisSynthetic = synergy.IsSynthetic;
                sample.manualSynergyBasisSha256 = synergy.BasisSha256 ?? string.Empty;
                sample.manualSynergyCoefficients = TraceClone(synergy.Coefficients);

                bool acceptedManualSynergyRoute = routed &&
                    snapshot.Source == AuthorizedHandInputSource.Manual &&
                    string.Equals(snapshot.SourceId, ManualSourceId, StringComparison.Ordinal) &&
                    string.Equals(_acceptedControlModeProvenance[sideIndex],
                        "MANUAL_SYNERGY", StringComparison.Ordinal) &&
                    sample.sourceLaneControls20Available;
                if (acceptedManualSynergyRoute)
                {
                    sample.manualSynergyDecodedControls20Available = true;
                    sample.manualSynergyDecodedControls20 = TraceClone(sample.sourceLaneControls20);
                    sample.manualSynergyOutputErrorValid = TryComputeControlError(
                        sample.manualSynergyDecodedControls20, applied,
                        sample.manualSynergyOutputErrorByChannel20,
                        out sample.manualSynergyOutputErrorRmsNormalized,
                        out sample.manualSynergyOutputErrorDenominator);
                }
            }
            else
            {
                sample.manualSynergyAvailable = false;
                sample.manualSynergyRank = 0;
                sample.manualSynergyBasisSynthetic = false;
                sample.manualSynergyBasisSha256 = string.Empty;
                sample.manualSynergyCoefficients = Array.Empty<float>();
            }

            _motionTracePreviousControls[sideIndex] = TraceClone(applied);
            _motionTracePreviousRouteValid[sideIndex] = routed;
            _motionTracePreviousEpoch[sideIndex] = snapshotAvailable ? snapshot.Epoch : 0;
            _motionTracePreviousSourceId[sideIndex] = snapshotAvailable ? snapshot.SourceId ?? string.Empty : string.Empty;
            _motionTracePreviousSource[sideIndex] = snapshotAvailable
                ? snapshot.Source : default;
            return sample;
        }

        void CaptureBoneOriginKinematics(MotionTraceSideFrame sample, int sideIndex,
            double deltaS)
        {
            if (sample == null || !sample.boneWristLocalPositionsAvailable ||
                _motionTraceFrames.Count == 0)
                return;

            MotionTraceFrame previousFrame = _motionTraceFrames[_motionTraceFrames.Count - 1];
            MotionTraceSideFrame previous = sideIndex == 0
                ? previousFrame?.left : previousFrame?.right;
            if (previous == null || !previous.boneWristLocalPositionsAvailable)
                return;

            sample.boneWristLocalOriginLinearVelocityValid =
                TryComputeBoneOriginLinearVelocity(
                    previous.boneWristLocalPositionsUnityUnits,
                    previous.boneWristLocalPositionValid,
                    sample.boneWristLocalPositionsUnityUnits,
                    sample.boneWristLocalPositionValid,
                    deltaS,
                    out sample.boneWristLocalOriginLinearVelocityRmsUnityUnitsPerSecond,
                    out sample.boneWristLocalOriginLinearVelocityDenominator);

            if (_motionTraceFrames.Count < 2)
                return;

            MotionTraceFrame previousPreviousFrame =
                _motionTraceFrames[_motionTraceFrames.Count - 2];
            MotionTraceSideFrame previousPrevious = sideIndex == 0
                ? previousPreviousFrame?.left : previousPreviousFrame?.right;
            if (previousPrevious == null || !previousPrevious.boneWristLocalPositionsAvailable)
                return;

            double previousDeltaS = previousFrame.observedRealtimeS -
                previousPreviousFrame.observedRealtimeS;
            sample.boneWristLocalOriginLinearAccelerationValid =
                TryComputeBoneOriginLinearAcceleration(
                    previousPrevious.boneWristLocalPositionsUnityUnits,
                    previousPrevious.boneWristLocalPositionValid,
                    previous.boneWristLocalPositionsUnityUnits,
                    previous.boneWristLocalPositionValid,
                    sample.boneWristLocalPositionsUnityUnits,
                    sample.boneWristLocalPositionValid,
                    previousDeltaS, deltaS,
                    out sample.boneWristLocalOriginLinearAccelerationRmsUnityUnitsPerSecond2,
                    out sample.boneWristLocalOriginLinearAccelerationDenominator);
        }

        void CaptureBoneLocalAngularKinematics(MotionTraceSideFrame sample, int sideIndex,
            double deltaS)
        {
            if (sample == null || sample.boneLocalRotationsXyzw == null ||
                _motionTraceFrames.Count == 0)
                return;

            MotionTraceFrame previousFrame = _motionTraceFrames[_motionTraceFrames.Count - 1];
            MotionTraceSideFrame previous = sideIndex == 0
                ? previousFrame?.left : previousFrame?.right;
            if (previous == null)
                return;

            sample.boneLocalAngularVelocityValid = TryComputeBoneLocalAngularVelocity(
                previous.boneLocalRotationsXyzw, sample.boneLocalRotationsXyzw,
                deltaS, out sample.boneLocalAngularVelocityRmsDegreesPerSecond,
                out sample.boneLocalAngularVelocityDenominator);

            if (_motionTraceFrames.Count < 2)
                return;

            MotionTraceFrame previousPreviousFrame =
                _motionTraceFrames[_motionTraceFrames.Count - 2];
            MotionTraceSideFrame previousPrevious = sideIndex == 0
                ? previousPreviousFrame?.left : previousPreviousFrame?.right;
            if (previousPrevious == null)
                return;

            double previousDeltaS = previousFrame.observedRealtimeS -
                previousPreviousFrame.observedRealtimeS;
            sample.boneLocalAngularAccelerationValid =
                TryComputeBoneLocalAngularAcceleration(
                    previousPrevious.boneLocalRotationsXyzw,
                    previous.boneLocalRotationsXyzw,
                    sample.boneLocalRotationsXyzw,
                    previousDeltaS, deltaS,
                    out sample.boneLocalAngularAccelerationRmsDegreesPerSecondSquared,
                    out sample.boneLocalAngularAccelerationDenominator);
        }

        void CaptureTrackedJointFrame(MotionTraceSideFrame sample, SeatedHandSide side,
            int sideIndex, double observedRealtimeS)
        {
            XRHandsPoseProvider provider = _host != null && _host.inputRouter
                ? _host.inputRouter.TrackedSource : null;
            ITrackedJointSource attachedSource = _host != null
                ? _host.AttachedTrackedSource : null;
            if (!provider || attachedSource == null)
            {
                ResetMotionTraceTrackingState(sideIndex, null);
                return;
            }

            sample.trackedJointSourceRunning = attachedSource.IsRunning;
            bool sourceEpochAvailable = false;
            long sourceEpoch = 0;
            if (attachedSource is ITrackedJointEpochSource epochSource)
            {
                sourceEpoch = epochSource.GetSourceEpoch(side);
                sourceEpochAvailable = sourceEpoch >= 0;
            }

            bool sourceChanged = !ReferenceEquals(
                _motionTraceTrackedSourceIdentity[sideIndex], attachedSource);
            bool sourceEpochChanged = _motionTraceTrackedSourceEpochAvailable[sideIndex] !=
                    sourceEpochAvailable ||
                (sourceEpochAvailable &&
                 _motionTraceTrackedSourceEpochs[sideIndex] != sourceEpoch);
            if (sourceChanged)
            {
                ResetMotionTraceTrackingState(sideIndex, attachedSource);
                _motionTraceTrackedSourceEpochAvailable[sideIndex] = sourceEpochAvailable;
                _motionTraceTrackedSourceEpochs[sideIndex] = sourceEpoch;
            }
            else if (sourceEpochChanged)
            {
                // Preserve a pending timeout across a relocalization epoch change.
                // The cached frame remains tagged with its prior epoch until fresh data arrives.
                _motionTraceTrackedSourceEpochAvailable[sideIndex] = sourceEpochAvailable;
                _motionTraceTrackedSourceEpochs[sideIndex] = sourceEpoch;
            }

            HandTrackingFrame frame = provider.GetFrame(side);
            bool frameAvailable = frame.side == side && frame.jointPoses != null &&
                frame.jointValidity != null &&
                frame.jointPoses.Length == MotionTraceJointCount &&
                frame.jointValidity.Length == MotionTraceJointCount;
            if (!frameAvailable)
            {
                CaptureTrackingRecoveryMetrics(sample, sideIndex, attachedSource,
                    default, false, false, observedRealtimeS);
                return;
            }

            string sourceLabel = frame.inputSource ?? string.Empty;
            string originId = frame.trackingOriginId ?? string.Empty;
            if (!string.Equals(_motionTraceTrackedSourceLabels[sideIndex],
                    sourceLabel, StringComparison.Ordinal) ||
                !string.Equals(_motionTraceTrackedOriginIds[sideIndex],
                    originId, StringComparison.Ordinal))
            {
                ResetMotionTraceTrackingState(sideIndex, attachedSource);
                _motionTraceTrackedSourceEpochAvailable[sideIndex] = sourceEpochAvailable;
                _motionTraceTrackedSourceEpochs[sideIndex] = sourceEpoch;
                _motionTraceTrackedSourceLabels[sideIndex] = sourceLabel;
                _motionTraceTrackedOriginIds[sideIndex] = originId;
            }

            sample.trackedJointFrameAvailable = true;
            sample.trackedJointFrameFresh = provider.IsTypedPayloadValid(side) &&
                attachedSource.IsRunning;
            if (sample.trackedJointFrameFresh && sourceEpochAvailable)
            {
                sample.trackedJointSourceEpochAvailable = true;
                sample.trackedJointSourceEpoch = sourceEpoch;
            }
            if (sample.trackedJointFrameFresh &&
                attachedSource is ITrackedJointSequenceSource sequenceSource &&
                sequenceSource.TryGetSourceSequence(side, out long sourceSequence) &&
                sourceSequence >= 0)
            {
                sample.trackedJointSourceSequenceAvailable = true;
                sample.trackedJointSourceSequence = sourceSequence;
            }
            sample.trackedJointTimestampAvailable =
                TraceIsFinite(frame.timestamp) && frame.timestamp >= 0d;
            if (sample.trackedJointTimestampAvailable)
                sample.trackedJointTimestampS = frame.timestamp;
            sample.trackedJointTimestampClockDomain =
                "ITrackedJointSource monotonic seconds; source epoch is undeclared.";
            sample.trackedJointTrackingOriginId = originId;
            sample.trackedJointInputSource = sourceLabel;
            sample.trackedJointIsMirrored = frame.isMirrored;
            sample.trackedJointValidity26Available = true;
            sample.trackedJointValidity26 = (bool[])frame.jointValidity.Clone();
            sample.trackedJointValidityDenominator = MotionTraceJointCount;
            sample.trackedJointPoseFinite26 = new bool[MotionTraceJointCount];
            sample.trackedJointPositionsTrackingOriginSourceUnits =
                new float[MotionTraceJointCount * 3];
            sample.trackedJointRotationsTrackingOriginXyzw =
                new float[MotionTraceJointCount * 4];

            int validCount = 0;
            for (int i = 0; i < MotionTraceJointCount; i++)
            {
                if (frame.jointValidity[i])
                    validCount++;

                Pose jointPose = frame.jointPoses[i];
                if (!TraceIsFinite(jointPose.position) || !TraceIsFinite(jointPose.rotation))
                    continue;

                sample.trackedJointPoseFinite26[i] = true;
                int positionOffset = i * 3;
                sample.trackedJointPositionsTrackingOriginSourceUnits[positionOffset] =
                    jointPose.position.x;
                sample.trackedJointPositionsTrackingOriginSourceUnits[positionOffset + 1] =
                    jointPose.position.y;
                sample.trackedJointPositionsTrackingOriginSourceUnits[positionOffset + 2] =
                    jointPose.position.z;
                int rotationOffset = i * 4;
                sample.trackedJointRotationsTrackingOriginXyzw[rotationOffset] =
                    jointPose.rotation.x;
                sample.trackedJointRotationsTrackingOriginXyzw[rotationOffset + 1] =
                    jointPose.rotation.y;
                sample.trackedJointRotationsTrackingOriginXyzw[rotationOffset + 2] =
                    jointPose.rotation.z;
                sample.trackedJointRotationsTrackingOriginXyzw[rotationOffset + 3] =
                    jointPose.rotation.w;
            }

            sample.trackedJointValidCount26 = validCount;
            sample.trackedJointValidityRatio = validCount / (float)MotionTraceJointCount;
            CaptureTrackingRecoveryMetrics(sample, sideIndex, attachedSource,
                frame, true, sample.trackedJointFrameFresh, observedRealtimeS);
        }

        void CaptureWristPoseMetrics(MotionTraceSideFrame sample, SeatedHandSide side,
            AuthorizedHandInputSnapshot snapshot, bool routed)
        {
            bool appliedAvailable = TryGetAppliedWristPose(side,
                out Vector3 appliedPositionM, out Quaternion appliedRotation);
            sample.appliedWristReadbackAvailable = appliedAvailable;
            if (appliedAvailable)
            {
                sample.appliedWristPositionTrackingOriginM = TraceVector(appliedPositionM);
                sample.appliedWristRotationTrackingOriginXyzw = TraceQuaternion(appliedRotation);
            }

            bool declaredTrackingOriginSource = snapshot.Source == AuthorizedHandInputSource.Manual
                ? string.Equals(snapshot.SourceId, ManualSourceId, StringComparison.Ordinal)
                : snapshot.Source == AuthorizedHandInputSource.Replay &&
                  !string.IsNullOrEmpty(snapshot.SourceId) &&
                  snapshot.SourceId.StartsWith(MotionTraceReplaySourceIdPrefix, StringComparison.Ordinal);
            bool sameWristFrameAsControls = routed && snapshot.HasWrist &&
                snapshot.WristSource == snapshot.Source &&
                snapshot.WristEpoch == snapshot.Epoch &&
                snapshot.WristRevision == snapshot.Revision;
            if (declaredTrackingOriginSource && sameWristFrameAsControls)
                sample.wristTargetCoordinateFrame = "TRACKING_ORIGIN_LOCAL";

            if (!appliedAvailable || !declaredTrackingOriginSource || !sameWristFrameAsControls ||
                !TraceIsFinite(snapshot.WristPositionM) ||
                !TryNormalizeQuaternion(snapshot.WristRotationXyzw, out Quaternion targetRotation))
                return;

            Vector3 residual = appliedPositionM - snapshot.WristPositionM;
            float positionError = residual.magnitude;
            float rotationError = Quaternion.Angle(targetRotation, appliedRotation);
            if (!TraceIsFinite(residual) || !TraceIsFinite(positionError) ||
                !TraceIsFinite(rotationError))
                return;

            sample.wristPoseErrorAvailable = true;
            sample.wristPositionResidualTrackingOriginM = TraceVector(residual);
            sample.wristPositionErrorMagnitudeM = positionError;
            sample.wristRotationErrorDeg = rotationError;
            sample.wristPoseErrorDenominator = 1;
        }

        void CaptureTrackingRecoveryMetrics(MotionTraceSideFrame sample, int sideIndex,
            ITrackedJointSource source, HandTrackingFrame frame, bool frameAvailable,
            bool fresh, double observedRealtimeS)
        {
            sample.trackedJointSourceRunning = source != null && source.IsRunning;
            if (!frameAvailable || !TraceIsFinite(frame.validityWindow) ||
                frame.validityWindow <= 0d)
                return;

            sample.trackingRecoveryMetricAvailable = true;
            sample.trackedJointValidityWindowS = frame.validityWindow;
            double lastFreshS = _motionTraceLastFreshObservedRealtimeS[sideIndex];
            double lossDeadlineS = lastFreshS + frame.validityWindow;
            bool hasTimedOut = lastFreshS >= 0d && observedRealtimeS >= lossDeadlineS;
            bool hasFreshInput = fresh && sample.trackedJointSourceRunning;
            if (hasFreshInput)
            {
                if (hasTimedOut)
                {
                    if (!_motionTraceTrackingLossActive[sideIndex])
                        sample.trackingLossDetected = true;
                    sample.trackingRecoveryEvent = true;
                    sample.trackingRecoveryDurationObservedS =
                        Math.Max(0d, observedRealtimeS - lossDeadlineS);
                }
                else if (_motionTraceTrackingLossActive[sideIndex])
                {
                    sample.trackingRecoveryEvent = true;
                    sample.trackingRecoveryDurationObservedS = Math.Max(0d,
                        observedRealtimeS - _motionTraceTrackingLossStartedRealtimeS[sideIndex]);
                }

                _motionTraceTrackingLossActive[sideIndex] = false;
                _motionTraceTrackingLossStartedRealtimeS[sideIndex] = -1d;
                _motionTraceLastFreshObservedRealtimeS[sideIndex] = observedRealtimeS;
                return;
            }

            if (!hasTimedOut)
                return;
            if (!_motionTraceTrackingLossActive[sideIndex])
            {
                _motionTraceTrackingLossActive[sideIndex] = true;
                _motionTraceTrackingLossStartedRealtimeS[sideIndex] = lossDeadlineS;
                sample.trackingLossDetected = true;
            }
            sample.trackingLossActive = true;
            sample.trackingLossElapsedObservedS = Math.Max(0d,
                observedRealtimeS - _motionTraceTrackingLossStartedRealtimeS[sideIndex]);
        }

        void ResetMotionTraceTrackingState(int sideIndex, ITrackedJointSource source)
        {
            _motionTraceTrackedSourceIdentity[sideIndex] = source;
            _motionTraceTrackedSourceLabels[sideIndex] = string.Empty;
            _motionTraceTrackedOriginIds[sideIndex] = string.Empty;
            _motionTraceTrackedSourceEpochs[sideIndex] = 0;
            _motionTraceTrackedSourceEpochAvailable[sideIndex] = false;
            _motionTraceLastFreshObservedRealtimeS[sideIndex] = -1d;
            _motionTraceTrackingLossActive[sideIndex] = false;
            _motionTraceTrackingLossStartedRealtimeS[sideIndex] = -1d;
        }

        void CaptureBoneMotion(MotionTraceSideFrame sample, int sideIndex, SideRig rig)
        {
            int count = rig.Bones.Length;
            sample.boneLocalRotationsXyzw = new float[count * 4];
            sample.boneLocalPositionsUnityUnits = new float[count * 3];
            sample.boneWorldPositionsUnityUnits = new float[count * 3];
            sample.boneWristLocalPositionValid = new bool[count];
            sample.boneWristLocalPositionsUnityUnits = new float[count * 3];
            double targetSquares = 0d, nonTargetSquares = 0d;
            int targetCount = 0, nonTargetCount = 0;
            bool[] targetMask = _motionTraceTargetBoneMasks[sideIndex];
            bool[] expectedPositionMotionMask = _motionTraceExpectedPositionBoneMasks[sideIndex];
            Quaternion[] baseline = _motionTraceBaselineRotations[sideIndex];
            Vector3[] baselineWristLocalPositions = _motionTraceBaselineWristLocalPositions[sideIndex];
            bool[] baselineWristLocalPositionValid = _motionTraceBaselineWristLocalPositionValid[sideIndex];
            Vector3[] currentWristLocalPositions = new Vector3[count];
            Transform wristFrame = rig.Wrist != null ? rig.Wrist.transform : null;
            sample.boneWristLocalPositionsAvailable = wristFrame != null;

            for (int i = 0; i < count; i++)
            {
                Transform bone = rig.Bones[i].Transform;
                Quaternion rotation = bone.localRotation;
                Vector3 localPosition = bone.localPosition;
                Vector3 worldPosition = bone.position;
                int rotationOffset = i * 4;
                int positionOffset = i * 3;
                sample.boneLocalRotationsXyzw[rotationOffset] = rotation.x;
                sample.boneLocalRotationsXyzw[rotationOffset + 1] = rotation.y;
                sample.boneLocalRotationsXyzw[rotationOffset + 2] = rotation.z;
                sample.boneLocalRotationsXyzw[rotationOffset + 3] = rotation.w;
                sample.boneLocalPositionsUnityUnits[positionOffset] = localPosition.x;
                sample.boneLocalPositionsUnityUnits[positionOffset + 1] = localPosition.y;
                sample.boneLocalPositionsUnityUnits[positionOffset + 2] = localPosition.z;
                sample.boneWorldPositionsUnityUnits[positionOffset] = worldPosition.x;
                sample.boneWorldPositionsUnityUnits[positionOffset + 1] = worldPosition.y;
                sample.boneWorldPositionsUnityUnits[positionOffset + 2] = worldPosition.z;

                if (wristFrame != null && TraceIsFinite(worldPosition))
                {
                    Vector3 wristLocalPosition = wristFrame.InverseTransformPoint(worldPosition);
                    if (TraceIsFinite(wristLocalPosition))
                    {
                        currentWristLocalPositions[i] = wristLocalPosition;
                        sample.boneWristLocalPositionValid[i] = true;
                        sample.boneWristLocalPositionsUnityUnits[positionOffset] = wristLocalPosition.x;
                        sample.boneWristLocalPositionsUnityUnits[positionOffset + 1] = wristLocalPosition.y;
                        sample.boneWristLocalPositionsUnityUnits[positionOffset + 2] = wristLocalPosition.z;
                    }
                }

                float angle = Quaternion.Angle(baseline[i], rotation);
                if (!TraceIsFinite(angle)) continue;
                if (targetMask != null && i < targetMask.Length && targetMask[i])
                {
                    targetSquares += angle * angle;
                    targetCount++;
                }
                else
                {
                    nonTargetSquares += angle * angle;
                    nonTargetCount++;
                }
            }

            sample.targetBoneRotationDenominator = targetCount;
            sample.targetBoneRotationValid = targetCount > 0;
            sample.targetBoneRotationDeltaRmsDeg = targetCount > 0
                ? (float)Math.Sqrt(targetSquares / targetCount) : 0f;
            sample.nonTargetBoneRotationDenominator = nonTargetCount;
            sample.nonTargetBoneRotationValid = nonTargetCount > 0;
            sample.nonTargetBoneRotationDeltaRmsDeg = nonTargetCount > 0
                ? (float)Math.Sqrt(nonTargetSquares / nonTargetCount) : 0f;
            sample.nonTargetBonePositionDisplacementValid = TryComputeNonTargetBonePositionDisplacement(
                baselineWristLocalPositions, baselineWristLocalPositionValid,
                currentWristLocalPositions, sample.boneWristLocalPositionValid,
                expectedPositionMotionMask,
                out sample.nonTargetBonePositionDisplacementRmsUnityUnits,
                out sample.nonTargetBonePositionDisplacementDenominator);
        }

        static void CaptureAuthorizedSourceLaneControls(MotionTraceSideFrame sample,
            AuthorizedHandInputSnapshot snapshot, bool routed)
        {
            if (!routed || snapshot.Lanes == null)
                return;
            for (int i = 0; i < snapshot.Lanes.Length; i++)
            {
                var lane = snapshot.Lanes[i];
                if (!lane.Active || !lane.Routed || lane.Source != snapshot.Source ||
                    !string.Equals(lane.SourceId, snapshot.SourceId, StringComparison.Ordinal) ||
                    !HasTraceControlFrame(lane.Controls20))
                    continue;
                sample.sourceLane = lane.Source.ToString();
                sample.sourceLaneControls20 = TraceClone(lane.Controls20);
                sample.sourceLaneControls20Available = true;
                return;
            }
        }

        void CaptureFingertipIkMetrics(MotionTraceSideFrame sample,
            SeatedHandSide side, AuthorizedHandInputSnapshot snapshot, bool routed)
        {
            FingertipTargetLabBridge bridge = _host != null
                ? _host.GetComponent<FingertipTargetLabBridge>() : null;
            if (bridge == null && _host != null)
                bridge = _host.GetComponentInChildren<FingertipTargetLabBridge>(true);
            if (bridge == null)
            {
                sample.ikStatus = "IK_BRIDGE_NOT_FOUND";
                sample.fingertipActualReadbackStatus = "IK_BRIDGE_NOT_FOUND";
                return;
            }

            FingertipTargetLab lab = side == SeatedHandSide.Left
                ? bridge.Left : bridge.Right;
            if (lab == null)
            {
                sample.ikStatus = "IK_LAB_NOT_BOUND";
                sample.fingertipActualReadbackStatus = "IK_LAB_NOT_BOUND";
                return;
            }

            FingertipIkResult result = lab.LastResult;
            if (result == null)
            {
                sample.ikStatus = "NO_ACTIVE_TARGETS";
                sample.fingertipActualReadbackStatus = "NO_ACTIVE_TARGETS";
                return;
            }

            sample.ikResultAvailable = true;
            sample.fingertipSolverLiveEndpointCalibrationUsed =
                result.UsedLiveFingertipEndpointCalibration;
            sample.fingertipSolverLiveEndpointReadbackCount =
                result.LiveFingertipEndpointReadbackCount;
            sample.fingertipSolverUsedLiveIndexEndpointReadback =
                result.UsedLiveIndexEndpointReadback;
            var statuses = lab.LastStatuses;
            if (statuses == null || statuses.Count == 0)
            {
                sample.ikStatus = "IK_RESULT_WITHOUT_TARGET_STATUSES";
                sample.fingertipActualReadbackStatus = "IK_RESULT_WITHOUT_TARGET_STATUSES";
                return;
            }

            var ordered = new List<FingertipTargetStatus>(statuses.Count);
            for (int i = 0; i < statuses.Count; i++)
                ordered.Add(statuses[i]);
            ordered.Sort((a, b) =>
            {
                if (object.ReferenceEquals(a, b)) return 0;
                if (a == null) return 1;
                if (b == null) return -1;
                return a.Digit.CompareTo(b.Digit);
            });

            int count = ordered.Count;
            sample.fingertipTargetCount = count;
            var digits = new int[count];
            var targets = new float[count * 3];
            var solverPredicted = new float[count * 3];
            var actualAchieved = new float[count * 3];
            var actualResiduals = new float[count];
            var residuals = new float[count];
            var reached = new bool[count];
            var refusals = new string[count];
            bool targetPositionsFinite = true;
            bool solverPredictedFinite = true;
            bool actualReadbackFinite = true;
            bool residualsFinite = true;
            bool statusesValid = true;
            double residualSquares = 0d;
            double actualResidualSquares = 0d;
            float residualMax = 0f;
            float actualResidualMax = 0f;
            int reachedCount = 0;
            int refusalCount = 0;
            int unreachableCount = 0;
            int previousDigit = -1;

            for (int i = 0; i < count; i++)
            {
                FingertipTargetStatus status = ordered[i];
                if (status == null)
                {
                    statusesValid = false;
                    targetPositionsFinite = false;
                    residualsFinite = false;
                    continue;
                }

                digits[i] = status.Digit;
                if (status.Digit < 0 || status.Digit > 4 || status.Digit == previousDigit)
                    statusesValid = false;
                previousDigit = status.Digit;

                Vector3 target = status.TargetPosition;
                Vector3 solverTip = status.AchievedPosition;
                bool finiteTarget = IsTraceFinite(target);
                bool finiteSolverTip = IsTraceFinite(solverTip);
                bool finiteResidual = IsTraceFinite(status.ResidualM) &&
                    status.ResidualM >= 0f;
                targetPositionsFinite &= finiteTarget;
                solverPredictedFinite &= finiteSolverTip;
                residualsFinite &= finiteResidual;
                if (finiteTarget)
                {
                    int offset = i * 3;
                    targets[offset] = target.x;
                    targets[offset + 1] = target.y;
                    targets[offset + 2] = target.z;
                }
                if (finiteSolverTip)
                {
                    int offset = i * 3;
                    solverPredicted[offset] = solverTip.x;
                    solverPredicted[offset + 1] = solverTip.y;
                    solverPredicted[offset + 2] = solverTip.z;
                }

                if (!TryGetActualFingertipWorldPosition(side, status.Digit,
                    out Vector3 actualTip))
                {
                    actualReadbackFinite = false;
                    if (string.IsNullOrEmpty(sample.fingertipActualReadbackStatus) ||
                        sample.fingertipActualReadbackStatus == "NOT_CAPTURED")
                        sample.fingertipActualReadbackStatus =
                            "ACTUAL_TIP_MISSING_OR_NONFINITE_DIGIT_" + status.Digit;
                }
                else if (!IsTraceFinite(actualTip) || !finiteTarget)
                {
                    actualReadbackFinite = false;
                    sample.fingertipActualReadbackStatus =
                        "NONFINITE_ACTUAL_TIP_OR_TARGET_DIGIT_" + status.Digit;
                }
                else
                {
                    int offset = i * 3;
                    actualAchieved[offset] = actualTip.x;
                    actualAchieved[offset + 1] = actualTip.y;
                    actualAchieved[offset + 2] = actualTip.z;
                    float actualResidual = Vector3.Distance(target, actualTip);
                    if (!IsTraceFinite(actualResidual))
                    {
                        actualReadbackFinite = false;
                        sample.fingertipActualReadbackStatus =
                            "NONFINITE_ACTUAL_RESIDUAL_DIGIT_" + status.Digit;
                    }
                    else
                    {
                        actualResiduals[i] = actualResidual;
                        actualResidualSquares += (double)actualResidual * actualResidual;
                        actualResidualMax = Mathf.Max(actualResidualMax, actualResidual);
                    }
                }
                if (finiteResidual)
                {
                    residuals[i] = status.ResidualM;
                    residualSquares += (double)status.ResidualM * status.ResidualM;
                    residualMax = Mathf.Max(residualMax, status.ResidualM);
                }

                reached[i] = status.Reached;
                refusals[i] = status.Refusal ?? string.Empty;
                if (status.Reached) reachedCount++;
                if (!string.IsNullOrEmpty(status.Refusal))
                {
                    refusalCount++;
                    if (string.Equals(status.Refusal, "UNREACHABLE_TARGET",
                        StringComparison.Ordinal))
                        unreachableCount++;
                }
            }

            sample.ikReachedCount = reachedCount;
            sample.ikRefusalCount = refusalCount;
            sample.ikUnreachableCount = unreachableCount;
            sample.ikReachedRate = count > 0 ? (float)reachedCount / count : 0f;

            if (statusesValid)
            {
                sample.fingertipTargetDigits = digits;
                sample.fingertipReached = reached;
                sample.fingertipRefusals = refusals;
            }
            else
            {
                sample.ikStatus = "INVALID_IK_STATUS_ROWS";
            }

            if (statusesValid && targetPositionsFinite)
            {
                sample.fingertipTargetsAvailable = true;
                sample.fingertipTargetsWorldUnityUnits = targets;
            }
            else
            {
                if (statusesValid)
                    sample.ikStatus = "INVALID_IK_WORLD_POSITION";
            }

            if (statusesValid && solverPredictedFinite)
            {
                sample.fingertipSolverPredictedAvailable = true;
                sample.fingertipSolverPredictedAchievedWorldUnityUnits = solverPredicted;
            }

            if (statusesValid && residualsFinite)
            {
                sample.ikResidualAvailable = true;
                sample.ikResidualDenominator = count;
                sample.fingertipResidualSolverFrameM = residuals;
                sample.ikResidualRmsM = (float)Math.Sqrt(residualSquares / count);
                sample.ikResidualMaxM = residualMax;
            }
            else if (statusesValid)
            {
                sample.ikStatus = "INVALID_IK_RESIDUAL";
            }

            if (statusesValid && targetPositionsFinite && actualReadbackFinite)
            {
                sample.fingertipActualReadbackAvailable = true;
                sample.fingertipActualReadbackStatus = "OK";
                sample.fingertipActualAchievedWorldUnityUnits = actualAchieved;
                sample.fingertipActualResidualWorldUnityUnits = actualResiduals;
                sample.ikActualResidualAvailable = true;
                sample.ikActualResidualDenominator = count;
                sample.ikActualResidualRmsWorldUnityUnits =
                    (float)Math.Sqrt(actualResidualSquares / count);
                sample.ikActualResidualMaxWorldUnityUnits = actualResidualMax;
            }
            else if (statusesValid && string.IsNullOrEmpty(sample.fingertipActualReadbackStatus))
            {
                sample.fingertipActualReadbackStatus = "ACTUAL_READBACK_UNAVAILABLE";
            }
            else if (!statusesValid && sample.fingertipActualReadbackStatus == "NOT_CAPTURED")
            {
                sample.fingertipActualReadbackStatus = "INVALID_IK_STATUS_ROWS";
            }
            else if (statusesValid && sample.fingertipActualReadbackStatus == "NOT_CAPTURED")
            {
                sample.fingertipActualReadbackStatus = targetPositionsFinite
                    ? "ACTUAL_READBACK_UNAVAILABLE" : "INVALID_TARGET_POSITION";
            }

            bool expectedIkSource = routed &&
                snapshot.Source == AuthorizedHandInputSource.Manual &&
                string.Equals(snapshot.SourceId, FingertipTargetLabRunner.AuthorizedSourceId,
                    StringComparison.Ordinal);
            if (expectedIkSource && snapshot.Revision > 0)
            {
                // The runner owns this per-hand sequence; Host revision is
                // the serialized carrier for that source sequence here.
                sample.ikFrameSequenceAvailable = true;
                sample.ikFrameSequence = snapshot.Revision;
            }
            // Compare the provider-owned proposal without allocating its public defensive copy.
            sample.ikInputRouted = expectedIkSource &&
                sample.sourceLaneControls20Available &&
                TraceControlsMatch(result._controls, sample.sourceLaneControls20);

            if (string.IsNullOrEmpty(sample.ikStatus))
            {
                sample.ikStatus = result.AllReached ? "ALL_REACHED" :
                    unreachableCount > 0 ? "CONTAINS_UNREACHABLE_TARGET" :
                    refusalCount > 0 ? "CONTAINS_REFUSALS" : "PARTIAL_NOT_REACHED";
            }
        }

        static bool TraceControlsMatch(float[] expected, float[] actual)
        {
            if (!HasTraceControlFrame(expected) || !HasTraceControlFrame(actual))
                return false;
            for (int i = 0; i < MotionTraceChannelCount; i++)
            {
                if (!IsTraceFinite(expected[i]) || !IsTraceFinite(actual[i]) ||
                    Mathf.Abs(expected[i] - actual[i]) > 0.000001f)
                    return false;
            }
            return true;
        }

        static bool TryGetAcceptedInputObservedRealtime(
            AuthorizedHandInputSnapshot snapshot, out double acceptedObservedRealtimeS)
        {
            acceptedObservedRealtimeS = -1d;
            if (!snapshot.Active || snapshot.Source == AuthorizedHandInputSource.FinalOutput)
                return false;

            AuthorizedHandInputLaneSnapshot[] lanes = snapshot.Lanes;
            for (int i = 0; i < lanes.Length; i++)
            {
                AuthorizedHandInputLaneSnapshot lane = lanes[i];
                if (!lane.Active || lane.Source != snapshot.Source ||
                    lane.Epoch != snapshot.Epoch || lane.Revision != snapshot.Revision ||
                    !string.Equals(lane.SourceId, snapshot.SourceId, StringComparison.Ordinal) ||
                    !TraceIsFinite(lane.AcceptedObservedRealtimeS) ||
                    lane.AcceptedObservedRealtimeS < 0d)
                    continue;

                acceptedObservedRealtimeS = lane.AcceptedObservedRealtimeS;
                return true;
            }
            return false;
        }

        static bool HasActualBoneReadback(MotionTraceSideFrame sample, SideRig rig)
        {
            if (sample == null || rig == null || rig.Bones == null || rig.Bones.Length == 0 ||
                sample.boneLocalRotationsXyzw == null ||
                sample.boneLocalRotationsXyzw.Length != rig.Bones.Length * 4 ||
                sample.boneWorldPositionsUnityUnits == null ||
                sample.boneWorldPositionsUnityUnits.Length != rig.Bones.Length * 3)
                return false;

            for (int i = 0; i < sample.boneLocalRotationsXyzw.Length; i++)
                if (!TraceIsFinite(sample.boneLocalRotationsXyzw[i]))
                    return false;
            for (int i = 0; i < sample.boneWorldPositionsUnityUnits.Length; i++)
                if (!TraceIsFinite(sample.boneWorldPositionsUnityUnits[i]))
                    return false;
            return true;
        }

        void CaptureAcceptedInputToBoneReadbackLatency(
            MotionTraceSideFrame sample, int sideIndex,
            AuthorizedHandInputSnapshot snapshot, bool routed,
            float[] composed, float[] applied)
        {
            if (sample == null || !routed || !sample.acceptedInputObservedRealtimeAvailable ||
                !sample.actualBoneReadbackAvailable || !TraceControlsMatch(composed, applied))
                return;

            double readbackRealtimeS = sample.actualBoneReadbackObservedRealtimeS;
            double latencyS = readbackRealtimeS - sample.acceptedInputObservedRealtimeS;
            if (!TraceIsFinite(readbackRealtimeS) || !TraceIsFinite(latencyS) || latencyS < 0d)
                return;

            string sourceId = snapshot.SourceId ?? string.Empty;
            bool alreadyCounted = _motionTraceLatencyKeyAvailable[sideIndex] &&
                _motionTraceLatencySource[sideIndex] == snapshot.Source &&
                string.Equals(_motionTraceLatencySourceId[sideIndex] ?? string.Empty,
                    sourceId, StringComparison.Ordinal) &&
                _motionTraceLatencyEpoch[sideIndex] == snapshot.Epoch &&
                _motionTraceLatencyRevision[sideIndex] == snapshot.Revision;
            if (alreadyCounted)
                return;

            sample.acceptedInputToActualBoneReadbackLatencyValid = true;
            sample.acceptedInputToActualBoneReadbackLatencyDenominator = 1;
            sample.acceptedInputToActualBoneReadbackLatencyS = latencyS;
            _motionTraceLatencyKeyAvailable[sideIndex] = true;
            _motionTraceLatencySource[sideIndex] = snapshot.Source;
            _motionTraceLatencySourceId[sideIndex] = sourceId;
            _motionTraceLatencyEpoch[sideIndex] = snapshot.Epoch;
            _motionTraceLatencyRevision[sideIndex] = snapshot.Revision;
        }

        static bool IsTraceFinite(Vector3 value) =>
            IsTraceFinite(value.x) && IsTraceFinite(value.y) && IsTraceFinite(value.z);

        static bool IsTraceFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        bool TryGetActualFingertipWorldPosition(SeatedHandSide side, int digit,
            out Vector3 worldPosition)
        {
            worldPosition = Vector3.zero;
            if (!TrySideIndex(side, out int sideIndex) ||
                digit < 0 || digit > 4)
                return false;

            SideRig rig = _sides[sideIndex];
            if (rig == null || rig.Bones == null)
                return false;

            string segment;
            switch (digit)
            {
                case 0: segment = "thumb_03.R_end"; break;
                case 1: segment = "index_03.R_end"; break;
                case 2: segment = "middle_03.R_end"; break;
                case 3: segment = "ring_03.R_end"; break;
                case 4: segment = "pinky_03.R_end"; break;
                default: return false;
            }

            for (int i = 0; i < rig.Bones.Length; i++)
            {
                BoneRef bone = rig.Bones[i];
                if (bone == null || bone.Transform == null ||
                    !ElenaNativeRigProfile.MatchesBone(bone.Name, segment))
                    continue;
                worldPosition = bone.Transform.position;
                return IsTraceFinite(worldPosition);
            }
            return false;
        }

        MotionTraceBundle BuildMotionTraceBundle()
        {
            var metadata = new MotionTraceSideMetadata[2];
            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                SideRig rig = _sides[sideIndex];
                var paths = new string[rig.Bones.Length];
                var targets = new List<string>();
                var expectedPositionMotionTargets = new List<string>();
                var crossTalkTargets = new List<string>();
                var bindings = new List<MotionTraceControlBinding>();
                bool[] targetMask = _motionTraceTargetBoneMasks[sideIndex];
                bool[] expectedPositionMotionMask = _motionTraceExpectedPositionBoneMasks[sideIndex];
                bool[] crossTalkMask = _motionTraceCrossTalkBoneMasks[sideIndex];
                for (int i = 0; i < rig.Bones.Length; i++)
                {
                    paths[i] = rig.Bones[i].Path;
                    if (targetMask != null && i < targetMask.Length && targetMask[i])
                        targets.Add(rig.Bones[i].Path);
                    if (expectedPositionMotionMask != null &&
                        i < expectedPositionMotionMask.Length && expectedPositionMotionMask[i])
                        expectedPositionMotionTargets.Add(rig.Bones[i].Path);
                    if (crossTalkMask != null && i < crossTalkMask.Length && crossTalkMask[i])
                        crossTalkTargets.Add(rig.Bones[i].Path);
                }
                if (rig.Driver.nativeProfile != null && rig.Driver.nativeProfile.bindings != null)
                {
                    for (int i = 0; i < rig.Driver.nativeProfile.bindings.Length; i++)
                    {
                        var binding = rig.Driver.nativeProfile.bindings[i];
                        if (binding == null) continue;
                        bindings.Add(new MotionTraceControlBinding
                        {
                            control = binding.control,
                            bonePath = binding.bonePath,
                            centered = binding.centered,
                            influence = binding.influence,
                        });
                    }
                }
                metadata[sideIndex] = new MotionTraceSideMetadata
                {
                    side = sideIndex == 0 ? "Left" : "Right",
                    bonePaths = paths,
                    targetBonePaths = targets.ToArray(),
                    expectedPositionMotionBonePaths = expectedPositionMotionTargets.ToArray(),
                    bilateralCrossTalkBonePaths = crossTalkTargets.ToArray(),
                    controlBindings = bindings.ToArray(),
                    boneCount = paths.Length,
                    baselineRouteAvailable = true,
                    baselineRouteSource = _motionTraceBaselineSources[sideIndex].ToString(),
                    baselineRouteSourceId = _motionTraceBaselineSourceIds[sideIndex] ?? string.Empty,
                    baselineRouteEpoch = _motionTraceBaselineEpochs[sideIndex],
                    baselineRouteRevision = _motionTraceBaselineRevisions[sideIndex],
                    baselineAppliedControls20Available = HasTraceControlFrame(
                        _motionTraceBaselineControls[sideIndex]),
                    baselineAppliedControls20 = TraceClone(
                        _motionTraceBaselineControls[sideIndex]),
                    baselineBoneLocalRotationsAvailable = _motionTraceBaselineRotations[sideIndex] != null &&
                        _motionTraceBaselineRotations[sideIndex].Length == paths.Length,
                    baselineBoneLocalRotationCoordinateFrame =
                        "Each bone Transform.localRotation relative to its parent; XYZW",
                    baselineBoneLocalRotationsXyzw = TraceQuaternionArray(
                        _motionTraceBaselineRotations[sideIndex]),
                    boneWristLocalPositionCoordinateFrame = rig.Wrist != null
                        ? "FirstPersonWrist.transform-local; Unity units; each frame relative to that side's current wrist root"
                        : "UNAVAILABLE: FirstPersonWrist transform is not bound",
                    baselineBoneWristLocalPositionValid =
                        (bool[])_motionTraceBaselineWristLocalPositionValid[sideIndex].Clone(),
                    baselineBoneWristLocalPositionsUnityUnits = TraceVectorArray(
                        _motionTraceBaselineWristLocalPositions[sideIndex],
                        _motionTraceBaselineWristLocalPositionValid[sideIndex]),
                };
            }

            return new MotionTraceBundle
            {
                schema = "neuralife.anatomical-hand.motion-trace.v3",
                evidenceGrade = "SOFTWARE_ELENA_SCENE",
                interpretationLimit = "Software scene trace; not optical-device, human, patient, or clinical measurement.",
                trialId = _motionTraceTrialId,
                targetedSide = _motionTraceTargetSideIndex == 0 ? "Left" : "Right",
                targetedControlChannel = _motionTraceTargetControlChannel,
                frameLimit = Mathf.Clamp(motionTraceFrameLimit, 1, MaxMotionTraceFrameLimit),
                capturedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                observationClock = "Time.realtimeSinceStartupAsDouble; seconds from Unity process start",
                sourceClockRule = "Router source timestamps and raw tracked-frame timestamps are retained verbatim in their undeclared source clock domains and are never subtracted from Unity time. acceptedInputObservedRealtimeS and actualBoneReadbackObservedRealtimeS both use Time.realtimeSinceStartupAsDouble from this Unity process; their difference measures in-process accepted-input-to-actual-bone-readback latency only.",
                coordinateAndUnitRule = "Raw tracked joints are tracking-origin-local values; ITrackedJointSource does not declare position units, so values are preserved without conversion. Bone rotations are local XYZW quaternions; bone positions use Unity units; accepted wrist positions use the snapshot metres field. Fingertip targets, solver predictions, actual Elena tip positions, and measured target-to-tip residuals use Unity world coordinates in Unity units with no metres conversion inferred. Solver residuals use the provider's solver bind frame and metres per its API contract. Applied wrist readback is ControllerHandPair tracking-origin-local; wrist error is emitted only for the anatomical lab MANUAL source or its hashed Replay source with matching wrist/control source, epoch, and revision.",
                measurementLayer = "XRHandsPoseProvider.GetFrame / IsTypedPayloadValid for optional pre-retarget joint input, plus VirtualHandHost authorized snapshot / HandInputRouter source-lane controls / HandRigDriver.LastControls and actual Elena Transform readback, sampled in LateUpdate; solver prediction comes from FingertipTargetLab.LastStatuses, while actual fingertip readback comes from the bound Elena *_03 tip-bone Transforms.",
                metricDefinitions = new[]
                {
                    "trackedJointValidityRatio: count(trackedJointValidity26 == true) / 26; denominator = official joint IDs 1..26 (Wrist through LittleTip); unit = dimensionless fraction; source = XRHandsPoseProvider.GetFrame before retarget; trackedJointFrameFresh separately reports the provider typed-payload freshness flag.",
                    "trackedJointSourceEpoch: optional non-negative value from ITrackedJointEpochSource, recorded only with a fresh accepted frame; route epoch/revision remain separate.",
                    "trackedJointSourceSequence: optional non-negative per-side value from ITrackedJointSequenceSource, recorded only with a fresh accepted frame; it identifies raw tracking frames and is unavailable when the source does not provide it.",
                    "sourceSequenceAvailable/sourceSequence refer to the authorized ingress route; routed revision is not substituted for a source-owned sequence.",
                    "trackingRecoveryDurationObservedS: for the same source object/input label/tracking origin, unit = seconds; elapsed Time.realtimeSinceStartupAsDouble from the last fresh frame observation plus its validityWindow to the next fresh typed frame. A source epoch change during an active loss keeps the timer; source object/label/origin changes reset it. Denominator = recovery episodes; polling resolution is bounded by frameDeltaS.",
                    "trackedJointPositionsTrackingOriginSourceUnits and trackedJointRotationsTrackingOriginXyzw: 26 pre-retarget poses per hand, index 0 = official ID 1; positions are tracking-origin-local with units undeclared by ITrackedJointSource and preserved without conversion; rotations are raw XYZW quaternions; trackedJointPoseFinite26 marks numerically serializable poses.",
                    "controlErrorRmsNormalized: RMS(composedControls20 - appliedControls20) on an authorized routed frame; denominator = finite paired channels, maximum 20; Router-to-Driver boundary.",
                    "sourceLaneControls20: 20 controls submitted on the selected authorized source lane when exposed; this is the preferred Replay payload. Legacy or unauthorised-provider frames may omit it.",
                    "fingertipTargetCount/fingertipTargetDigits/fingertipTargetsWorldUnityUnits/fingertipSolverPredictedAchievedWorldUnityUnits: active target rows for digits 0=thumb, 1=index, 2=middle, 3=ring, 4=little, sorted by digit; flattened XYZ arrays contain three Unity world-coordinate Unity-unit values per row; denominator = target status rows, maximum 5; targets and solver predictions come from FingertipTargetLab.LastStatuses and are sampled in LateUpdate.",
                    "fingertipSolverLiveEndpointCalibrationUsed/fingertipSolverLiveEndpointReadbackCount: provenance for per-solve baseline offsets read from actual Elena *_03.R_end transforms; the offsets anchor model tip positions but candidate motion remains solver FK prediction. fingertipSolverUsedLiveIndexEndpointReadback records the live index endpoint used by the thumb-opposition model.",
                    "fingertipActualAchievedWorldUnityUnits: actual positions of the bound Elena thumb_03.R_end/index_03.R_end/middle_03.R_end/ring_03.R_end/pinky_03.R_end Transform origins in Unity world coordinates and Unity units; index-aligned with fingertipTargetDigits; source = the existing AHRL bone bindings; measurement layer = actual rig Transform readback in LateUpdate. fingertipActualReadbackAvailable/status reports whether all target rows have finite matching end-marker bones.",
                    "fingertipResidualSolverFrameM/fingertipReached/fingertipRefusals: values align by index with the sorted fingertipTargetDigits rows; solver residual is one Euclidean target distance per active digit, in metres per the IK provider's solver bind-frame contract; denominator = finite residual rows per hand and frame, maximum 5; source = accepted FingertipTargetLab.LastStatuses.",
                    "fingertipActualResidualWorldUnityUnits and ikActualResidualRmsWorldUnityUnits/ikActualResidualMaxWorldUnityUnits: Euclidean distance from each target world position to its actual Elena tip-bone Transform position; unit = Unity units; denominator = ikActualResidualDenominator finite target/tip pairs per hand and frame, maximum 5; measurement layer = actual Elena rig Transform readback in LateUpdate. No actual-reached threshold is inferred.",
                    "Legacy fingertipTargetsWorldM and fingertipResidualWorldM schema-v1 aliases remain empty; use the explicitly unit-labelled fields above.",
                    "ikResidualRmsM/ikResidualMaxM: RMS and maximum of fingertipResidualSolverFrameM; unit = metres; denominator = ikResidualDenominator finite target residuals per hand and frame, maximum 5; these are solver predictions, distinct from actual world-space residuals.",
                    "ikReachedCount/ikRefusalCount/ikUnreachableCount/ikReachedRate: solver-status denominator = active IK status rows (ikReachedRate = reached count / row count); refusalCount counts non-empty refusal codes; unreachableCount counts only UNREACHABLE_TARGET; source = FingertipTargetLab.LastStatuses. These fields do not assert that the actual Elena tip reached the target.",
                    "ikInputRouted: true only when the current authorized frame is routed MANUAL from sourceId fingertip-target-lab and all 20 source-lane controls match the current result.Controls within 1e-6 normalized units; this proves proposal consumption at the Host/Router source lane, not human or optical measurement.",
                    "ikFrameSequenceAvailable/ikFrameSequence: per-hand sequence allocated by FingertipTargetLabRunner and carried in that authorized frame's revision; it resets on a new authorization epoch and may have gaps after refused submissions. It is not a raw tracking-source sequence. sourceSequenceAvailable/sourceSequence remain reserved for explicitly source-owned ingress sequences.",
                    "manualSynergyDecodedControls20: the accepted MANUAL source-lane 20-vector while the lab's MANUAL_SYNERGY provenance is active; unit = normalized [0,1] controls; basis rank, coefficients, and basis SHA are recorded alongside it; pre-composition source input.",
                    "manualSynergyOutputErrorRmsNormalized: RMS(manualSynergyDecodedControls20 - appliedControls20); unit = normalized control fraction; denominator = finite paired channels, maximum 20; source = decoded authorized MANUAL lane; measurement layer = source-lane to HandRigDriver output, only for the lab's active manual synergy source.",
                    "wristPositionErrorMagnitudeM: magnitude of appliedWristPositionTrackingOriginM - wristPositionM; unit = metres in the ControllerHandPair tracking-origin-local frame; denominator = one pose per valid frame, aggregated over valid same-source/same-epoch/same-revision frames; source = accepted anatomical lab MANUAL or hashed Replay wrist frame; measurement layer = Host snapshot to actual FirstPersonWrist Transform.",
                    "wristRotationErrorDeg: Quaternion.Angle(wristRotationXyzw, appliedWristRotationTrackingOriginXyzw); unit = degrees; denominator = one pose per valid frame, aggregated over valid same-source/same-epoch/same-revision frames; source and measurement layer match wristPositionErrorMagnitudeM.",
                    "controlSlewRateRmsNormalizedPerSecond: in the 20-channel normalized control space, RMS(frame-to-frame applied control difference / observed frame delta seconds); unit = normalized control/s; denominator = finite paired channels, maximum 20; measurement layer = Driver output. Legacy schema-v1 controlJitterRmsNormalizedPerSecond mirrors this rate and is not a jitter value.",
                    "controlJitterProxyRmsNormalizedPerSecond2: in the 20-channel normalized control space, RMS of 2*(current control rate - previous control rate)/(current frame delta + previous frame delta); unit = normalized control/s^2; denominator = finite paired rates, maximum 20, requiring three consecutive frames in the same routed source epoch; measurement layer = Driver output. This discrete smoothness proxy does not isolate frequency-domain tremor.",
                    "targetBoneRotationDeltaRmsDeg: RMS geodesic local rotation change from trace-start baseline for bones directly bound to the selected channel; denominator = directly bound bones; actual rig readback.",
                    "nonTargetBoneRotationDeltaRmsDeg: RMS geodesic local rotation change from trace-start baseline for bones not directly bound to the selected channel; denominator = unbound bones; actual rig readback.",
                    "Trace-start baselineAppliedControls20 (20 normalized [0,1] control fractions) and baselineBoneLocalRotationsXyzw plus baseline route source/sourceId/epoch/revision are recorded in side metadata so control deviation, rotation RMS, and gated opposite-hand bone cross-talk can be independently recomputed.",
                    "expectedPositionMotionBonePaths: direct target binding bones plus every descendant bone path in the bound rig hierarchy; exported separately because ancestor articulation moves descendant bone origins as part of the target chain.",
                    "nonTargetBonePositionDisplacementRmsUnityUnits: per-bone-origin Euclidean displacement RMS from the trace-start baseline after expressing each actual bone position in that side's current FirstPersonWrist.transform-local frame; unit = Unity units (no metres conversion inferred); denominator = finite baseline/current position pairs outside expectedPositionMotionBonePaths, maximum = that side's boneCount; target-side target-chain paths are excluded and opposite-side paths are all non-target for a unilateral trial; baseline, hierarchy paths, masks and per-frame positions are exported for recomputation; measurement layer = actual Elena Transform readback.",
                    "boneWristLocalOriginLinearVelocityRmsUnityUnitsPerSecond: RMS magnitude of (current - previous) actual bone-origin position / observedRealtimeS interval after expressing both positions in FirstPersonWrist.transform-local coordinates; unit = Unity units/s; denominator = finite, valid matching-bone position pairs per side and frame, maximum = boneCount; measured from actual Elena Transform readback. This is wrist-relative linear motion of bone origins, not angular joint velocity.",
                    "boneWristLocalOriginLinearAccelerationRmsUnityUnitsPerSecond2: RMS magnitude of 2*(current interval bone-origin velocity - previous interval velocity)/(previous frame interval + current frame interval); unit = Unity units/s^2; denominator = finite, valid matching-bone position triplets per side and frame, maximum = boneCount; intervals use observedRealtimeS midpoint spacing and wrist-local actual Elena Transform positions. This is wrist-relative linear acceleration, not angular joint acceleration.",
                    "boneLocalAngularVelocityRmsDegreesPerSecond: RMS magnitude of the shortest-arc relative quaternion rotation vector q_current * inverse(q_previous) divided by observedRealtimeS interval; unit = degrees/s; denominator = finite, non-zero matching-bone quaternion pairs per side and frame, maximum = boneCount; each Transform.localRotation is relative to its parent and the delta vector is expressed in that parent-local basis; source = actual Elena Transform readback.",
                    "boneLocalAngularAccelerationRmsDegreesPerSecondSquared: RMS magnitude of the difference between successive parent-local angular-velocity vectors divided by the interval between their sample midpoints; unit = degrees/s^2; denominator = finite, non-zero matching-bone quaternion triplets per side and frame, maximum = boneCount; observedRealtimeS handles nonuniform intervals; source = actual Elena Transform.localRotation readback.",
                    "oppositeHandControlDeviationRmsNormalized: RMS opposite-hand applied controls from trace-start baseline; denominator = finite channels, maximum 20; bilateral output.",
                    "oppositeHandBoneCrossTalkRotationRmsDeg: RMS Quaternion.Angle from trace-start baseline for the opposite-side paths listed in bilateralCrossTalkBonePaths (mapped to the selected control; all bones for whole-hand trials); unit = degrees in each bone's local rotation frame; denominator = finite mapped bones; actual rig Transform readback. Valid only while the target side has a newer routed MANUAL/REPLAY revision in its original epoch and the opposite side remains at its exact routed source/epoch/revision baseline.",
                    "acceptedInputToActualBoneReadbackLatencyS: actualBoneReadbackObservedRealtimeS - acceptedInputObservedRealtimeS; unit = seconds on the Unity process monotonic clock; denominator = one event per newly observed (source, sourceId, epoch, revision), with the trace-start route excluded; valid only for an exact routed source-lane identity, matching composed and HandRigDriver 20-control vectors within 1e-6, and finite actual Elena bone Transform readback. The start is same-process input acceptance (Router admission for software lanes, typed-frame acceptance for tracked input), and the end is the time immediately after actual local bone rotations are read back. This is not physical sensor-capture-to-display latency.",
                    "replayTimingSamples.submissionLatenessS: max(0, submitObservedRealtimeS - scheduledRealtimeS); unit = seconds on Time.realtimeSinceStartupAsDouble; denominator = attempted replay frames; source = replay scheduler and Host submission boundary.",
                    "replayTimingSamples.bilateralRouteLatenessS: max(0, bilateralRouteObservedRealtimeS - scheduledRealtimeS); unit = seconds on the same Unity-process monotonic clock; denominator = frames confirmed routed for both hands; source = authorized Host/Router snapshots. This is schedule-to-route deviation, not device or human input latency.",
                },
                unavailableMetrics = new[]
                {
                    "The required ITrackedJointSource contract has no source sequence; trackedJointSourceSequenceAvailable stays false unless the optional sequenced-source contract is implemented. The authorized ingress sourceSequence fields also remain unavailable in the current snapshot, and Router revision is never substituted.",
                    "Fingertip solver fields remain unavailable without a bound FingertipTargetLabBridge/lab/result; actual-tip fields additionally require a bound finite Elena *_03.R_end Transform. Invalid rows are withheld from numeric arrays and marked in ikStatus or fingertipActualReadbackStatus.",
                    "Opposite-hand bone cross-talk is unavailable outside a one-sided routed MANUAL/REPLAY trial with an unchanged opposite-side source, epoch, and revision.",
                    "Physical sensor-capture-to-app latency is unavailable because ITrackedJointSource does not declare a timestamp clock domain shared with Unity; acceptedInputToActualBoneReadbackLatencyS begins at same-process typed-frame acceptance and must not be interpreted as device latency.",
                    "Wrist pose residuals are unavailable for other wrist sources until their coordinate frame and units are declared.",
                    "Frequency-domain hand tremor is not measured; the control jitter proxy is a discrete second-difference smoothness indicator only.",
                },
                sides = metadata,
                frames = _motionTraceFrames.ToArray(),
                replayTimingSamples = _motionTraceReplayTimingSamples.ToArray(),
            };
        }

        void DrawMotionTraceControls()
        {
            _motionTracePanelExpanded = GUILayout.Toggle(_motionTracePanelExpanded,
                _motionTraceRecording ? "MOTION TRACE • RECORDING" : "Motion quality trace",
                "Button");
            if (!_motionTracePanelExpanded)
                return;

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("Start before the motion. Change only the declared side/target, then stop to export.");
            GUILayout.Label("Frame cap: " + Mathf.Clamp(motionTraceFrameLimit, 1, MaxMotionTraceFrameLimit).ToString(CultureInfo.InvariantCulture));
            _motionTraceTrialId = GUILayout.TextField(_motionTraceTrialId, 64);
            _motionTraceTargetSideIndex = GUILayout.Toolbar(_motionTraceTargetSideIndex,
                new[] { "LEFT TARGET", "RIGHT TARGET" });
            GUILayout.BeginHorizontal();
            bool wholeHand = _motionTraceTargetControlChannel < 0;
            wholeHand = GUILayout.Toggle(wholeHand, "Whole hand / synergy", "Button");
            if (wholeHand)
                _motionTraceTargetControlChannel = -1;
            else
            {
                if (_motionTraceTargetControlChannel < 0) _motionTraceTargetControlChannel = 0;
                GUILayout.Label("Channel " + _motionTraceTargetControlChannel, GUILayout.Width(90f));
                _motionTraceTargetControlChannel = Mathf.Clamp(Mathf.RoundToInt(
                    GUILayout.HorizontalSlider(_motionTraceTargetControlChannel, 0f, 19f)), 0, 19);
            }
            GUILayout.EndHorizontal();

            if (!_motionTraceRecording)
            {
                if (GUILayout.Button("Start bilateral frame recording"))
                {
                    SeatedHandSide side = _motionTraceTargetSideIndex == 0
                        ? SeatedHandSide.Left : SeatedHandSide.Right;
                    if (!TryBeginMotionTrace(_motionTraceTrialId, side,
                        _motionTraceTargetControlChannel, out string error))
                        _motionTraceStatus = error;
                }
            }
            else
            {
                GUILayout.Label("Frames: " + _motionTraceFrames.Count.ToString(CultureInfo.InvariantCulture));
                if (GUILayout.Button("Stop and export hashed trace"))
                {
                    if (!TryEndMotionTrace(out _, out _, out string error))
                        _motionTraceStatus = error;
                }
            }
            if (!string.IsNullOrEmpty(_motionTraceStatus))
                GUILayout.Label(_motionTraceStatus, GUI.skin.box);
            if (!string.IsNullOrEmpty(_motionTraceLastPath))
                GUILayout.Label("Last trace SHA256: " + _motionTraceLastSha256);
            DrawMotionTraceReplayControls();
            GUILayout.EndVertical();
        }

        void DrawReadOnlyMotionTraceControls()
        {
            _motionTracePanelExpanded = GUILayout.Toggle(_motionTracePanelExpanded,
                _motionTraceRecording ? "IK MOTION TRACE • RECORDING" : "IK motion trace",
                "Button");
            if (!_motionTracePanelExpanded)
                return;

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("Read-only sampling. Start only after both hands have routed IK targets.");
            GUILayout.Label("Frame cap: " + Mathf.Clamp(motionTraceFrameLimit, 1,
                MaxMotionTraceFrameLimit).ToString(CultureInfo.InvariantCulture));
            _motionTraceTrialId = GUILayout.TextField(_motionTraceTrialId, 64);
            _motionTraceTargetSideIndex = GUILayout.Toolbar(_motionTraceTargetSideIndex,
                new[] { "LEFT TARGET", "RIGHT TARGET" });
            _motionTraceTargetControlChannel = -1;

            if (!_motionTraceRecording)
            {
                if (GUILayout.Button("Start bilateral IK trace"))
                {
                    SeatedHandSide side = _motionTraceTargetSideIndex == 0
                        ? SeatedHandSide.Left : SeatedHandSide.Right;
                    if (!TryBeginMotionTrace(_motionTraceTrialId, side, -1,
                        out string error))
                        _motionTraceStatus = error;
                }
            }
            else
            {
                GUILayout.Label("Frames: " + _motionTraceFrames.Count.ToString(
                    CultureInfo.InvariantCulture));
                if (GUILayout.Button("Stop and export hashed IK trace"))
                {
                    if (!TryEndMotionTrace(out _, out _, out string error))
                        _motionTraceStatus = error;
                }
            }
            if (!string.IsNullOrEmpty(_motionTraceStatus))
                GUILayout.Label(_motionTraceStatus, GUI.skin.box);
            if (!string.IsNullOrEmpty(_motionTraceLastPath))
                GUILayout.Label("Last trace SHA256: " + _motionTraceLastSha256);
            GUILayout.EndVertical();
        }

        public static bool TryComputeControlError(float[] target, float[] actual,
            float[] errorByChannel, out float rms, out int denominator)
        {
            rms = 0f;
            denominator = 0;
            if (!HasTraceControlFrame(target) || !HasTraceControlFrame(actual) ||
                (errorByChannel != null && errorByChannel.Length != MotionTraceChannelCount))
                return false;

            double squares = 0d;
            for (int channel = 0; channel < MotionTraceChannelCount; channel++)
            {
                float difference = target[channel] - actual[channel];
                if (!TraceIsFinite(difference)) continue;
                if (errorByChannel != null) errorByChannel[channel] = difference;
                squares += difference * difference;
                denominator++;
            }
            if (denominator == 0) return false;
            rms = (float)Math.Sqrt(squares / denominator);
            return TraceIsFinite(rms);
        }

        public static bool TryComputeNonTargetBonePositionDisplacement(
            Vector3[] baselinePositionsWristLocalUnityUnits,
            bool[] baselineValid,
            Vector3[] currentPositionsWristLocalUnityUnits,
            bool[] currentValid,
            bool[] targetBoneMask,
            out float rmsDisplacementUnityUnits,
            out int denominator)
        {
            rmsDisplacementUnityUnits = 0f;
            denominator = 0;
            int count = baselinePositionsWristLocalUnityUnits != null
                ? baselinePositionsWristLocalUnityUnits.Length : -1;
            if (count <= 0 || baselineValid == null || baselineValid.Length != count ||
                currentPositionsWristLocalUnityUnits == null || currentPositionsWristLocalUnityUnits.Length != count ||
                currentValid == null || currentValid.Length != count ||
                targetBoneMask == null || targetBoneMask.Length != count)
                return false;

            double squaredDisplacementTotal = 0d;
            for (int i = 0; i < count; i++)
            {
                if (targetBoneMask[i] || !baselineValid[i] || !currentValid[i])
                    continue;
                Vector3 baseline = baselinePositionsWristLocalUnityUnits[i];
                Vector3 current = currentPositionsWristLocalUnityUnits[i];
                if (!TraceIsFinite(baseline) || !TraceIsFinite(current))
                    continue;
                Vector3 delta = current - baseline;
                if (!TraceIsFinite(delta))
                    continue;
                double squaredDistance = (double)delta.x * delta.x +
                    (double)delta.y * delta.y + (double)delta.z * delta.z;
                if (double.IsNaN(squaredDistance) || double.IsInfinity(squaredDistance))
                    continue;
                squaredDisplacementTotal += squaredDistance;
                if (double.IsNaN(squaredDisplacementTotal) || double.IsInfinity(squaredDisplacementTotal))
                    return false;
                denominator++;
            }

            if (denominator == 0)
                return false;
            rmsDisplacementUnityUnits = (float)Math.Sqrt(squaredDisplacementTotal / denominator);
            return TraceIsFinite(rmsDisplacementUnityUnits);
        }

        public static bool TryComputeBoneOriginLinearVelocity(
            float[] previousPositionsWristLocalUnityUnits,
            bool[] previousValid,
            float[] currentPositionsWristLocalUnityUnits,
            bool[] currentValid,
            double deltaSeconds,
            out float rmsUnityUnitsPerSecond,
            out int denominator)
        {
            rmsUnityUnitsPerSecond = 0f;
            denominator = 0;
            int count = previousValid != null ? previousValid.Length : -1;
            if (count <= 0 || previousPositionsWristLocalUnityUnits == null ||
                previousPositionsWristLocalUnityUnits.Length != count * 3 ||
                currentPositionsWristLocalUnityUnits == null ||
                currentPositionsWristLocalUnityUnits.Length != count * 3 ||
                currentValid == null || currentValid.Length != count ||
                double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) ||
                deltaSeconds <= 0d)
                return false;

            double squaredSpeedTotal = 0d;
            for (int bone = 0; bone < count; bone++)
            {
                if (!previousValid[bone] || !currentValid[bone])
                    continue;
                int offset = bone * 3;
                float previousX = previousPositionsWristLocalUnityUnits[offset];
                float previousY = previousPositionsWristLocalUnityUnits[offset + 1];
                float previousZ = previousPositionsWristLocalUnityUnits[offset + 2];
                float currentX = currentPositionsWristLocalUnityUnits[offset];
                float currentY = currentPositionsWristLocalUnityUnits[offset + 1];
                float currentZ = currentPositionsWristLocalUnityUnits[offset + 2];
                if (!TraceIsFinite(previousX) || !TraceIsFinite(previousY) ||
                    !TraceIsFinite(previousZ) || !TraceIsFinite(currentX) ||
                    !TraceIsFinite(currentY) || !TraceIsFinite(currentZ))
                    continue;

                double velocityX = ((double)currentX - previousX) / deltaSeconds;
                double velocityY = ((double)currentY - previousY) / deltaSeconds;
                double velocityZ = ((double)currentZ - previousZ) / deltaSeconds;
                double squaredSpeed = velocityX * velocityX +
                    velocityY * velocityY + velocityZ * velocityZ;
                if (double.IsNaN(squaredSpeed) || double.IsInfinity(squaredSpeed))
                    continue;
                squaredSpeedTotal += squaredSpeed;
                if (double.IsNaN(squaredSpeedTotal) || double.IsInfinity(squaredSpeedTotal))
                    return false;
                denominator++;
            }

            if (denominator == 0)
                return false;
            rmsUnityUnitsPerSecond =
                (float)Math.Sqrt(squaredSpeedTotal / denominator);
            return TraceIsFinite(rmsUnityUnitsPerSecond);
        }

        public static bool TryComputeBoneOriginLinearAcceleration(
            float[] previousPreviousPositionsWristLocalUnityUnits,
            bool[] previousPreviousValid,
            float[] previousPositionsWristLocalUnityUnits,
            bool[] previousValid,
            float[] currentPositionsWristLocalUnityUnits,
            bool[] currentValid,
            double previousDeltaSeconds,
            double currentDeltaSeconds,
            out float rmsUnityUnitsPerSecondSquared,
            out int denominator)
        {
            rmsUnityUnitsPerSecondSquared = 0f;
            denominator = 0;
            int count = previousPreviousValid != null
                ? previousPreviousValid.Length : -1;
            if (count <= 0 || previousPreviousPositionsWristLocalUnityUnits == null ||
                previousPreviousPositionsWristLocalUnityUnits.Length != count * 3 ||
                previousPositionsWristLocalUnityUnits == null ||
                previousPositionsWristLocalUnityUnits.Length != count * 3 ||
                currentPositionsWristLocalUnityUnits == null ||
                currentPositionsWristLocalUnityUnits.Length != count * 3 ||
                previousValid == null || previousValid.Length != count ||
                currentValid == null || currentValid.Length != count ||
                double.IsNaN(previousDeltaSeconds) || double.IsInfinity(previousDeltaSeconds) ||
                previousDeltaSeconds <= 0d || double.IsNaN(currentDeltaSeconds) ||
                double.IsInfinity(currentDeltaSeconds) || currentDeltaSeconds <= 0d)
                return false;

            double intervalBetweenVelocityMidpoints =
                previousDeltaSeconds + currentDeltaSeconds;
            if (double.IsNaN(intervalBetweenVelocityMidpoints) ||
                double.IsInfinity(intervalBetweenVelocityMidpoints) ||
                intervalBetweenVelocityMidpoints <= 0d)
                return false;

            double squaredAccelerationTotal = 0d;
            for (int bone = 0; bone < count; bone++)
            {
                if (!previousPreviousValid[bone] || !previousValid[bone] ||
                    !currentValid[bone])
                    continue;
                int offset = bone * 3;
                float previousPreviousX = previousPreviousPositionsWristLocalUnityUnits[offset];
                float previousPreviousY = previousPreviousPositionsWristLocalUnityUnits[offset + 1];
                float previousPreviousZ = previousPreviousPositionsWristLocalUnityUnits[offset + 2];
                float previousX = previousPositionsWristLocalUnityUnits[offset];
                float previousY = previousPositionsWristLocalUnityUnits[offset + 1];
                float previousZ = previousPositionsWristLocalUnityUnits[offset + 2];
                float currentX = currentPositionsWristLocalUnityUnits[offset];
                float currentY = currentPositionsWristLocalUnityUnits[offset + 1];
                float currentZ = currentPositionsWristLocalUnityUnits[offset + 2];
                if (!TraceIsFinite(previousPreviousX) || !TraceIsFinite(previousPreviousY) ||
                    !TraceIsFinite(previousPreviousZ) || !TraceIsFinite(previousX) ||
                    !TraceIsFinite(previousY) || !TraceIsFinite(previousZ) ||
                    !TraceIsFinite(currentX) || !TraceIsFinite(currentY) ||
                    !TraceIsFinite(currentZ))
                    continue;

                double previousVelocityX = ((double)previousX - previousPreviousX) /
                    previousDeltaSeconds;
                double previousVelocityY = ((double)previousY - previousPreviousY) /
                    previousDeltaSeconds;
                double previousVelocityZ = ((double)previousZ - previousPreviousZ) /
                    previousDeltaSeconds;
                double currentVelocityX = ((double)currentX - previousX) /
                    currentDeltaSeconds;
                double currentVelocityY = ((double)currentY - previousY) /
                    currentDeltaSeconds;
                double currentVelocityZ = ((double)currentZ - previousZ) /
                    currentDeltaSeconds;
                double scale = 2d / intervalBetweenVelocityMidpoints;
                double accelerationX = (currentVelocityX - previousVelocityX) * scale;
                double accelerationY = (currentVelocityY - previousVelocityY) * scale;
                double accelerationZ = (currentVelocityZ - previousVelocityZ) * scale;
                double squaredAcceleration = accelerationX * accelerationX +
                    accelerationY * accelerationY + accelerationZ * accelerationZ;
                if (double.IsNaN(squaredAcceleration) ||
                    double.IsInfinity(squaredAcceleration))
                    continue;
                squaredAccelerationTotal += squaredAcceleration;
                if (double.IsNaN(squaredAccelerationTotal) ||
                    double.IsInfinity(squaredAccelerationTotal))
                    return false;
                denominator++;
            }

            if (denominator == 0)
                return false;
            rmsUnityUnitsPerSecondSquared =
                (float)Math.Sqrt(squaredAccelerationTotal / denominator);
            return TraceIsFinite(rmsUnityUnitsPerSecondSquared);
        }

        public static bool TryComputeBoneLocalAngularVelocity(
            float[] previousRotationsXyzw,
            float[] currentRotationsXyzw,
            double deltaSeconds,
            out float rmsDegreesPerSecond,
            out int denominator)
        {
            rmsDegreesPerSecond = 0f;
            denominator = 0;
            int valueCount = previousRotationsXyzw != null
                ? previousRotationsXyzw.Length : -1;
            if (valueCount <= 0 || valueCount % 4 != 0 ||
                currentRotationsXyzw == null || currentRotationsXyzw.Length != valueCount ||
                double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) ||
                deltaSeconds <= 0d)
                return false;

            int boneCount = valueCount / 4;
            double squaredVelocityTotal = 0d;
            for (int bone = 0; bone < boneCount; bone++)
            {
                int offset = bone * 4;
                if (!TryComputeBoneLocalAngularVelocityVector(
                        previousRotationsXyzw, currentRotationsXyzw, offset,
                        deltaSeconds, out double velocityX, out double velocityY,
                        out double velocityZ))
                    continue;

                double squaredVelocity = velocityX * velocityX +
                    velocityY * velocityY + velocityZ * velocityZ;
                if (double.IsNaN(squaredVelocity) || double.IsInfinity(squaredVelocity))
                    continue;
                squaredVelocityTotal += squaredVelocity;
                if (double.IsNaN(squaredVelocityTotal) ||
                    double.IsInfinity(squaredVelocityTotal))
                    return false;
                denominator++;
            }

            if (denominator == 0)
                return false;
            rmsDegreesPerSecond = (float)Math.Sqrt(squaredVelocityTotal / denominator);
            return TraceIsFinite(rmsDegreesPerSecond);
        }

        public static bool TryComputeBoneLocalAngularAcceleration(
            float[] previousPreviousRotationsXyzw,
            float[] previousRotationsXyzw,
            float[] currentRotationsXyzw,
            double previousDeltaSeconds,
            double currentDeltaSeconds,
            out float rmsDegreesPerSecondSquared,
            out int denominator)
        {
            rmsDegreesPerSecondSquared = 0f;
            denominator = 0;
            int valueCount = previousPreviousRotationsXyzw != null
                ? previousPreviousRotationsXyzw.Length : -1;
            if (valueCount <= 0 || valueCount % 4 != 0 ||
                previousRotationsXyzw == null || previousRotationsXyzw.Length != valueCount ||
                currentRotationsXyzw == null || currentRotationsXyzw.Length != valueCount ||
                double.IsNaN(previousDeltaSeconds) || double.IsInfinity(previousDeltaSeconds) ||
                previousDeltaSeconds <= 0d || double.IsNaN(currentDeltaSeconds) ||
                double.IsInfinity(currentDeltaSeconds) || currentDeltaSeconds <= 0d)
                return false;

            double intervalBetweenVelocityMidpoints =
                previousDeltaSeconds + currentDeltaSeconds;
            if (double.IsNaN(intervalBetweenVelocityMidpoints) ||
                double.IsInfinity(intervalBetweenVelocityMidpoints) ||
                intervalBetweenVelocityMidpoints <= 0d)
                return false;

            int boneCount = valueCount / 4;
            double scale = 2d / intervalBetweenVelocityMidpoints;
            double squaredAccelerationTotal = 0d;
            for (int bone = 0; bone < boneCount; bone++)
            {
                int offset = bone * 4;
                if (!TryComputeBoneLocalAngularVelocityVector(
                        previousPreviousRotationsXyzw, previousRotationsXyzw, offset,
                        previousDeltaSeconds, out double previousVelocityX,
                        out double previousVelocityY, out double previousVelocityZ) ||
                    !TryComputeBoneLocalAngularVelocityVector(
                        previousRotationsXyzw, currentRotationsXyzw, offset,
                        currentDeltaSeconds, out double currentVelocityX,
                        out double currentVelocityY, out double currentVelocityZ))
                    continue;

                double accelerationX = (currentVelocityX - previousVelocityX) * scale;
                double accelerationY = (currentVelocityY - previousVelocityY) * scale;
                double accelerationZ = (currentVelocityZ - previousVelocityZ) * scale;
                double squaredAcceleration = accelerationX * accelerationX +
                    accelerationY * accelerationY + accelerationZ * accelerationZ;
                if (double.IsNaN(squaredAcceleration) ||
                    double.IsInfinity(squaredAcceleration))
                    continue;
                squaredAccelerationTotal += squaredAcceleration;
                if (double.IsNaN(squaredAccelerationTotal) ||
                    double.IsInfinity(squaredAccelerationTotal))
                    return false;
                denominator++;
            }

            if (denominator == 0)
                return false;
            rmsDegreesPerSecondSquared =
                (float)Math.Sqrt(squaredAccelerationTotal / denominator);
            return TraceIsFinite(rmsDegreesPerSecondSquared);
        }

        static bool TryComputeBoneLocalAngularVelocityVector(
            float[] previousRotationsXyzw,
            float[] currentRotationsXyzw,
            int offset,
            double deltaSeconds,
            out double velocityX,
            out double velocityY,
            out double velocityZ)
        {
            velocityX = velocityY = velocityZ = 0d;
            if (previousRotationsXyzw == null || currentRotationsXyzw == null ||
                offset < 0 || offset + 3 >= previousRotationsXyzw.Length ||
                offset + 3 >= currentRotationsXyzw.Length ||
                double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) ||
                deltaSeconds <= 0d ||
                !TryReadTraceQuaternion(previousRotationsXyzw, offset,
                    out double previousX, out double previousY,
                    out double previousZ, out double previousW) ||
                !TryReadTraceQuaternion(currentRotationsXyzw, offset,
                    out double currentX, out double currentY,
                    out double currentZ, out double currentW))
                return false;

            double deltaX = -currentW * previousX + currentX * previousW -
                currentY * previousZ + currentZ * previousY;
            double deltaY = -currentW * previousY + currentX * previousZ +
                currentY * previousW - currentZ * previousX;
            double deltaZ = -currentW * previousZ - currentX * previousY +
                currentY * previousX + currentZ * previousW;
            double deltaW = currentW * previousW + currentX * previousX +
                currentY * previousY + currentZ * previousZ;
            double deltaNormSquared = deltaX * deltaX + deltaY * deltaY +
                deltaZ * deltaZ + deltaW * deltaW;
            if (double.IsNaN(deltaNormSquared) || double.IsInfinity(deltaNormSquared) ||
                deltaNormSquared <= 1e-24d)
                return false;
            double inverseDeltaNorm = 1d / Math.Sqrt(deltaNormSquared);
            deltaX *= inverseDeltaNorm;
            deltaY *= inverseDeltaNorm;
            deltaZ *= inverseDeltaNorm;
            deltaW *= inverseDeltaNorm;
            if (deltaW < 0d)
            {
                deltaX = -deltaX;
                deltaY = -deltaY;
                deltaZ = -deltaZ;
                deltaW = -deltaW;
            }

            double axisMagnitudeSquared = deltaX * deltaX +
                deltaY * deltaY + deltaZ * deltaZ;
            if (double.IsNaN(axisMagnitudeSquared) ||
                double.IsInfinity(axisMagnitudeSquared))
                return false;
            if (axisMagnitudeSquared <= 1e-24d)
                return true;

            double axisMagnitude = Math.Sqrt(axisMagnitudeSquared);
            double inverseAxisMagnitude = 1d / axisMagnitude;
            double shortestArcW = Math.Min(1d, Math.Max(0d, deltaW));
            double angleRadians = 2d * Math.Atan2(axisMagnitude, shortestArcW);
            double degreesPerSecond = angleRadians * (180d / Math.PI) / deltaSeconds;
            velocityX = deltaX * inverseAxisMagnitude * degreesPerSecond;
            velocityY = deltaY * inverseAxisMagnitude * degreesPerSecond;
            velocityZ = deltaZ * inverseAxisMagnitude * degreesPerSecond;
            return !double.IsNaN(velocityX) && !double.IsInfinity(velocityX) &&
                !double.IsNaN(velocityY) && !double.IsInfinity(velocityY) &&
                !double.IsNaN(velocityZ) && !double.IsInfinity(velocityZ);
        }

        static bool TryReadTraceQuaternion(float[] rotationsXyzw, int offset,
            out double x, out double y, out double z, out double w)
        {
            x = y = z = w = 0d;
            if (rotationsXyzw == null || offset < 0 || offset + 3 >= rotationsXyzw.Length)
                return false;

            float qx = rotationsXyzw[offset];
            float qy = rotationsXyzw[offset + 1];
            float qz = rotationsXyzw[offset + 2];
            float qw = rotationsXyzw[offset + 3];
            if (!TraceIsFinite(qx) || !TraceIsFinite(qy) ||
                !TraceIsFinite(qz) || !TraceIsFinite(qw))
                return false;

            double normSquared = (double)qx * qx + (double)qy * qy +
                (double)qz * qz + (double)qw * qw;
            if (double.IsNaN(normSquared) || double.IsInfinity(normSquared) ||
                normSquared <= 1e-12d)
                return false;
            double inverseNorm = 1d / Math.Sqrt(normSquared);
            x = qx * inverseNorm;
            y = qy * inverseNorm;
            z = qz * inverseNorm;
            w = qw * inverseNorm;
            return true;
        }

        public static bool TryComputeControlRate(float[] previous, float[] current,
            double deltaSeconds, float[] rateByChannel, bool[] validByChannel,
            out float rmsPerSecond, out int denominator)
        {
            rmsPerSecond = 0f;
            denominator = 0;
            if (!HasTraceControlFrame(previous) || !HasTraceControlFrame(current) ||
                rateByChannel == null || rateByChannel.Length != MotionTraceChannelCount ||
                validByChannel == null || validByChannel.Length != MotionTraceChannelCount ||
                double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) || deltaSeconds <= 0d)
                return false;

            Array.Clear(rateByChannel, 0, rateByChannel.Length);
            Array.Clear(validByChannel, 0, validByChannel.Length);
            double squares = 0d;
            for (int channel = 0; channel < MotionTraceChannelCount; channel++)
            {
                double rate = (current[channel] - previous[channel]) / deltaSeconds;
                if (double.IsNaN(rate) || double.IsInfinity(rate)) continue;
                rateByChannel[channel] = (float)rate;
                if (!TraceIsFinite(rateByChannel[channel])) continue;
                validByChannel[channel] = true;
                squares += rate * rate;
                denominator++;
            }
            if (denominator == 0) return false;
            rmsPerSecond = (float)Math.Sqrt(squares / denominator);
            return TraceIsFinite(rmsPerSecond);
        }

        public static bool TryComputeControlJitterProxy(float[] previousRate,
            bool[] previousRateValid, double previousDeltaSeconds,
            float[] currentRate, bool[] currentRateValid, double currentDeltaSeconds,
            out float rmsPerSecondSquared, out int denominator)
        {
            rmsPerSecondSquared = 0f;
            denominator = 0;
            if (previousRate == null || previousRate.Length != MotionTraceChannelCount ||
                previousRateValid == null || previousRateValid.Length != MotionTraceChannelCount ||
                currentRate == null || currentRate.Length != MotionTraceChannelCount ||
                currentRateValid == null || currentRateValid.Length != MotionTraceChannelCount ||
                double.IsNaN(previousDeltaSeconds) || double.IsInfinity(previousDeltaSeconds) ||
                previousDeltaSeconds <= 0d || double.IsNaN(currentDeltaSeconds) ||
                double.IsInfinity(currentDeltaSeconds) || currentDeltaSeconds <= 0d)
                return false;

            double intervalBetweenRateMidpoints = previousDeltaSeconds + currentDeltaSeconds;
            if (double.IsNaN(intervalBetweenRateMidpoints) ||
                double.IsInfinity(intervalBetweenRateMidpoints) ||
                intervalBetweenRateMidpoints <= 0d)
                return false;

            double squares = 0d;
            for (int channel = 0; channel < MotionTraceChannelCount; channel++)
            {
                if (!previousRateValid[channel] || !currentRateValid[channel] ||
                    !TraceIsFinite(previousRate[channel]) || !TraceIsFinite(currentRate[channel]))
                    continue;

                double acceleration = 2d * (currentRate[channel] - previousRate[channel]) /
                    intervalBetweenRateMidpoints;
                if (double.IsNaN(acceleration) || double.IsInfinity(acceleration))
                    continue;
                squares += acceleration * acceleration;
                denominator++;
            }

            if (denominator == 0) return false;
            rmsPerSecondSquared = (float)Math.Sqrt(squares / denominator);
            return TraceIsFinite(rmsPerSecondSquared);
        }

        [Obsolete("This legacy helper computes control slew rate, not jitter. Use TryComputeControlRate.")]
        public static bool TryComputeControlJitter(float[] previous, float[] current,
            double deltaSeconds, out float rmsPerSecond, out int denominator)
        {
            return TryComputeControlRate(previous, current, deltaSeconds,
                new float[MotionTraceChannelCount], new bool[MotionTraceChannelCount],
                out rmsPerSecond, out denominator);
        }

        bool TraceFail(string message, out string error)
        {
            error = message;
            _motionTraceStatus = message;
            return false;
        }

        static void BuildTargetBoneMask(SideRig rig, int targetChannel, bool[] mask)
        {
            if (targetChannel < 0)
            {
                for (int i = 0; i < mask.Length; i++) mask[i] = true;
                return;
            }
            if (rig.Driver.nativeProfile == null || rig.Driver.nativeProfile.bindings == null)
                return;
            for (int bindingIndex = 0; bindingIndex < rig.Driver.nativeProfile.bindings.Length; bindingIndex++)
            {
                var binding = rig.Driver.nativeProfile.bindings[bindingIndex];
                if (binding == null || binding.control != targetChannel)
                    continue;
                for (int boneIndex = 0; boneIndex < rig.Bones.Length; boneIndex++)
                    if (string.Equals(rig.Bones[boneIndex].Path, binding.bonePath, StringComparison.Ordinal))
                        mask[boneIndex] = true;
            }
        }

        static void BuildExpectedPositionMotionBoneMask(
            SideRig rig, bool[] directTargetMask, bool[] expectedMotionMask)
        {
            if (rig.Bones == null || directTargetMask == null || expectedMotionMask == null)
                return;

            int count = Math.Min(rig.Bones.Length,
                Math.Min(directTargetMask.Length, expectedMotionMask.Length));
            for (int rootIndex = 0; rootIndex < count; rootIndex++)
            {
                if (!directTargetMask[rootIndex] || rig.Bones[rootIndex] == null)
                    continue;

                string rootPath = rig.Bones[rootIndex].Path;
                if (string.IsNullOrEmpty(rootPath))
                    continue;

                for (int boneIndex = 0; boneIndex < count; boneIndex++)
                {
                    if (rig.Bones[boneIndex] == null)
                        continue;

                    string path = rig.Bones[boneIndex].Path;
                    if (string.Equals(path, rootPath, StringComparison.Ordinal) ||
                        (path != null && path.Length > rootPath.Length &&
                         path.StartsWith(rootPath, StringComparison.Ordinal) &&
                         path[rootPath.Length] == '/'))
                        expectedMotionMask[boneIndex] = true;
                }
            }
        }

        static bool ContainsTrue(bool[] values)
        {
            if (values == null) return false;
            for (int i = 0; i < values.Length; i++)
                if (values[i]) return true;
            return false;
        }

        static bool HasTraceControlFrame(float[] values) =>
            values != null && values.Length == MotionTraceChannelCount;

        static float[] TraceClone(float[] values) =>
            values == null ? Array.Empty<float>() : (float[])values.Clone();

        static float[] TraceVector(Vector3 value) => new[] { value.x, value.y, value.z };

        static float[] TraceVectorArray(Vector3[] values, bool[] valid)
        {
            if (values == null || valid == null || values.Length != valid.Length)
                return Array.Empty<float>();
            var flattened = new float[values.Length * 3];
            for (int i = 0; i < values.Length; i++)
            {
                if (!valid[i] || !TraceIsFinite(values[i]))
                    continue;
                int offset = i * 3;
                flattened[offset] = values[i].x;
                flattened[offset + 1] = values[i].y;
                flattened[offset + 2] = values[i].z;
            }
            return flattened;
        }

        static float[] TraceQuaternion(Quaternion value) =>
            new[] { value.x, value.y, value.z, value.w };

        static float[] TraceQuaternionArray(Quaternion[] values)
        {
            if (values == null) return Array.Empty<float>();
            var flattened = new float[values.Length * 4];
            for (int i = 0; i < values.Length; i++)
            {
                Quaternion value = values[i];
                int offset = i * 4;
                flattened[offset] = value.x;
                flattened[offset + 1] = value.y;
                flattened[offset + 2] = value.z;
                flattened[offset + 3] = value.w;
            }
            return flattened;
        }

        static bool TraceIsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static bool TraceIsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        static bool TraceIsFinite(Vector3 value) =>
            TraceIsFinite(value.x) && TraceIsFinite(value.y) && TraceIsFinite(value.z);

        static bool TraceIsFinite(Quaternion value) =>
            TraceIsFinite(value.x) && TraceIsFinite(value.y) &&
            TraceIsFinite(value.z) && TraceIsFinite(value.w);

        static string SafeTraceFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "trial";
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (Array.IndexOf(invalid, chars[i]) >= 0 || char.IsWhiteSpace(chars[i])) chars[i] = '-';
            return new string(chars);
        }

        static string TraceFileSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                var builder = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return builder.ToString();
            }
        }
    }
}
