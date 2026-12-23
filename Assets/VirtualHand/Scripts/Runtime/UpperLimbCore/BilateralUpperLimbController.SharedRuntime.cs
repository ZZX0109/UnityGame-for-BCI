using System;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Game04 adapter for the shared bilateral upper-limb input stream runtime.
    /// The project controller retains its existing ROM, trajectory, collision,
    /// hand routing, and sole rig-writer path.
    /// </summary>
    public sealed partial class BilateralUpperLimbController
    {
        readonly UpperLimbRuntime _upperLimbRuntime = new UpperLimbRuntime();
        bool _preservingInputFrameAdmission;

        public event Action<UpperLimbInputFrameReceipt> InputFrameReceiptProduced;

        /// <summary>
        /// Admits one canonical radians frame into Game04's existing target path.
        /// The shared runtime owns per-side source ordering and stale/recovery state.
        /// </summary>
        public bool TrySetJointInputFrame(
            UpperLimbJointInputFrame frame, double maximumSilenceS,
            out UpperLimbJointAngles accepted, out bool wasClamped)
        {
            accepted = default;
            wasClamped = false;
            double receivedAtS = Time.realtimeSinceStartupAsDouble;
            TickInputFrameSilence(receivedAtS);

            bool hasActiveHandControls = frame.side == SeatedHandSide.Left
                ? _leftAdmission
                : frame.side == SeatedHandSide.Right && _rightAdmission;
            bool admitted = _upperLimbRuntime.TrySubmitJointInputFrame(
                frame, maximumSilenceS, receivedAtS, IsReady, hasActiveHandControls,
                TryAdmitJointInputFrameTarget, out UpperLimbRuntimeTransition transition);
            DispatchInputFrameTransition(transition);
            accepted = transition.acceptedTarget;
            wasClamped = transition.wasClamped;
            return admitted;
        }

        public bool TryGetInputStreamState(
            SeatedHandSide side, out UpperLimbInputStreamSnapshot snapshot) =>
            _upperLimbRuntime.TryGetInputStreamState(side, out snapshot);

        bool TryAdmitJointInputFrameTarget(
            SeatedHandSide side, UpperLimbJointAngles requested,
            out UpperLimbJointAngles accepted, out bool wasClamped,
            out string rejectionReason)
        {
            _preservingInputFrameAdmission = true;
            bool admitted;
            try
            {
                admitted = TrySetJointAnglesWithAssistance(
                    side, requested, default, 0f, string.Empty,
                    out accepted, out wasClamped);
            }
            finally
            {
                _preservingInputFrameAdmission = false;
            }

            rejectionReason = admitted ? string.Empty :
                string.IsNullOrEmpty(_lastAdmissionError)
                    ? "The source frame could not be admitted by the Game04 rig and ROM constraints."
                    : _lastAdmissionError;
            return admitted;
        }

        void TickInputFrameSilence(double nowS)
        {
            if (_upperLimbRuntime.TryTickInputSilence(
                    SeatedHandSide.Left, nowS, out UpperLimbRuntimeTransition leftTransition))
                DispatchInputFrameTransition(leftTransition);
            if (_upperLimbRuntime.TryTickInputSilence(
                    SeatedHandSide.Right, nowS, out UpperLimbRuntimeTransition rightTransition))
                DispatchInputFrameTransition(rightTransition);
        }

        void DispatchInputFrameTransition(UpperLimbRuntimeTransition transition)
        {
            if (transition.shouldFreezePose)
            {
                FreezeSideAtCurrentPose(transition.side);
                CancelHandControls(transition.side);
            }
            else if (transition.shouldReleaseHandControls)
            {
                CancelHandControls(transition.side);
            }

            if (transition.requiresGenericInputRejection)
                RejectInput(transition.side, transition.reason);
            if (transition.hasControlEvent)
                ControlEventProduced?.Invoke(transition.controlEvent);
            if (transition.hasSecondControlEvent)
                ControlEventProduced?.Invoke(transition.secondControlEvent);
            if (transition.hasReceipt)
                InputFrameReceiptProduced?.Invoke(transition.receipt);
        }

        void FreezeSideAtCurrentPose(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left)
            {
                leftTarget = _leftCurrent;
                _leftHasIkTarget = false;
                _leftIkResult = default;
                _leftIkStatus = UpperLimbIkStatus.InvalidInput;
                _leftLimitMask = romProfile.GetActiveLimitMask(_leftCurrent);
                _leftVelocity = _leftAcceleration = default;
                _leftReady = true;
                if (StoreJointInputMetadata(side, _leftCurrent, default, string.Empty))
                    EmitAssistanceChanged(side);
                return;
            }

            if (side == SeatedHandSide.Right)
            {
                rightTarget = _rightCurrent;
                _rightHasIkTarget = false;
                _rightIkResult = default;
                _rightIkStatus = UpperLimbIkStatus.InvalidInput;
                _rightLimitMask = romProfile.GetActiveLimitMask(_rightCurrent);
                _rightVelocity = _rightAcceleration = default;
                _rightReady = true;
                if (StoreJointInputMetadata(side, _rightCurrent, default, string.Empty))
                    EmitAssistanceChanged(side);
            }
        }

        void CancelHandControls(SeatedHandSide side)
        {
            if (handHost && _grant != null)
                handHost.EndAuthorizedInput(_grant, side);

            if (side == SeatedHandSide.Left)
            {
                // The hand host marks an ended lane as lost. Reopen its next pose
                // submission in a fresh host epoch, independent of the source-frame epoch.
                _leftEpoch++;
                leftControls20 = CreateNeutralHandControls20();
                _leftAdmission = false;
            }
            else if (side == SeatedHandSide.Right)
            {
                _rightEpoch++;
                rightControls20 = CreateNeutralHandControls20();
                _rightAdmission = false;
            }
        }

        void EndInputFrameStream(SeatedHandSide side, string reason)
        {
            if (_upperLimbRuntime.TryEndInputStream(
                    side, Time.realtimeSinceStartupAsDouble, reason,
                    out UpperLimbRuntimeTransition transition))
                DispatchInputFrameTransition(transition);
        }

        void ApplySharedInputFrameMetadata(
            SeatedHandSide side, double timestampS, ref UpperLimbMotionFrame frame)
        {
            frame.schemaVersion = 5;
            frame.angleUnit = "rad";
            frame.canonicalAngleUnit = "rad";
            frame.legacyAngleUnit = "deg";
            frame.userInputAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(frame.userInputAngles);
            frame.assistanceAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(frame.assistanceAngles);
            frame.finalOutputAnglesRad = UpperLimbJointAnglesRadians.FromDegrees(frame.finalOutputAngles);
            frame.jointAnglesRad = frame.finalOutputAnglesRad;
            frame.jointVelocityRadS = UpperLimbJointAnglesRadians.FromDegrees(frame.jointVelocityDegS);
            frame.jointAccelerationRadS2 = UpperLimbJointAnglesRadians.FromDegrees(frame.jointAccelerationDegS2);

            bool hasState = _upperLimbRuntime.TryGetInputStreamState(
                side, out UpperLimbInputStreamSnapshot state);
            bool hasSourceFrame = hasState && (state.streamActive || state.stale);
            frame.inputFrameStatus = hasSourceFrame
                ? state.stale ? UpperLimbInputFrameStatus.StaleHeld : UpperLimbInputFrameStatus.Fresh
                : UpperLimbInputFrameStatus.None;
            frame.hasSourceInputFrame = hasSourceFrame;
            frame.hasFreshSourceInput = hasSourceFrame && state.streamActive && !state.stale;
            frame.sourceEpoch = 0L;
            frame.sourceRevision = 0L;
            frame.sourceTimestampS = 0d;
            frame.sourceClockId = string.Empty;
            frame.sourceArrivalAgeS = 0d;
            if (!hasSourceFrame)
                return;

            UpperLimbJointInputFrame sourceFrame = state.lastFrame;
            frame.provenance = sourceFrame.provenance;
            frame.sourceId = sourceFrame.sourceId;
            frame.sourceEpoch = sourceFrame.epoch;
            frame.sourceRevision = sourceFrame.revision;
            frame.sourceTimestampS = sourceFrame.timestampS;
            frame.sourceClockId = sourceFrame.clockId;
            frame.sourceArrivalAgeS = Math.Max(0d, timestampS - state.lastArrivalS);
            bool isReplay = sourceFrame.provenance == UpperLimbInputProvenance.Replay;
            frame.hasOriginalInputMetadata = isReplay
                ? sourceFrame.hasOriginalInputMetadata
                : sourceFrame.provenance != UpperLimbInputProvenance.Unknown;
            frame.originalProvenance = isReplay
                ? sourceFrame.originalProvenance
                : sourceFrame.provenance;
            frame.originalSourceId = isReplay
                ? sourceFrame.originalSourceId
                : sourceFrame.sourceId;
            frame.hasConfidence = sourceFrame.hasConfidence;
            frame.confidence = sourceFrame.hasConfidence ? sourceFrame.confidence : 0f;
            frame.hasMeasuredInput = frame.hasFreshSourceInput &&
                (sourceFrame.provenance == UpperLimbInputProvenance.SensorMeasured ||
                 (isReplay && sourceFrame.hasOriginalInputMetadata &&
                  sourceFrame.originalProvenance == UpperLimbInputProvenance.SensorMeasured));
        }
    }
}
