using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    public sealed partial class AnatomicalHandResponseLab
    {
        const string MotionTraceReplaySourceIdPrefix = "neuralife-motion-trace-replay-";
        const float MotionTraceReplayStartControlTolerance = 0.03f;

        string _motionTraceReplayPath = string.Empty;
        string _motionTraceReplayExpectedSha256 = string.Empty;
        string _motionTraceReplayStatus = string.Empty;
        string _motionTraceReplaySourceId = string.Empty;
        MotionTraceBundle _motionTraceReplayBundle;
        AuthorizedHandInputGrant _motionTraceReplayGrant;
        readonly long[] _motionTraceReplayEpochs = new long[2];
        bool _motionTraceReplayActive;
        bool _motionTraceReplayAwaitingRoute;
        int _motionTraceReplayNextFrameIndex;
        int _motionTraceReplayRouteWaitFrames;
        long _motionTraceReplayExpectedRevision;
        double _motionTraceReplayTimestampOffsetS;
        double _motionTraceReplayMaxSubmissionLatenessS;
        double _motionTraceReplayMaxBilateralRouteLatenessS;
        readonly List<MotionTraceReplayTimingSample> _motionTraceReplayTimingSamples =
            new List<MotionTraceReplayTimingSample>();
        MotionTraceReplayTimingSample _motionTraceReplayPendingTimingSample;

        public bool IsMotionTraceReplayActive => _motionTraceReplayActive;
        public int MotionTraceReplayFrameIndex => _motionTraceReplayNextFrameIndex;
        public int MotionTraceReplayFrameCount => _motionTraceReplayBundle?.frames?.Length ?? 0;
        public string MotionTraceReplayStatus => _motionTraceReplayStatus;
        public int MotionTraceReplayTimingSampleCount => _motionTraceReplayTimingSamples.Count;
        public double MotionTraceReplayMaxSubmissionLatenessS =>
            _motionTraceReplayMaxSubmissionLatenessS;
        public double MotionTraceReplayMaxBilateralRouteLatenessS =>
            _motionTraceReplayMaxBilateralRouteLatenessS;

        /// <summary>
        /// Replays the applied bilateral control vectors from a hashed software
        /// trace through the existing Host/Router Replay lane. It never writes
        /// Elena transforms directly.
        /// </summary>
        public bool TryBeginMotionTraceReplay(string jsonPath, string expectedSha256,
            out string error)
        {
            error = string.Empty;
            if (_motionTraceReplayActive)
                return ReplayFail("A motion trace replay is already active.", out error);
            if (readOnlyObserver)
                return ReplayFail("Replay is unavailable in read-only observer mode.", out error);
            if (!_ready || !_host || !_host.inputRouter || !_host.inputRouter.isActiveAndEnabled)
                return ReplayFail("The existing Host and Router must be ready and enabled.", out error);
            if (_host.AttachedTrackedSource != null)
                return ReplayFail("Replay is refused while a tracked source owns the Host.", out error);
            if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath))
                return ReplayFail("Select an existing motion trace JSON file.", out error);
            if (!IsTraceSha256(expectedSha256))
                return ReplayFail("Replay requires the expected 64-character SHA256.", out error);

            MotionTraceBundle bundle;
            try
            {
                string actualSha256 = TraceFileSha256(jsonPath);
                if (!string.Equals(actualSha256, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    return ReplayFail("The selected JSON SHA256 does not match the expected value.", out error);
                bundle = JsonUtility.FromJson<MotionTraceBundle>(File.ReadAllText(jsonPath));
            }
            catch (Exception exception)
            {
                return ReplayFail("Could not read the hashed motion trace: " + exception.Message, out error);
            }

            if (!ValidateMotionTraceReplayBundle(bundle, out string validationError))
                return ReplayFail(validationError, out error);

            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
                SideRig rig = _sides[sideIndex];
                float[] startControls = sideIndex == 0
                    ? bundle.frames[0].left.appliedControls20
                    : bundle.frames[0].right.appliedControls20;
                if (rig == null || !rig.Driver)
                    return ReplayFail("The " + side + " Elena Driver is unavailable for replay.", out error);
                if (!ReplayStartControlsMatch(startControls, rig.Driver.LastControls, out string startError))
                    return ReplayFail("Restore the " + side + " rig to the trace's first applied 20-control state before replay. " + startError, out error);
            }

            double previousReplayTimestampS = -1d;
            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
                if (!_host.TryGetAuthorizedInputSnapshot(side, out var snapshot))
                    return ReplayFail("Could not inspect the " + side + " input lanes.", out error);

                long previousReplayEpoch = 0;
                var lanes = snapshot.Lanes;
                if (lanes != null)
                {
                    for (int laneIndex = 0; laneIndex < lanes.Length; laneIndex++)
                    {
                        var lane = lanes[laneIndex];
                        if (lane.Source == AuthorizedHandInputSource.Replay)
                        {
                            previousReplayEpoch = Math.Max(previousReplayEpoch, lane.Epoch);
                            previousReplayTimestampS = Math.Max(previousReplayTimestampS, lane.TimestampS);
                        }
                        if (!lane.Active)
                            continue;

                        switch (lane.Source)
                        {
                            case AuthorizedHandInputSource.Manual:
                                if (_grant == null || _grant.Source != AuthorizedHandInputSource.Manual ||
                                    !string.Equals(lane.SourceId, ManualSourceId, StringComparison.Ordinal))
                                    return ReplayFail("Replay is refused while another MANUAL producer is active on " + side + ".", out error);
                                break;
                            case AuthorizedHandInputSource.Replay:
                                return ReplayFail("Replay is refused while another REPLAY lane is active on " + side + ".", out error);
                            case AuthorizedHandInputSource.Device:
                            case AuthorizedHandInputSource.Inference:
                            case AuthorizedHandInputSource.Assistance:
                                return ReplayFail("Replay is refused while " + lane.Source + " is active on " + side + ".", out error);
                        }
                    }
                }

                if (previousReplayEpoch == long.MaxValue)
                    return ReplayFail("The previous Replay epoch is exhausted on " + side + ".", out error);
                _motionTraceReplayEpochs[sideIndex] = Math.Max(1L, previousReplayEpoch + 1L);
            }

            double firstElapsedS = bundle.frames[0].elapsedRealtimeS;
            double firstTimestampS = Math.Max(Time.realtimeSinceStartupAsDouble,
                previousReplayTimestampS + 0.001d);
            double replayTimestampOffsetS = firstTimestampS - firstElapsedS;
            double priorMappedTimestampS = -1d;
            for (int i = 0; i < bundle.frames.Length; i++)
            {
                double mappedTimestampS = replayTimestampOffsetS + bundle.frames[i].elapsedRealtimeS;
                if (!IsFiniteReplayTime(mappedTimestampS) || mappedTimestampS < 0d ||
                    mappedTimestampS <= priorMappedTimestampS)
                    return ReplayFail("The replay clock could not be rebased to finite, monotonic timestamps.", out error);
                priorMappedTimestampS = mappedTimestampS;
            }

            string sourceId = MotionTraceReplaySourceIdPrefix + Guid.NewGuid().ToString("N");
            if (!_host.TryAuthorizeSoftwareInput(AuthorizedHandInputSource.Replay,
                    sourceId, out var replayGrant, out var decision))
                return ReplayFail("REPLAY authorization refused (" + decision.Refusal + "): " + decision.Detail, out error);

            if (_grant != null)
            {
                if (!_host.RevokeAuthorizedInput(_grant))
                {
                    _host.RevokeAuthorizedInput(replayGrant);
                    return ReplayFail("Could not safely relinquish this lab's MANUAL lane for replay.", out error);
                }
                _grant = null;
                _epoch++;
                _revision[0] = _revision[1] = 0;
                _acceptedControls[0] = _acceptedControls[1] = null;
                _acceptedRevision[0] = _acceptedRevision[1] = 0;
                _acceptedHasWrist[0] = _acceptedHasWrist[1] = false;
                ResetAcceptedManualInput();
            }

            _motionTraceReplayTimestampOffsetS = replayTimestampOffsetS;
            _motionTraceReplayTimingSamples.Clear();
            _motionTraceReplayPendingTimingSample = null;
            _motionTraceReplayMaxSubmissionLatenessS = 0d;
            _motionTraceReplayMaxBilateralRouteLatenessS = 0d;

            _motionTraceReplayPath = jsonPath;
            _motionTraceReplayExpectedSha256 = expectedSha256.Trim();
            _motionTraceReplayBundle = bundle;
            _motionTraceReplaySourceId = sourceId;
            _motionTraceReplayGrant = replayGrant;
            _motionTraceReplayNextFrameIndex = 0;
            _motionTraceReplayExpectedRevision = 0;
            _motionTraceReplayAwaitingRoute = false;
            _motionTraceReplayRouteWaitFrames = 0;
            _motionTraceReplayActive = true;
            _motionTraceReplayStatus = "Replay authorized; advancing one sample after both hands confirm the previous route.";
            _status = "MANUAL input is paused while the hashed trace is replayed through Host / Router.";
            return true;
        }

        /// <summary>Stops replay and ends its two routed lanes through the Host.</summary>
        public bool TryStopMotionTraceReplay(out string error)
        {
            error = string.Empty;
            if (!_motionTraceReplayActive && _motionTraceReplayGrant == null)
                return ReplayFail("No motion trace replay is active.", out error);
            StopMotionTraceReplayCore(false, "Replay stopped by request.");
            return true;
        }

        void TickMotionTraceReplay()
        {
            if (!_motionTraceReplayActive)
                return;
            if (!_host || !_host.inputRouter || !_host.inputRouter.isActiveAndEnabled)
            {
                StopMotionTraceReplayCore(false, "Replay stopped because the Host / Router became unavailable.");
                return;
            }
            if (_host.AttachedTrackedSource != null)
            {
                StopMotionTraceReplayCore(false, "Replay stopped because a tracked source acquired the Host.");
                return;
            }

            if (_motionTraceReplayAwaitingRoute)
            {
                bool leftRouted = IsMotionTraceReplayRevisionRouted(0);
                bool rightRouted = IsMotionTraceReplayRevisionRouted(1);
                if (!leftRouted || !rightRouted)
                {
                    _motionTraceReplayRouteWaitFrames++;
                    if (_motionTraceReplayRouteWaitFrames > 8)
                        StopMotionTraceReplayCore(false,
                            "Replay stopped because both sides did not route the admitted frame within eight Unity updates.");
                    return;
                }

                if (_motionTraceReplayPendingTimingSample != null)
                {
                    double routeObservedRealtimeS = Time.realtimeSinceStartupAsDouble;
                    _motionTraceReplayPendingTimingSample.bilateralRouted = true;
                    _motionTraceReplayPendingTimingSample.bilateralRouteObservedRealtimeS =
                        routeObservedRealtimeS;
                    _motionTraceReplayPendingTimingSample.bilateralRouteLatenessS = Math.Max(
                        0d, routeObservedRealtimeS -
                            _motionTraceReplayPendingTimingSample.scheduledRealtimeS);
                    _motionTraceReplayMaxBilateralRouteLatenessS = Math.Max(
                        _motionTraceReplayMaxBilateralRouteLatenessS,
                        _motionTraceReplayPendingTimingSample.bilateralRouteLatenessS);
                    _motionTraceReplayPendingTimingSample = null;
                }

                _motionTraceReplayAwaitingRoute = false;
                _motionTraceReplayRouteWaitFrames = 0;
                _motionTraceReplayNextFrameIndex++;
                if (_motionTraceReplayNextFrameIndex >= _motionTraceReplayBundle.frames.Length)
                {
                    StopMotionTraceReplayCore(true, "Replay completed; every submitted frame routed on both sides.");
                    return;
                }
            }

            if (_motionTraceReplayNextFrameIndex < 0 ||
                _motionTraceReplayNextFrameIndex >= _motionTraceReplayBundle.frames.Length)
            {
                StopMotionTraceReplayCore(false,
                    "Replay stopped because the next sample index is outside the validated trace.");
                return;
            }

            double nextScheduledRealtimeS = _motionTraceReplayTimestampOffsetS +
                _motionTraceReplayBundle.frames[_motionTraceReplayNextFrameIndex].elapsedRealtimeS;
            if (Time.realtimeSinceStartupAsDouble < nextScheduledRealtimeS)
                return;

            if (!TrySubmitMotionTraceReplayFrame(_motionTraceReplayNextFrameIndex,
                    out string submitError))
                StopMotionTraceReplayCore(false, submitError);
        }

        bool TrySubmitMotionTraceReplayFrame(int frameIndex, out string error)
        {
            error = string.Empty;
            if (_motionTraceReplayBundle == null || frameIndex < 0 ||
                frameIndex >= _motionTraceReplayBundle.frames.Length)
            {
                error = "Replay frame index is outside the validated trace.";
                return false;
            }

            MotionTraceFrame traceFrame = _motionTraceReplayBundle.frames[frameIndex];
            long revision = frameIndex + 1L;
            double timestampS = _motionTraceReplayTimestampOffsetS + traceFrame.elapsedRealtimeS;
            if (!IsFiniteReplayTime(timestampS) || timestampS < 0d)
            {
                error = "Replay timestamp is not finite and non-negative.";
                return false;
            }

            double submitObservedRealtimeS = Time.realtimeSinceStartupAsDouble;
            if (submitObservedRealtimeS < timestampS)
            {
                error = "Replay scheduler attempted to submit a sample before its recorded interval.";
                return false;
            }

            var timingSample = new MotionTraceReplayTimingSample
            {
                sourceFrameIndex = frameIndex,
                sourceElapsedRealtimeS = traceFrame.elapsedRealtimeS,
                sourceFrameDeltaS = frameIndex == 0 ? 0d : traceFrame.elapsedRealtimeS -
                    _motionTraceReplayBundle.frames[frameIndex - 1].elapsedRealtimeS,
                scheduledRealtimeS = timestampS,
                submitObservedRealtimeS = submitObservedRealtimeS,
                submissionLatenessS = Math.Max(0d, submitObservedRealtimeS - timestampS),
            };

            AuthorizedHandInputFrame left = BuildReplayInputFrame(traceFrame.left,
                SeatedHandSide.Left, _motionTraceReplayEpochs[0], revision, timestampS);
            AuthorizedHandInputFrame right = BuildReplayInputFrame(traceFrame.right,
                SeatedHandSide.Right, _motionTraceReplayEpochs[1], revision, timestampS);
            if (!_host.TrySubmitAuthorizedInput(_motionTraceReplayGrant, in left,
                    out var leftDecision) || !leftDecision.Accepted)
            {
                _motionTraceReplayTimingSamples.Add(timingSample);
                _motionTraceReplayMaxSubmissionLatenessS = Math.Max(
                    _motionTraceReplayMaxSubmissionLatenessS,
                    timingSample.submissionLatenessS);
                error = "Left REPLAY frame refused (" + leftDecision.Refusal + "): " + leftDecision.Detail;
                return false;
            }
            timingSample.leftAdmitted = true;
            if (!_host.TrySubmitAuthorizedInput(_motionTraceReplayGrant, in right,
                    out var rightDecision) || !rightDecision.Accepted)
            {
                _motionTraceReplayTimingSamples.Add(timingSample);
                _motionTraceReplayMaxSubmissionLatenessS = Math.Max(
                    _motionTraceReplayMaxSubmissionLatenessS,
                    timingSample.submissionLatenessS);
                error = "Right REPLAY frame refused after left admission (" + rightDecision.Refusal + "): " + rightDecision.Detail;
                return false;
            }
            timingSample.rightAdmitted = true;
            _motionTraceReplayTimingSamples.Add(timingSample);
            _motionTraceReplayMaxSubmissionLatenessS = Math.Max(
                _motionTraceReplayMaxSubmissionLatenessS,
                timingSample.submissionLatenessS);

            _motionTraceReplayExpectedRevision = revision;
            _motionTraceReplayAwaitingRoute = true;
            _motionTraceReplayPendingTimingSample = timingSample;
            _motionTraceReplayStatus = "Submitted frame " + (frameIndex + 1) + "/" +
                _motionTraceReplayBundle.frames.Length + "; waiting for bilateral route confirmation.";
            return true;
        }

        AuthorizedHandInputFrame BuildReplayInputFrame(MotionTraceSideFrame sideFrame,
            SeatedHandSide side, long epoch, long revision, double timestampS)
        {
            bool hasWrist = sideFrame.hasWrist;
            float[] replayControls = sideFrame.sourceLaneControls20Available
                ? sideFrame.sourceLaneControls20 : sideFrame.appliedControls20;
            Vector3 wristPosition = hasWrist
                ? new Vector3(sideFrame.wristPositionM[0], sideFrame.wristPositionM[1], sideFrame.wristPositionM[2])
                : default;
            Quaternion wristRotation = hasWrist
                ? new Quaternion(sideFrame.wristRotationXyzw[0], sideFrame.wristRotationXyzw[1],
                    sideFrame.wristRotationXyzw[2], sideFrame.wristRotationXyzw[3])
                : Quaternion.identity;
            return new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Replay,
                _motionTraceReplaySourceId, epoch, revision, timestampS,
                replayControls, hasWrist, wristPosition, wristRotation);
        }

        bool IsMotionTraceReplayRevisionRouted(int sideIndex)
        {
            SeatedHandSide side = sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!_host.TryGetAuthorizedInputSnapshot(side, out var snapshot))
                return false;
            long epoch = _motionTraceReplayEpochs[sideIndex];
            return snapshot.Active && snapshot.Source == AuthorizedHandInputSource.Replay &&
                string.Equals(snapshot.SourceId, _motionTraceReplaySourceId, StringComparison.Ordinal) &&
                snapshot.Epoch == epoch && snapshot.Revision == _motionTraceReplayExpectedRevision &&
                snapshot.RoutedEpoch == epoch && snapshot.RoutedRevision == _motionTraceReplayExpectedRevision;
        }

        void StopMotionTraceReplayCore(bool completed, string reason)
        {
            _motionTraceReplayActive = false;
            if (_host && _motionTraceReplayGrant != null)
            {
                _host.EndAuthorizedInput(_motionTraceReplayGrant, SeatedHandSide.Left);
                _host.EndAuthorizedInput(_motionTraceReplayGrant, SeatedHandSide.Right);
                _host.RevokeAuthorizedInput(_motionTraceReplayGrant);
            }
            _motionTraceReplayGrant = null;
            _motionTraceReplayBundle = null;
            _motionTraceReplayAwaitingRoute = false;
            _motionTraceReplayRouteWaitFrames = 0;
            _motionTraceReplaySourceId = string.Empty;
            _motionTraceReplayPendingTimingSample = null;
            _controlsDirty[0] = _controlsDirty[1] = true;
            _nextFrameAttemptS[0] = _nextFrameAttemptS[1] = -1d;
            _motionTraceReplayStatus = completed ? "COMPLETED: " + reason : reason;
            _status = reason;
        }

        void DrawMotionTraceReplayControls()
        {
            GUILayout.Label("Replay is software data through the existing Host / Router; it is not human or optical measurement.");
            _motionTraceReplayPath = GUILayout.TextField(_motionTraceReplayPath, 256);
            _motionTraceReplayExpectedSha256 = GUILayout.TextField(_motionTraceReplayExpectedSha256, 64);
            if (_motionTraceReplayActive)
            {
                GUILayout.Label("Replay frame: " + Math.Min(_motionTraceReplayNextFrameIndex + 1,
                    MotionTraceReplayFrameCount) + "/" + MotionTraceReplayFrameCount);
                if (GUILayout.Button("Stop bilateral replay through Host / Router"))
                    TryStopMotionTraceReplay(out _);
            }
            else if (GUILayout.Button("Replay hashed bilateral trace through Host / Router"))
            {
                if (!TryBeginMotionTraceReplay(_motionTraceReplayPath,
                        _motionTraceReplayExpectedSha256, out string error))
                    _motionTraceReplayStatus = error;
            }
            if (!string.IsNullOrEmpty(_motionTraceReplayStatus))
                GUILayout.Label(_motionTraceReplayStatus, GUI.skin.box);
            if (_motionTraceReplayTimingSamples.Count > 0)
            {
                GUILayout.Label("Replay timing: " + _motionTraceReplayTimingSamples.Count +
                    " frame attempts; max schedule-to-submit " +
                    _motionTraceReplayMaxSubmissionLatenessS.ToString("F3", CultureInfo.InvariantCulture) +
                    " s; max schedule-to-bilateral-route " +
                    _motionTraceReplayMaxBilateralRouteLatenessS.ToString("F3", CultureInfo.InvariantCulture) +
                    " s.");
            }
        }

        static bool ValidateMotionTraceReplayBundle(MotionTraceBundle bundle, out string error)
        {
            error = string.Empty;
            if (bundle == null ||
                (bundle.schema != "neuralife.anatomical-hand.motion-trace.v1" &&
                 bundle.schema != "neuralife.anatomical-hand.motion-trace.v2" &&
                 bundle.schema != "neuralife.anatomical-hand.motion-trace.v3"))
            {
                error = "The JSON schema is not a supported Neuralife motion trace.";
                return false;
            }
            if (bundle.evidenceGrade != "SOFTWARE_ELENA_SCENE")
            {
                error = "Only SOFTWARE_ELENA_SCENE traces can be replayed by this lab; device or human provenance is not inferred.";
                return false;
            }
            if (bundle.frames == null || bundle.frames.Length == 0 ||
                bundle.frames.Length > MaxMotionTraceFrameLimit)
            {
                error = "The trace must contain between 1 and " + MaxMotionTraceFrameLimit + " frames.";
                return false;
            }

            double previousElapsedS = -1d;
            for (int i = 0; i < bundle.frames.Length; i++)
            {
                MotionTraceFrame frame = bundle.frames[i];
                if (frame == null || !IsFiniteReplayTime(frame.elapsedRealtimeS) ||
                    frame.elapsedRealtimeS < 0d || frame.elapsedRealtimeS <= previousElapsedS)
                {
                    error = "Trace elapsed times must be finite, non-negative and strictly increasing (frame " + i + ").";
                    return false;
                }
                if (!ValidateReplaySide(frame.left, "Left", i, out error) ||
                    !ValidateReplaySide(frame.right, "Right", i, out error))
                    return false;
                previousElapsedS = frame.elapsedRealtimeS;
            }
            return true;
        }

        static bool ValidateReplaySide(MotionTraceSideFrame sideFrame, string side,
            int frameIndex, out string error)
        {
            error = string.Empty;
            if (sideFrame == null || sideFrame.appliedControls20 == null ||
                sideFrame.appliedControls20.Length != 20)
            {
                error = side + " replay controls are missing or not 20 channels at frame " + frameIndex + ".";
                return false;
            }
            for (int i = 0; i < sideFrame.appliedControls20.Length; i++)
            {
                float value = sideFrame.appliedControls20[i];
                if (!TraceIsFinite(value) || value < 0f || value > 1f)
                {
                    error = side + " replay control " + i + " is outside finite [0, 1] at frame " + frameIndex + ".";
                    return false;
                }
            }
            if (sideFrame.sourceLaneControls20Available)
            {
                if (sideFrame.sourceLaneControls20 == null || sideFrame.sourceLaneControls20.Length != 20)
                {
                    error = side + " source-lane replay controls are missing at frame " + frameIndex + ".";
                    return false;
                }
                for (int i = 0; i < sideFrame.sourceLaneControls20.Length; i++)
                {
                    float value = sideFrame.sourceLaneControls20[i];
                    if (!TraceIsFinite(value) || value < 0f || value > 1f)
                    {
                        error = side + " source-lane control " + i + " is outside finite [0, 1] at frame " + frameIndex + ".";
                        return false;
                    }
                }
            }
            if (!sideFrame.hasWrist)
                return true;
            if (sideFrame.wristPositionM == null || sideFrame.wristPositionM.Length != 3 ||
                sideFrame.wristRotationXyzw == null || sideFrame.wristRotationXyzw.Length != 4)
            {
                error = side + " wrist pose is incomplete at frame " + frameIndex + ".";
                return false;
            }
            double quaternionSquares = 0d;
            for (int i = 0; i < sideFrame.wristPositionM.Length; i++)
                if (!TraceIsFinite(sideFrame.wristPositionM[i]))
                {
                    error = side + " wrist position is non-finite at frame " + frameIndex + ".";
                    return false;
                }
            for (int i = 0; i < sideFrame.wristRotationXyzw.Length; i++)
            {
                float value = sideFrame.wristRotationXyzw[i];
                if (!TraceIsFinite(value))
                {
                    error = side + " wrist rotation is non-finite at frame " + frameIndex + ".";
                    return false;
                }
                quaternionSquares += value * value;
            }
            if (quaternionSquares < 1e-8d)
            {
                error = side + " wrist rotation cannot be normalized at frame " + frameIndex + ".";
                return false;
            }
            return true;
        }

        static bool ReplayStartControlsMatch(float[] expected, float[] actual, out string error)
        {
            error = string.Empty;
            if (expected == null || actual == null || expected.Length != 20 || actual.Length != 20)
            {
                error = "The start state must expose 20 applied controls.";
                return false;
            }
            for (int i = 0; i < 20; i++)
            {
                if (!TraceIsFinite(expected[i]) || !TraceIsFinite(actual[i]) ||
                    Mathf.Abs(expected[i] - actual[i]) > MotionTraceReplayStartControlTolerance)
                {
                    error = "control " + i + " exceeds the " +
                        MotionTraceReplayStartControlTolerance.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        " normalized start-state tolerance.";
                    return false;
                }
            }
            return true;
        }

        bool ReplayFail(string message, out string error)
        {
            error = message;
            _motionTraceReplayStatus = message;
            _motionTraceStatus = message;
            return false;
        }

        static bool IsTraceSha256(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Trim().Length != 64)
                return false;
            string normalized = value.Trim();
            for (int i = 0; i < normalized.Length; i++)
                if (!Uri.IsHexDigit(normalized[i]))
                    return false;
            return true;
        }

        static bool IsFiniteReplayTime(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
