using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Consumer callback that admits a validated source frame into its rig-specific
    /// ROM and bone-binding path. The shared runtime owns stream state; the
    /// consumer remains responsible for applying the accepted target to its rig.
    /// </summary>
    public delegate bool UpperLimbRuntimeTargetAdmission(
        SeatedHandSide side,
        UpperLimbJointAngles requested,
        out UpperLimbJointAngles accepted,
        out bool wasClamped,
        out string rejectionReason);

    [Serializable]
    public struct UpperLimbInputStreamSnapshot
    {
        public bool hasWatermark;
        public bool streamActive;
        public bool stale;
        public bool requireNewEpoch;
        public UpperLimbJointInputFrame lastFrame;
        public double lastArrivalS;
        public double maximumSilenceS;
    }

    /// <summary>Result and emitted records from one shared runtime stream transition.</summary>
    public struct UpperLimbRuntimeTransition
    {
        public SeatedHandSide side;
        public bool accepted;
        public bool shouldReleaseHandControls;
        public bool shouldFreezePose;
        public bool requiresGenericInputRejection;
        public bool wasClamped;
        public UpperLimbJointAngles acceptedTarget;
        public string reason;
        public bool hasControlEvent;
        public UpperLimbControlEvent controlEvent;
        public bool hasSecondControlEvent;
        public UpperLimbControlEvent secondControlEvent;
        public bool hasReceipt;
        public UpperLimbInputFrameReceipt receipt;
    }

    /// <summary>
    /// Shared bilateral state machine for versioned anatomical joint input.
    /// It validates source frames, enforces per-side monotonic watermarks,
    /// tracks silence/recovery, and emits source receipts. A consumer callback
    /// admits targets against that project's calibrated rig; this class does not
    /// discover scenes or write avatar bones.
    /// </summary>
    public sealed class UpperLimbRuntime
    {
        sealed class SideState
        {
            public bool hasWatermark;
            public bool streamActive;
            public bool stale;
            public bool requireNewEpoch;
            public UpperLimbJointInputFrame lastFrame;
            public double lastArrivalS;
            public double maximumSilenceS;
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();

        public bool TryGetInputStreamState(
            SeatedHandSide side, out UpperLimbInputStreamSnapshot snapshot)
        {
            snapshot = default;
            SideState state = GetSideState(side);
            if (state == null)
                return false;
            snapshot = new UpperLimbInputStreamSnapshot
            {
                hasWatermark = state.hasWatermark,
                streamActive = state.streamActive,
                stale = state.stale,
                requireNewEpoch = state.requireNewEpoch,
                lastFrame = state.lastFrame,
                lastArrivalS = state.lastArrivalS,
                maximumSilenceS = state.maximumSilenceS
            };
            return true;
        }

        public bool HasActiveJointControlSource(SeatedHandSide side)
        {
            SideState state = GetSideState(side);
            return state != null && (state.streamActive || state.stale);
        }

        /// <summary>
        /// Validates a frame and asks the consumer to admit its joint target
        /// before advancing this side's watermark. Rejected frames never mutate
        /// the source stream. The callback must not claim a measured source; it
        /// only applies the already-labeled frame through the consumer's rig.
        /// </summary>
        public bool TrySubmitJointInputFrame(
            UpperLimbJointInputFrame frame,
            double maximumSilenceS,
            double receivedAtS,
            bool consumerReady,
            bool hasActiveHandControls,
            UpperLimbRuntimeTargetAdmission targetAdmission,
            out UpperLimbRuntimeTransition transition)
        {
            transition = default;
            transition.side = frame.side;
            if (!TryValidateJointInputFrame(frame, maximumSilenceS, receivedAtS, out string error))
            {
                transition = CreateRejectedTransition(frame, maximumSilenceS,
                    receivedAtS, error, true);
                return false;
            }

            if (!consumerReady)
            {
                transition = CreateRejectedTransition(frame, maximumSilenceS,
                    receivedAtS, "Upper-limb controller is not ready to accept a source frame.", true);
                return false;
            }

            SideState state = GetSideState(frame.side);
            if (!TryValidateWatermark(state, frame, maximumSilenceS, out error))
            {
                transition = CreateRejectedTransition(frame, maximumSilenceS,
                    receivedAtS, error, true);
                return false;
            }
            if (targetAdmission == null)
            {
                transition = CreateRejectedTransition(frame, maximumSilenceS,
                    receivedAtS, "No rig target-admission callback is bound.", true);
                return false;
            }

            bool hadPreviousFrame = state.hasWatermark;
            bool sourceChanged = hadPreviousFrame &&
                (!IsSameInputStream(state.lastFrame, frame) ||
                 frame.epoch > state.lastFrame.epoch || state.requireNewEpoch);
            UpperLimbInputProvenance previousProvenance = hadPreviousFrame
                ? state.lastFrame.provenance : frame.provenance;
            bool wasStale = state.stale;
            UpperLimbJointAngles requestedDegrees = frame.jointAnglesRad.ToDegrees();
            if (!targetAdmission(frame.side, requestedDegrees,
                    out UpperLimbJointAngles accepted, out bool wasClamped,
                    out string rejectionReason) || !accepted.IsFinite)
            {
                if (string.IsNullOrWhiteSpace(rejectionReason))
                    rejectionReason = "The source frame was not admitted by the consumer rig.";
                transition = CreateRejectedTransition(frame, maximumSilenceS,
                    receivedAtS, rejectionReason, false);
                return false;
            }

            state.hasWatermark = true;
            state.streamActive = true;
            state.stale = false;
            state.requireNewEpoch = false;
            state.lastFrame = frame;
            state.lastArrivalS = receivedAtS;
            state.maximumSilenceS = maximumSilenceS;

            UpperLimbInputFrameReceiptKind receiptKind = wasStale
                ? UpperLimbInputFrameReceiptKind.TrackingRecovered
                : sourceChanged ? UpperLimbInputFrameReceiptKind.SourceChanged
                : UpperLimbInputFrameReceiptKind.Accepted;
            transition = new UpperLimbRuntimeTransition
            {
                side = frame.side,
                accepted = true,
                shouldReleaseHandControls = sourceChanged ||
                    (!hadPreviousFrame && hasActiveHandControls),
                wasClamped = wasClamped,
                acceptedTarget = accepted,
                hasReceipt = true,
                receipt = CreateReceipt(receiptKind, frame, receivedAtS,
                    maximumSilenceS, string.Empty)
            };
            if (!hadPreviousFrame)
                AppendControlEvent(ref transition,
                    CreateControlEvent(UpperLimbControlEventKind.InputFrameAccepted,
                        frame, receivedAtS, "The first source frame for this side was accepted."));
            if (sourceChanged)
                AppendControlEvent(ref transition,
                    CreateControlEvent(UpperLimbControlEventKind.InputFrameSourceChanged,
                        frame, receivedAtS,
                        "Input source or epoch changed; the previous hand-control episode was released.",
                        previousProvenance));
            if (wasStale)
                AppendControlEvent(ref transition,
                    CreateControlEvent(UpperLimbControlEventKind.InputFrameTrackingRecovered,
                        frame, receivedAtS, "A fresh monotonic source frame recovered the held pose."));
            return true;
        }

        /// <summary>Advances a side's silence watchdog using the caller's monotonic arrival clock.</summary>
        public bool TryTickInputSilence(
            SeatedHandSide side, double nowS,
            out UpperLimbRuntimeTransition transition)
        {
            transition = default;
            SideState state = GetSideState(side);
            if (state == null || !state.streamActive || state.stale ||
                !IsFinite(nowS) || nowS - state.lastArrivalS <= state.maximumSilenceS)
                return false;

            state.streamActive = false;
            state.stale = true;
            const string reason = "No fresh input frame arrived before the caller-configured silence limit; the current pose is held.";
            transition = new UpperLimbRuntimeTransition
            {
                side = side,
                shouldFreezePose = true,
                hasControlEvent = true,
                controlEvent = CreateControlEvent(UpperLimbControlEventKind.InputFrameTrackingLost,
                    state.lastFrame, nowS, reason),
                hasReceipt = true,
                receipt = CreateReceipt(UpperLimbInputFrameReceiptKind.TrackingLost,
                    state.lastFrame, nowS, state.maximumSilenceS, reason)
            };
            return true;
        }

        /// <summary>
        /// Ends a source stream. A side with a watermark must use a strictly
        /// newer epoch before it can resume after an explicit end.
        /// </summary>
        public bool TryEndInputStream(
            SeatedHandSide side, double nowS, string reason,
            out UpperLimbRuntimeTransition transition)
        {
            transition = default;
            SideState state = GetSideState(side);
            if (state == null || (!state.streamActive && !state.stale))
                return false;

            state.streamActive = false;
            state.stale = false;
            state.requireNewEpoch = state.hasWatermark;
            string normalizedReason = string.IsNullOrWhiteSpace(reason)
                ? "The source frame stream ended." : reason;
            transition = new UpperLimbRuntimeTransition
            {
                side = side,
                hasControlEvent = true,
                controlEvent = CreateControlEvent(UpperLimbControlEventKind.InputFrameEnded,
                    state.lastFrame, nowS, normalizedReason),
                hasReceipt = true,
                receipt = CreateReceipt(UpperLimbInputFrameReceiptKind.StreamEnded,
                    state.lastFrame, nowS, state.maximumSilenceS, normalizedReason)
            };
            return true;
        }

        static UpperLimbRuntimeTransition CreateRejectedTransition(
            UpperLimbJointInputFrame frame, double maximumSilenceS,
            double receivedAtS, string reason, bool requiresGenericInputRejection)
        {
            string normalizedReason = string.IsNullOrWhiteSpace(reason)
                ? "The source frame was rejected." : reason;
            var transition = new UpperLimbRuntimeTransition
            {
                side = frame.side,
                requiresGenericInputRejection = requiresGenericInputRejection,
                reason = normalizedReason,
                hasReceipt = true,
                receipt = CreateReceipt(UpperLimbInputFrameReceiptKind.Rejected,
                    frame, receivedAtS, maximumSilenceS, normalizedReason)
            };
            AppendControlEvent(ref transition,
                CreateControlEvent(UpperLimbControlEventKind.InputFrameRejected,
                    frame, receivedAtS, normalizedReason));
            return transition;
        }

        static void AppendControlEvent(
            ref UpperLimbRuntimeTransition transition, UpperLimbControlEvent controlEvent)
        {
            if (!transition.hasControlEvent)
            {
                transition.hasControlEvent = true;
                transition.controlEvent = controlEvent;
            }
            else if (!transition.hasSecondControlEvent)
            {
                transition.hasSecondControlEvent = true;
                transition.secondControlEvent = controlEvent;
            }
        }
        static UpperLimbControlEvent CreateControlEvent(
            UpperLimbControlEventKind kind, UpperLimbJointInputFrame frame,
            double timestampS, string reason,
            UpperLimbInputProvenance previousProvenance = UpperLimbInputProvenance.Unknown) =>
            new UpperLimbControlEvent
            {
                recordType = "upper_limb_control_event",
                schemaVersion = 1,
                eventKind = kind,
                side = frame.side,
                timestampS = timestampS,
                previousProvenance = previousProvenance == UpperLimbInputProvenance.Unknown
                    ? frame.provenance : previousProvenance,
                currentProvenance = frame.provenance,
                epoch = frame.epoch,
                revision = frame.revision,
                accepted = kind != UpperLimbControlEventKind.InputFrameRejected,
                controlOwner = frame.sourceId ?? string.Empty,
                reason = reason ?? string.Empty
            };

        static UpperLimbInputFrameReceipt CreateReceipt(
            UpperLimbInputFrameReceiptKind kind, UpperLimbJointInputFrame frame,
            double receivedAtS, double maximumSilenceS, string reason) =>
            new UpperLimbInputFrameReceipt
            {
                recordType = "upper_limb_input_frame_receipt",
                schemaVersion = 1,
                receiptKind = kind,
                receivedAtS = receivedAtS,
                maximumSilenceS = maximumSilenceS,
                reason = reason ?? string.Empty,
                frame = frame,
                rawNonFiniteValues = CaptureNonFiniteNumbers(frame, receivedAtS, maximumSilenceS)
            };

        static bool TryValidateJointInputFrame(
            UpperLimbJointInputFrame frame, double maximumSilenceS,
            double receivedAtS, out string error)
        {
            error = string.Empty;
            bool provenanceValid = frame.provenance == UpperLimbInputProvenance.Preset ||
                frame.provenance == UpperLimbInputProvenance.Simulated ||
                frame.provenance == UpperLimbInputProvenance.Replay ||
                frame.provenance == UpperLimbInputProvenance.DeviceEstimate ||
                frame.provenance == UpperLimbInputProvenance.SensorMeasured ||
                frame.provenance == UpperLimbInputProvenance.KinematicInference;
            bool originalValid = frame.provenance == UpperLimbInputProvenance.Replay
                ? (!frame.hasOriginalInputMetadata ||
                   (frame.originalProvenance != UpperLimbInputProvenance.Unknown &&
                    Enum.IsDefined(typeof(UpperLimbInputProvenance), frame.originalProvenance) &&
                    !string.IsNullOrWhiteSpace(frame.originalSourceId)))
                : (!frame.hasOriginalInputMetadata &&
                   frame.originalProvenance == UpperLimbInputProvenance.Unknown &&
                   string.IsNullOrWhiteSpace(frame.originalSourceId));
            UpperLimbJointAngles degrees = frame.jointAnglesRad.ToDegrees();
            if (frame.recordType != UpperLimbJointInputFrame.RecordTypeValue ||
                frame.schemaVersion != UpperLimbJointInputFrame.CurrentSchemaVersion ||
                frame.side != SeatedHandSide.Left && frame.side != SeatedHandSide.Right ||
                frame.bodyFrame != UpperLimbJointInputFrame.CanonicalBodyFrame ||
                frame.angleUnit != "rad" || frame.elbowFlexionConventionVersion != 1 ||
                frame.jointIdentitySchema != UpperLimbJointInputFrame.CanonicalJointIdentitySchema ||
                frame.epoch < 1 || frame.revision < 1 ||
                !IsFinite(frame.timestampS) || frame.timestampS < 0d ||
                string.IsNullOrWhiteSpace(frame.clockId) || string.IsNullOrWhiteSpace(frame.sourceId) ||
                frame.clockId != frame.clockId.Trim() || frame.sourceId != frame.sourceId.Trim() ||
                !provenanceValid || !originalValid ||
                frame.hasConfidence && (!IsFinite(frame.confidence) || frame.confidence < 0f || frame.confidence > 1f) ||
                !frame.jointAnglesRad.IsFinite || !degrees.IsFinite ||
                !IsFinite(maximumSilenceS) || maximumSilenceS <= 0d ||
                !IsFinite(receivedAtS) || receivedAtS <= 0d)
            {
                error = "The v1 input frame requires canonical body axes, radians, joint order, valid provenance, finite values, and a positive source epoch/revision and silence limit.";
                return false;
            }
            return true;
        }

        static bool TryValidateWatermark(
            SideState state, UpperLimbJointInputFrame frame,
            double maximumSilenceS, out string error)
        {
            error = string.Empty;
            if (state == null || !state.hasWatermark)
                return true;
            UpperLimbJointInputFrame previous = state.lastFrame;
            if (frame.epoch < previous.epoch)
                error = "Input frame epoch moved backwards.";
            else if (state.requireNewEpoch && frame.epoch <= previous.epoch)
                error = "A closed input stream requires a strictly newer epoch.";
            else if (frame.epoch == previous.epoch && !IsSameInputStream(previous, frame))
                error = "Source, clock, or provenance changed without starting a newer epoch.";
            else if (frame.epoch == previous.epoch &&
                     (frame.revision <= previous.revision || frame.timestampS <= previous.timestampS))
                error = "Revision and source timestamp must both increase strictly within an epoch.";
            else if (frame.epoch == previous.epoch &&
                     Math.Abs(maximumSilenceS - state.maximumSilenceS) > 0.000000001d)
                error = "The input silence limit cannot change within an epoch.";
            return string.IsNullOrEmpty(error);
        }

        static bool IsSameInputStream(
            UpperLimbJointInputFrame first, UpperLimbJointInputFrame second) =>
            string.Equals(first.sourceId, second.sourceId, StringComparison.Ordinal) &&
            string.Equals(first.clockId, second.clockId, StringComparison.Ordinal) &&
            first.provenance == second.provenance &&
            first.hasOriginalInputMetadata == second.hasOriginalInputMetadata &&
            first.originalProvenance == second.originalProvenance &&
            string.Equals(first.originalSourceId, second.originalSourceId, StringComparison.Ordinal);

        SideState GetSideState(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left :
            side == SeatedHandSide.Right ? _right : null;

        static UpperLimbRawNumericField[] CaptureNonFiniteNumbers(
            UpperLimbJointInputFrame frame, double receivedAtS, double maximumSilenceS)
        {
            if (IsFinite(receivedAtS) && IsFinite(maximumSilenceS) &&
                IsFinite(frame.timestampS) && IsFinite(frame.confidence) &&
                frame.jointAnglesRad.IsFinite)
                return Array.Empty<UpperLimbRawNumericField>();

            var values = new List<UpperLimbRawNumericField>(15);
            AddRawNonFinite(values, "receivedAtS", receivedAtS);
            AddRawNonFinite(values, "maximumSilenceS", maximumSilenceS);
            AddRawNonFinite(values, "frame.timestampS", frame.timestampS);
            AddRawNonFinite(values, "frame.confidence", frame.confidence);
            AddRawNonFinite(values, "frame.jointAnglesRad.shoulderFlexionRad", frame.jointAnglesRad.shoulderFlexionRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.shoulderAbductionRad", frame.jointAnglesRad.shoulderAbductionRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.shoulderRotationRad", frame.jointAnglesRad.shoulderRotationRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.elbowFlexionRad", frame.jointAnglesRad.elbowFlexionRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.forearmPronationRad", frame.jointAnglesRad.forearmPronationRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.wristFlexionRad", frame.jointAnglesRad.wristFlexionRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.wristDeviationRad", frame.jointAnglesRad.wristDeviationRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.clavicleProtractionRad", frame.jointAnglesRad.clavicleProtractionRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.clavicleElevationRad", frame.jointAnglesRad.clavicleElevationRad);
            AddRawNonFinite(values, "frame.jointAnglesRad.clavicleAxialRotationRad", frame.jointAnglesRad.clavicleAxialRotationRad);
            return values.ToArray();
        }

        static void AddRawNonFinite(
            List<UpperLimbRawNumericField> values, string fieldName, double value)
        {
            if (IsFinite(value)) return;
            values.Add(new UpperLimbRawNumericField
            {
                fieldName = fieldName,
                rawValue = DescribeNonFinite(value)
            });
        }

        static void AddRawNonFinite(
            List<UpperLimbRawNumericField> values, string fieldName, float value)
        {
            if (IsFinite(value)) return;
            values.Add(new UpperLimbRawNumericField
            {
                fieldName = fieldName,
                rawValue = DescribeNonFinite(value)
            });
        }

        static string DescribeNonFinite(double value) =>
            double.IsNaN(value) ? "NaN" : value > 0d ? "+Infinity" : "-Infinity";

        static string DescribeNonFinite(float value) =>
            float.IsNaN(value) ? "NaN" : value > 0f ? "+Infinity" : "-Infinity";

        static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
