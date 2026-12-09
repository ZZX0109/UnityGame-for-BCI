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
        UpperLimbJointAnglesRadians requested,
        out UpperLimbJointAnglesRadians accepted,
        out bool wasClamped,
        out string rejectionReason);

    /// <summary>
    /// Consumer callback that validates and commits two rig targets as one
    /// operation. Returning false must leave both consumer targets unchanged.
    /// </summary>
    public delegate bool UpperLimbRuntimeBilateralTargetAdmission(
        UpperLimbJointAnglesRadians leftRequested,
        UpperLimbJointAnglesRadians rightRequested,
        out UpperLimbJointAnglesRadians leftAccepted,
        out bool leftWasClamped,
        out UpperLimbJointAnglesRadians rightAccepted,
        out bool rightWasClamped,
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
        public UpperLimbJointAnglesRadians acceptedTarget;
        public string reason;
        public bool hasControlEvent;
        public UpperLimbControlEvent controlEvent;
        public bool hasSecondControlEvent;
        public UpperLimbControlEvent secondControlEvent;
        public bool hasReceipt;
        public UpperLimbInputFrameReceipt receipt;
    }

    /// <summary>Joint-space dynamics produced by one paired arm motion step.</summary>
    public struct UpperLimbBilateralMotionStep
    {
        public UpperLimbJointAnglesRadians leftPosition;
        public UpperLimbJointAnglesRadians rightPosition;
        public UpperLimbJointAnglesRadians leftVelocity;
        public UpperLimbJointAnglesRadians rightVelocity;
        public UpperLimbJointAnglesRadians leftAcceleration;
        public UpperLimbJointAnglesRadians rightAcceleration;
    }

    /// <summary>One body-space wrist command with its current arm pose in radians.</summary>
    [Serializable]
    public struct UpperLimbRuntimeIkRequest
    {
        public UpperLimbArmGeometry geometry;
        public UpperLimbJointAnglesRadians currentJointAnglesRad;
        public Vector3 wristTargetBodyM;
        public Quaternion wristTargetRotationBody;
    }

    /// <summary>
    /// Shared IK output. The radian joint vector is canonical; diagnostics retain
    /// the legacy degree result consumed by existing project-facing APIs.
    /// </summary>
    [Serializable]
    public struct UpperLimbRuntimeIkSolution
    {
        public bool accepted;
        public UpperLimbJointAnglesRadians jointAnglesRad;
        public UpperLimbIkResult diagnostics;

        public UpperLimbIkResult ToLegacyResult()
        {
            UpperLimbIkResult result = diagnostics;
            if (accepted)
                result.jointAngles = jointAnglesRad.ToDegrees();
            return result;
        }
    }

    /// <summary>
    /// A bilateral IK pair is accepted only when both targets are reachable.
    /// Failed pairs expose diagnostics but no accepted joint targets.
    /// </summary>
    [Serializable]
    public struct UpperLimbRuntimeBilateralIkSolution
    {
        public bool accepted;
        public UpperLimbRuntimeIkSolution left;
        public UpperLimbRuntimeIkSolution right;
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
            public UpperLimbJointAnglesRadians motionVelocity;
            public UpperLimbJointAnglesRadians motionAcceleration;
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        readonly UpperLimbWristPosePredictor _wristPosePredictor =
            new UpperLimbWristPosePredictor();

        /// <summary>
        /// Bounded endpoint prediction state shared by project adapters. This
        /// component does not write bones or bypass project collision checks.
        /// </summary>
        public UpperLimbWristPosePredictor WristPosePredictor => _wristPosePredictor;

        /// <summary>
        /// Advances both arm trajectories through the shared motion planner.
        /// Calculated dynamics are committed together only after both sides
        /// produce finite results; rig collision checks remain consumer-owned.
        /// </summary>
        public bool TryAdvanceBilateralMotion(
            UpperLimbJointAnglesRadians leftCurrent,
            UpperLimbJointAnglesRadians leftTarget,
            bool leftReady,
            UpperLimbJointAnglesRadians rightCurrent,
            UpperLimbJointAnglesRadians rightTarget,
            bool rightReady,
            bool paused,
            float maximumSpeedRadPerSecond,
            float maximumAccelerationRadPerSecondSquared,
            float deltaTimeSeconds,
            out UpperLimbBilateralMotionStep step)
        {
            step = default;
            if (!leftCurrent.IsFinite || !rightCurrent.IsFinite)
                return false;

            if (paused)
            {
                ResetBilateralMotionDynamics();
                step = new UpperLimbBilateralMotionStep
                {
                    leftPosition = leftCurrent,
                    rightPosition = rightCurrent
                };
                return true;
            }

            if (!IsFinite(maximumSpeedRadPerSecond) || maximumSpeedRadPerSecond < 0f ||
                !IsFinite(maximumAccelerationRadPerSecondSquared) ||
                maximumAccelerationRadPerSecondSquared < 0f ||
                !IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f ||
                (leftReady && !leftTarget.IsFinite) ||
                (rightReady && !rightTarget.IsFinite))
                return false;

            UpperLimbJointAnglesRadians leftPosition = leftCurrent;
            UpperLimbJointAnglesRadians rightPosition = rightCurrent;
            UpperLimbJointAnglesRadians leftVelocity = _left.motionVelocity;
            UpperLimbJointAnglesRadians rightVelocity = _right.motionVelocity;
            UpperLimbJointAnglesRadians leftAcceleration = _left.motionAcceleration;
            UpperLimbJointAnglesRadians rightAcceleration = _right.motionAcceleration;

            if (leftReady)
                leftPosition = UpperLimbMotionPlanner.Step(
                    leftCurrent, leftTarget, ref leftVelocity, out leftAcceleration,
                    maximumSpeedRadPerSecond, maximumAccelerationRadPerSecondSquared,
                    deltaTimeSeconds);
            if (rightReady)
                rightPosition = UpperLimbMotionPlanner.Step(
                    rightCurrent, rightTarget, ref rightVelocity, out rightAcceleration,
                    maximumSpeedRadPerSecond, maximumAccelerationRadPerSecondSquared,
                    deltaTimeSeconds);

            if (!leftPosition.IsFinite || !rightPosition.IsFinite ||
                !leftVelocity.IsFinite || !rightVelocity.IsFinite ||
                !leftAcceleration.IsFinite || !rightAcceleration.IsFinite)
                return false;

            _left.motionVelocity = leftVelocity;
            _right.motionVelocity = rightVelocity;
            _left.motionAcceleration = leftAcceleration;
            _right.motionAcceleration = rightAcceleration;
            step = new UpperLimbBilateralMotionStep
            {
                leftPosition = leftPosition,
                rightPosition = rightPosition,
                leftVelocity = leftVelocity,
                rightVelocity = rightVelocity,
                leftAcceleration = leftAcceleration,
                rightAcceleration = rightAcceleration
            };
            return true;
        }

        /// <summary>
        /// Maps requested wrist orientation and solves one arm through the shared
        /// kinematics. Inputs and the accepted joint vector use radians. A clamped
        /// reach is reported as a refusal so consumers cannot mistake an endpoint
        /// projection for reaching the requested target.
        /// </summary>
        public bool TrySolveWristTarget(
            UpperLimbRuntimeIkRequest request,
            UpperLimbRomProfile rom,
            UpperLimbIkOptions options,
            out UpperLimbRuntimeIkSolution solution,
            out string rejectionReason)
        {
            solution = default;
            rejectionReason = string.Empty;
            if (!request.geometry.IsValid || !request.currentJointAnglesRad.IsFinite ||
                !IsFinite(request.wristTargetBodyM) ||
                !IsValidRotation(request.wristTargetRotationBody) ||
                !rom.IsValid || !options.IsValid)
            {
                solution = new UpperLimbRuntimeIkSolution
                {
                    diagnostics = new UpperLimbIkResult
                    {
                        status = UpperLimbIkStatus.InvalidInput,
                        jointAngles = request.currentJointAnglesRad.IsFinite
                            ? request.currentJointAnglesRad.ToDegrees() : default,
                        requestedWristBodyM = request.wristTargetBodyM,
                        reachableWristBodyM = request.wristTargetBodyM
                    }
                };
                rejectionReason = "The shared IK request has invalid geometry, pose, target, ROM, or solver options.";
                return false;
            }

            UpperLimbJointAngles initial = request.currentJointAnglesRad.ToDegrees();
            Quaternion targetRotationBody = request.wristTargetRotationBody.normalized;
            UpperLimbWristOrientationMapResult mappedOrientation =
                UpperLimbKinematics.DecomposeWristOrientation(
                    request.geometry, rom, initial, targetRotationBody);
            if (mappedOrientation.IsValid)
                initial = mappedOrientation.jointAngles;

            UpperLimbIkResult diagnostics = UpperLimbKinematics.SolveInverse(
                request.geometry, rom, initial, request.wristTargetBodyM,
                targetRotationBody, options);
            solution = new UpperLimbRuntimeIkSolution { diagnostics = diagnostics };
            if (!diagnostics.IsValid)
            {
                rejectionReason = "The shared upper-limb kinematics could not solve the wrist target.";
                return false;
            }
            if (diagnostics.status == UpperLimbIkStatus.PositionClamped)
            {
                rejectionReason = "The wrist target is outside the reachable arm workspace.";
                return false;
            }

            UpperLimbJointAnglesRadians solvedRad =
                UpperLimbJointAnglesRadians.FromDegrees(diagnostics.jointAngles);
            if (!solvedRad.IsFinite || !IsFinite(diagnostics.positionResidualM) ||
                !IsFinite(diagnostics.orientationResidualDeg) ||
                !IsFinite(diagnostics.elbowPoleResidualM))
            {
                rejectionReason = "The shared IK solver returned non-finite joint or residual data.";
                return false;
            }

            if (!diagnostics.MeetsPoseTolerances(options))
            {
                rejectionReason = "The wrist IK result exceeds the configured position or orientation tolerance.";
                return false;
            }

            solution.jointAnglesRad = solvedRad;
            solution.accepted = true;
            return true;
        }

        /// <summary>
        /// Solves both body-space wrist targets as one shared operation. If either
        /// request fails, neither side exposes an accepted joint vector.
        /// </summary>
        public bool TrySolveBilateralWristTargets(
            UpperLimbRuntimeIkRequest leftRequest,
            UpperLimbRuntimeIkRequest rightRequest,
            UpperLimbRomProfile rom,
            UpperLimbIkOptions options,
            out UpperLimbRuntimeBilateralIkSolution solution,
            out SeatedHandSide failedSide,
            out string rejectionReason)
        {
            solution = default;
            failedSide = SeatedHandSide.Unspecified;
            rejectionReason = string.Empty;
            if (leftRequest.geometry.side != SeatedHandSide.Left)
            {
                failedSide = SeatedHandSide.Left;
                rejectionReason = "The bilateral left IK request must contain left-arm geometry.";
                return false;
            }
            if (rightRequest.geometry.side != SeatedHandSide.Right)
            {
                failedSide = SeatedHandSide.Right;
                rejectionReason = "The bilateral right IK request must contain right-arm geometry.";
                return false;
            }

            if (!TrySolveWristTarget(leftRequest, rom, options,
                    out UpperLimbRuntimeIkSolution left, out rejectionReason))
            {
                failedSide = SeatedHandSide.Left;
                solution.left = left;
                return false;
            }
            if (!TrySolveWristTarget(rightRequest, rom, options,
                    out UpperLimbRuntimeIkSolution right, out rejectionReason))
            {
                failedSide = SeatedHandSide.Right;
                left.accepted = false;
                left.jointAnglesRad = default;
                solution.left = left;
                solution.right = right;
                return false;
            }

            solution = new UpperLimbRuntimeBilateralIkSolution
            {
                accepted = true,
                left = left,
                right = right
            };
            return true;
        }

        /// <summary>Reads the shared motion derivatives for one arm.</summary>
        public bool TryGetMotionDynamics(
            SeatedHandSide side,
            out UpperLimbJointAnglesRadians velocity,
            out UpperLimbJointAnglesRadians acceleration)
        {
            velocity = default;
            acceleration = default;
            SideState state = GetSideState(side);
            if (state == null)
                return false;
            velocity = state.motionVelocity;
            acceleration = state.motionAcceleration;
            return true;
        }

        /// <summary>Clears one arm's motion history without changing its pose.</summary>
        public bool ResetMotionDynamics(SeatedHandSide side)
        {
            SideState state = GetSideState(side);
            if (state == null)
                return false;
            state.motionVelocity = default;
            state.motionAcceleration = default;
            return true;
        }

        /// <summary>Clears both arm motion histories without changing either pose.</summary>
        public void ResetBilateralMotionDynamics()
        {
            ResetMotionDynamics(SeatedHandSide.Left);
            ResetMotionDynamics(SeatedHandSide.Right);
        }

        /// <summary>
        /// Stops one arm's trajectory and records its deceleration without
        /// changing the opposite arm's motion state.
        /// </summary>
        public bool StopMotionForSide(SeatedHandSide side, float deltaTimeSeconds)
        {
            SideState state = GetSideState(side);
            if (state == null)
                return false;
            if (!IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
            {
                ResetMotionDynamics(side);
                return true;
            }

            float accelerationScale = -1f / deltaTimeSeconds;
            if (!IsFinite(accelerationScale))
            {
                ResetMotionDynamics(side);
                return true;
            }

            StopMotion(state, accelerationScale);
            return true;
        }

        /// <summary>
        /// Stops both trajectories and reports the deceleration from the
        /// previous velocities, preserving collision-hold trace semantics.
        /// </summary>
        public void StopBilateralMotion(float deltaTimeSeconds)
        {
            if (!IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
            {
                ResetBilateralMotionDynamics();
                return;
            }

            float accelerationScale = -1f / deltaTimeSeconds;
            if (!IsFinite(accelerationScale))
            {
                ResetBilateralMotionDynamics();
                return;
            }
            StopMotion(_left, accelerationScale);
            StopMotion(_right, accelerationScale);
        }

        static void StopMotion(SideState state, float accelerationScale)
        {
            UpperLimbJointAnglesRadians acceleration =
                ScaleAngles(state.motionVelocity, accelerationScale);
            state.motionVelocity = default;
            state.motionAcceleration = acceleration.IsFinite ? acceleration : default;
        }

        static UpperLimbJointAnglesRadians ScaleAngles(
            UpperLimbJointAnglesRadians angles, float scale)
        {
            UpperLimbJointAnglesRadians result = default;
            for (int dof = 0; dof < 10; dof++)
                result = result.With(dof, angles.Get(dof) * scale);
            return result;
        }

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

            if (!targetAdmission(frame.side, frame.jointAnglesRad,
                    out UpperLimbJointAnglesRadians accepted, out bool wasClamped,
                    out string rejectionReason) || !accepted.IsFinite)
            {
                if (string.IsNullOrWhiteSpace(rejectionReason))
                    rejectionReason = "The source frame was not admitted by the consumer rig.";
                transition = CreateRejectedTransition(frame, maximumSilenceS,
                    receivedAtS, rejectionReason, false);
                return false;
            }

            transition = CommitAcceptedJointInputFrame(state, frame,
                maximumSilenceS, receivedAtS, hasActiveHandControls, accepted, wasClamped);
            return true;
        }

        /// <summary>
        /// Validates and commits both side watermarks only after one paired rig
        /// callback admits both targets. Any failed frame, watermark, or target
        /// rejects the pair without advancing either stream.
        /// </summary>
        public bool TrySubmitBilateralJointInputFrames(
            UpperLimbJointInputFrame leftFrame,
            UpperLimbJointInputFrame rightFrame,
            double leftMaximumSilenceS,
            double rightMaximumSilenceS,
            double receivedAtS,
            bool consumerReady,
            bool leftHasActiveHandControls,
            bool rightHasActiveHandControls,
            UpperLimbRuntimeBilateralTargetAdmission targetAdmission,
            out UpperLimbRuntimeTransition leftTransition,
            out UpperLimbRuntimeTransition rightTransition)
        {
            leftTransition = default;
            rightTransition = default;

            string leftError = leftFrame.side != SeatedHandSide.Left
                ? "The bilateral left frame must identify the left side."
                : string.Empty;
            bool leftValid = leftError.Length == 0 &&
                TryValidateJointInputFrame(leftFrame, leftMaximumSilenceS,
                    receivedAtS, out leftError);
            string rightError = rightFrame.side != SeatedHandSide.Right
                ? "The bilateral right frame must identify the right side."
                : string.Empty;
            bool rightValid = rightError.Length == 0 &&
                TryValidateJointInputFrame(rightFrame, rightMaximumSilenceS,
                    receivedAtS, out rightError);
            if (!leftValid || !rightValid)
            {
                leftTransition = CreateRejectedTransition(leftFrame, leftMaximumSilenceS,
                    receivedAtS, leftValid
                        ? "The bilateral input pair was rejected because the right frame was invalid."
                        : leftError, true);
                rightTransition = CreateRejectedTransition(rightFrame, rightMaximumSilenceS,
                    receivedAtS, rightValid
                        ? "The bilateral input pair was rejected because the left frame was invalid."
                        : rightError, true);
                return false;
            }

            if (!consumerReady)
            {
                const string reason = "Upper-limb controller is not ready to accept a bilateral source-frame pair.";
                leftTransition = CreateRejectedTransition(leftFrame, leftMaximumSilenceS,
                    receivedAtS, reason, true);
                rightTransition = CreateRejectedTransition(rightFrame, rightMaximumSilenceS,
                    receivedAtS, reason, true);
                return false;
            }

            if (!TryValidateWatermark(_left, leftFrame, leftMaximumSilenceS, out leftError) ||
                !TryValidateWatermark(_right, rightFrame, rightMaximumSilenceS, out rightError))
            {
                string normalizedLeftError = string.IsNullOrWhiteSpace(leftError)
                    ? "The bilateral input pair was rejected because the right watermark was invalid."
                    : leftError;
                string normalizedRightError = string.IsNullOrWhiteSpace(rightError)
                    ? "The bilateral input pair was rejected because the left watermark was invalid."
                    : rightError;
                leftTransition = CreateRejectedTransition(leftFrame, leftMaximumSilenceS,
                    receivedAtS, normalizedLeftError, true);
                rightTransition = CreateRejectedTransition(rightFrame, rightMaximumSilenceS,
                    receivedAtS, normalizedRightError, true);
                return false;
            }

            if (targetAdmission == null)
            {
                const string reason = "No atomic bilateral rig target-admission callback is bound.";
                leftTransition = CreateRejectedTransition(leftFrame, leftMaximumSilenceS,
                    receivedAtS, reason, true);
                rightTransition = CreateRejectedTransition(rightFrame, rightMaximumSilenceS,
                    receivedAtS, reason, true);
                return false;
            }

            bool admitted = targetAdmission(
                leftFrame.jointAnglesRad,
                rightFrame.jointAnglesRad,
                out UpperLimbJointAnglesRadians acceptedLeft,
                out bool leftWasClamped,
                out UpperLimbJointAnglesRadians acceptedRight,
                out bool rightWasClamped,
                out string rejectionReason);
            if (!admitted || !acceptedLeft.IsFinite || !acceptedRight.IsFinite)
            {
                bool requiresGenericRejection = string.IsNullOrWhiteSpace(rejectionReason);
                if (requiresGenericRejection)
                    rejectionReason = "The consumer rig did not atomically admit both bilateral targets.";
                leftTransition = CreateRejectedTransition(leftFrame, leftMaximumSilenceS,
                    receivedAtS, rejectionReason, requiresGenericRejection);
                rightTransition = CreateRejectedTransition(rightFrame, rightMaximumSilenceS,
                    receivedAtS, rejectionReason, requiresGenericRejection);
                return false;
            }

            leftTransition = CommitAcceptedJointInputFrame(
                _left, leftFrame, leftMaximumSilenceS, receivedAtS,
                leftHasActiveHandControls, acceptedLeft, leftWasClamped);
            rightTransition = CommitAcceptedJointInputFrame(
                _right, rightFrame, rightMaximumSilenceS, receivedAtS,
                rightHasActiveHandControls, acceptedRight, rightWasClamped);
            return true;
        }

        static UpperLimbRuntimeTransition CommitAcceptedJointInputFrame(
            SideState state,
            UpperLimbJointInputFrame frame,
            double maximumSilenceS,
            double receivedAtS,
            bool hasActiveHandControls,
            UpperLimbJointAnglesRadians accepted,
            bool wasClamped)
        {
            bool hadPreviousFrame = state.hasWatermark;
            bool sourceChanged = hadPreviousFrame &&
                (!IsSameInputStream(state.lastFrame, frame) ||
                 frame.epoch > state.lastFrame.epoch || state.requireNewEpoch);
            UpperLimbInputProvenance previousProvenance = hadPreviousFrame
                ? state.lastFrame.provenance : frame.provenance;
            bool wasStale = state.stale;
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
            var transition = new UpperLimbRuntimeTransition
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
            return transition;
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
                !frame.jointAnglesRad.IsFinite ||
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
        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        static bool IsValidRotation(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;
    }
}
