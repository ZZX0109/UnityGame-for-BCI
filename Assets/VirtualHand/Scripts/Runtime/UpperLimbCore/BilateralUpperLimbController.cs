using System;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Bilateral source adapter for joint-space and wrist-target control. The
    /// FullBodyPoseController remains the sole skeleton writer; hand controls
    /// and wrist provenance enter through the existing Host and Router grant.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Bilateral Controller")]
    [DisallowMultipleComponent]
    public sealed class BilateralUpperLimbController : MonoBehaviour
    {
        [Header("Existing rig and hand system")]
        public FullBodyPoseController bodyController;
        public VirtualHandHost handHost;
        [Tooltip("Coordinate frame used by HandInputRouter wrist samples. Leave at unit scale.")]
        public Transform trackingOrigin;
        [Tooltip("The same pelvis/body reference used by FullBodyPoseController.")]
        public Transform bodySpace;

        [Header("Control profile")]
        public UpperLimbRomProfile romProfile = UpperLimbRomProfile.LabDefault;
        public UpperLimbIkOptions ikOptions = UpperLimbIkOptions.Default;
        [Min(0f)] public float maximumJointSpeedDegPerSecond = 240f;
        public UpperLimbInputProvenance inputProvenance = UpperLimbInputProvenance.Simulated;
        public string sourceId = "Neuralife.UpperLimbCore.Lab";
        public bool applyNaturalSeatedPoseOnStart = true;

        [Header("Joint state")]
        public UpperLimbJointAngles leftTarget;
        public UpperLimbJointAngles rightTarget;

        [Header("Independent finger control")]
        [SerializeField] float[] leftControls20 = new float[20];
        [SerializeField] float[] rightControls20 = new float[20];

        AuthorizedHandInputGrant _grant;
        UpperLimbJointAngles _leftCurrent;
        UpperLimbJointAngles _rightCurrent;
        UpperLimbMotionFrame _leftFrame;
        UpperLimbMotionFrame _rightFrame;
        long _leftEpoch;
        long _rightEpoch;
        long _leftRevision;
        long _rightRevision;
        double _leftTimestamp;
        double _rightTimestamp;
        bool _started;
        bool _leftReady;
        bool _rightReady;
        bool _leftAdmission;
        bool _rightAdmission;
        bool _leftHasIkTarget;
        bool _rightHasIkTarget;
        Vector3 _leftIkTarget;
        Vector3 _rightIkTarget;
        Quaternion _leftIkRotation = Quaternion.identity;
        Quaternion _rightIkRotation = Quaternion.identity;
        UpperLimbIkStatus _leftIkStatus;
        UpperLimbIkStatus _rightIkStatus;
        UpperLimbInputProvenance _replayOriginalProvenance = UpperLimbInputProvenance.Unknown;
        string _replayOriginalSourceId = string.Empty;
        string _lastAdmissionError = string.Empty;

        public bool IsReady => _grant != null && bodyController && handHost &&
            bodySpace && trackingOrigin && romProfile.IsValid && ikOptions.IsValid;
        public bool LeftHandInputAccepted => _leftAdmission;
        public bool RightHandInputAccepted => _rightAdmission;
        public string LastAdmissionError => _lastAdmissionError;
        public UpperLimbJointAngles LeftCurrent => _leftCurrent;
        public UpperLimbJointAngles RightCurrent => _rightCurrent;
        public UpperLimbMotionFrame LeftFrame => _leftFrame;
        public UpperLimbMotionFrame RightFrame => _rightFrame;
        public event Action<UpperLimbMotionFrame> MotionFrameProduced;

        void Start()
        {
            ResolveReferences();
            if (applyNaturalSeatedPoseOnStart && bodyController)
                bodyController.ApplyPose(FullBodyPoseController.PoseNaturalSeated);
            _leftCurrent = romProfile.Clamp(leftTarget, out _);
            _rightCurrent = romProfile.Clamp(rightTarget, out _);
            _leftReady = _rightReady = true;
            _started = true;
            TryAcquireGrant();
        }

        void OnDisable() => ReleaseGrant();

        void OnDestroy() => ReleaseGrant();

        void Update()
        {
            if (!_started || !ResolveReferences() || !EnsureGrant())
                return;
            if (!bodyController || !bodySpace || !trackingOrigin ||
                !romProfile.IsValid || !ikOptions.IsValid ||
                !IsUnitScale(trackingOrigin.lossyScale))
            {
                _lastAdmissionError = "Controller references, ROM/IK settings, or unit-scale input coordinates are invalid.";
                return;
            }

            float dt = Time.deltaTime;
            if (!(dt > 0f) || float.IsNaN(dt) || float.IsInfinity(dt))
                return;

            float maxDelta = Mathf.Max(0f, maximumJointSpeedDegPerSecond) * dt;
            if (_leftReady)
                _leftCurrent = MoveToward(_leftCurrent, romProfile.Clamp(leftTarget, out _), maxDelta);
            if (_rightReady)
                _rightCurrent = MoveToward(_rightCurrent, romProfile.Clamp(rightTarget, out _), maxDelta);

            ApplySide(SeatedHandSide.Left, _leftCurrent, ref _leftRevision,
                ref _leftTimestamp, ref _leftAdmission, out _leftFrame);
            ApplySide(SeatedHandSide.Right, _rightCurrent, ref _rightRevision,
                ref _rightTimestamp, ref _rightAdmission, out _rightFrame);
        }

        /// <summary>Sets one side's target joint values; the other side is untouched.</summary>
        public bool TrySetJointAngles(SeatedHandSide side, UpperLimbJointAngles requested,
                                      out UpperLimbJointAngles accepted, out bool wasClamped)
        {
            accepted = default;
            wasClamped = false;
            if (!IsReady || !requested.IsFinite ||
                (side != SeatedHandSide.Left && side != SeatedHandSide.Right))
                return false;
            accepted = romProfile.Clamp(requested, out wasClamped);
            if (side == SeatedHandSide.Left)
            {
                leftTarget = accepted;
                _leftReady = true;
                _leftHasIkTarget = false;
                _leftIkStatus = UpperLimbIkStatus.InvalidInput;
            }
            else
            {
                rightTarget = accepted;
                _rightReady = true;
                _rightHasIkTarget = false;
                _rightIkStatus = UpperLimbIkStatus.InvalidInput;
            }
            return true;
        }

        /// <summary>Sets both sides independently in the same update interval.</summary>
        public bool TrySetBilateralJointAngles(
            UpperLimbJointAngles left, UpperLimbJointAngles right,
            out bool leftWasClamped, out bool rightWasClamped)
        {
            leftWasClamped = rightWasClamped = false;
            if (!TrySetJointAngles(SeatedHandSide.Left, left, out _, out leftWasClamped))
                return false;
            return TrySetJointAngles(SeatedHandSide.Right, right, out _, out rightWasClamped);
        }

        /// <summary>
        /// Solves a target in body-space metres. The requested pose and the
        /// reachable target remain available separately in the returned record.
        /// </summary>
        public bool TrySetWristTarget(
            SeatedHandSide side, Vector3 targetBodyM, Quaternion targetRotationBody,
            out UpperLimbIkResult result)
        {
            result = default;
            if (!IsReady || !bodyController || !targetRotationBody.IsFinite())
                return false;
            if (!bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry))
                return false;
            UpperLimbJointAngles initial = side == SeatedHandSide.Left ? _leftCurrent : _rightCurrent;
            result = UpperLimbKinematics.SolveInverse(
                geometry, romProfile, initial, targetBodyM, targetRotationBody, ikOptions);
            if (!result.IsValid)
                return false;
            if (!TrySetJointAngles(side, result.jointAngles, out _, out _))
                return false;
            if (side == SeatedHandSide.Left)
            {
                _leftHasIkTarget = true;
                _leftIkTarget = targetBodyM;
                _leftIkRotation = targetRotationBody.normalized;
                _leftIkStatus = result.status;
            }
            else
            {
                _rightHasIkTarget = true;
                _rightIkTarget = targetBodyM;
                _rightIkRotation = targetRotationBody.normalized;
                _rightIkStatus = result.status;
            }
            return true;
        }

        /// <summary>
        /// Sets the existing 20 normalized hand channels without writing a hand
        /// transform. The next Host/Router tick remains their sole production writer.
        /// </summary>
        public bool TrySetHandControls(SeatedHandSide side, float[] controls20)
        {
            if (controls20 == null || controls20.Length != 20 ||
                (side != SeatedHandSide.Left && side != SeatedHandSide.Right))
                return false;
            var copy = new float[20];
            for (int i = 0; i < copy.Length; i++)
            {
                float value = controls20[i];
                if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f || value > 1f)
                    return false;
                copy[i] = value;
            }
            if (side == SeatedHandSide.Left) leftControls20 = copy;
            else rightControls20 = copy;
            return true;
        }

        public bool TrySetInputProvenance(UpperLimbInputProvenance provenance)
        {
            if (provenance != UpperLimbInputProvenance.Preset &&
                provenance != UpperLimbInputProvenance.Simulated &&
                provenance != UpperLimbInputProvenance.Replay)
                return false;
            if (inputProvenance == provenance)
                return true;
            ReleaseGrant();
            inputProvenance = provenance;
            _replayOriginalProvenance = UpperLimbInputProvenance.Unknown;
            _replayOriginalSourceId = string.Empty;
            TryAcquireGrant();
            return _grant != null;
        }

        /// <summary>Records the provenance carried by a replay file without claiming it is live input.</summary>
        public bool TrySetReplayMetadata(
            UpperLimbInputProvenance originalProvenance, string originalSourceId)
        {
            if (inputProvenance != UpperLimbInputProvenance.Replay ||
                originalProvenance == UpperLimbInputProvenance.Unknown ||
                string.IsNullOrWhiteSpace(originalSourceId))
                return false;
            _replayOriginalProvenance = originalProvenance;
            _replayOriginalSourceId = originalSourceId.Trim();
            return true;
        }

        /// <summary>Returns this side's latest versioned output/provenance record.</summary>
        public bool TryGetMotionFrame(SeatedHandSide side, out UpperLimbMotionFrame frame)
        {
            frame = default;
            if (side == SeatedHandSide.Left && _leftFrame.schemaVersion > 0)
            {
                frame = _leftFrame;
                return true;
            }
            if (side == SeatedHandSide.Right && _rightFrame.schemaVersion > 0)
            {
                frame = _rightFrame;
                return true;
            }
            return false;
        }

        bool ResolveReferences()
        {
            if (!bodyController) bodyController = GetComponent<FullBodyPoseController>();
            if (!handHost) handHost = GetComponent<VirtualHandHost>();
            if (!bodySpace && bodyController) bodySpace = bodyController.bodySpace;
            if (!trackingOrigin && handHost) trackingOrigin = handHost.transform;
            return bodyController && handHost && bodySpace && trackingOrigin;
        }

        bool EnsureGrant() => _grant != null || TryAcquireGrant();

        bool TryAcquireGrant()
        {
            if (!handHost || !handHost.isActiveAndEnabled || _grant != null)
                return _grant != null;
            if (inputProvenance != UpperLimbInputProvenance.Preset &&
                inputProvenance != UpperLimbInputProvenance.Simulated &&
                inputProvenance != UpperLimbInputProvenance.Replay)
            {
                _lastAdmissionError = "This adapter accepts only PRESET, SIMULATED, or REPLAY input; sensor claims require a measured device source.";
                return false;
            }
            AuthorizedHandInputSource source = inputProvenance == UpperLimbInputProvenance.Replay
                ? AuthorizedHandInputSource.Replay : AuthorizedHandInputSource.Manual;
            if (!handHost.TryAuthorizeSoftwareInput(source, sourceId,
                    out AuthorizedHandInputGrant grant, out AuthorizedHandInputDecision decision))
            {
                _lastAdmissionError = decision.Detail;
                return false;
            }
            _grant = grant;
            _leftEpoch++;
            _rightEpoch++;
            _leftRevision = _rightRevision = 0;
            _leftTimestamp = _rightTimestamp = 0d;
            return true;
        }

        void ReleaseGrant()
        {
            if (_grant == null)
                return;
            if (handHost)
            {
                handHost.EndAuthorizedInput(_grant, SeatedHandSide.Left);
                handHost.EndAuthorizedInput(_grant, SeatedHandSide.Right);
                handHost.RevokeAuthorizedInput(_grant);
            }
            _grant = null;
            _leftAdmission = _rightAdmission = false;
        }

        void ApplySide(SeatedHandSide side, UpperLimbJointAngles current,
                       ref long revision, ref double lastTimestamp,
                       ref bool handAdmission, out UpperLimbMotionFrame frame)
        {
            frame = default;
            if (!bodyController.TryGetUpperLimbGeometry(
                    side, out UpperLimbArmGeometry geometry) ||
                !UpperLimbKinematics.TryForward(
                    geometry, current, romProfile, out UpperLimbKinematicPose pose,
                    out bool limited))
            {
                _lastAdmissionError = side + " arm geometry or joint state is invalid.";
                return;
            }

            Vector3 worldWrist = bodySpace.TransformPoint(pose.wristPositionBodyM);
            Quaternion worldRotation = bodySpace.rotation * pose.wristRotationBody;
            Vector3 inputPosition = trackingOrigin.InverseTransformPoint(worldWrist);
            Quaternion inputRotation = Quaternion.Inverse(trackingOrigin.rotation) * worldRotation;
            float[] controls = side == SeatedHandSide.Left ? leftControls20 : rightControls20;
            if (!IsValidControls(controls))
            {
                _lastAdmissionError = side + " hand controls must remain 20 finite normalized values.";
                handAdmission = false;
                return;
            }

            double timestamp = Time.realtimeSinceStartupAsDouble;
            if (timestamp <= lastTimestamp)
                timestamp = lastTimestamp + 0.000001d;
            lastTimestamp = timestamp;
            revision++;
            long epoch = side == SeatedHandSide.Left ? _leftEpoch : _rightEpoch;
            string laneSourceId = sourceId.Trim();
            AuthorizedHandInputSource source = inputProvenance == UpperLimbInputProvenance.Replay
                ? AuthorizedHandInputSource.Replay : AuthorizedHandInputSource.Manual;
            var input = new AuthorizedHandInputFrame(
                side, source, laneSourceId, epoch, revision, timestamp,
                controls, true, inputPosition, inputRotation);
            handAdmission = handHost.TrySubmitAuthorizedInput(
                _grant, input, out AuthorizedHandInputDecision decision);
            if (!handAdmission)
            {
                _lastAdmissionError = decision.Detail;
                return;
            }

            if (!bodyController.TryApplyUpperLimbJointAngles(
                    side, current, romProfile, out pose, out limited))
            {
                handAdmission = false;
                _lastAdmissionError = side + " arm rig could not accept the admitted state.";
                return;
            }
            _lastAdmissionError = string.Empty;

            frame = new UpperLimbMotionFrame
            {
                schemaVersion = 1,
                side = side,
                epoch = epoch,
                revision = revision,
                timestampS = timestamp,
                provenance = inputProvenance,
                originalProvenance = inputProvenance == UpperLimbInputProvenance.Replay
                    ? _replayOriginalProvenance : inputProvenance,
                sourceId = sourceId.Trim(),
                originalSourceId = inputProvenance == UpperLimbInputProvenance.Replay
                    ? _replayOriginalSourceId : sourceId.Trim(),
                confidence = 1f,
                hasPose = true,
                isValid = true,
                isJointLimited = limited,
                hasMeasuredInput = inputProvenance == UpperLimbInputProvenance.SensorMeasured ||
                    (inputProvenance == UpperLimbInputProvenance.Replay &&
                     _replayOriginalProvenance == UpperLimbInputProvenance.SensorMeasured),
                hasEndEffectorTarget = side == SeatedHandSide.Left ? _leftHasIkTarget : _rightHasIkTarget,
                ikStatus = side == SeatedHandSide.Left ? _leftIkStatus : _rightIkStatus,
                jointAngles = current,
                requestedWristBodyM = side == SeatedHandSide.Left
                    ? (_leftHasIkTarget ? _leftIkTarget : pose.wristPositionBodyM)
                    : (_rightHasIkTarget ? _rightIkTarget : pose.wristPositionBodyM),
                solvedWristBodyM = pose.wristPositionBodyM,
                wristRotationBody = pose.wristRotationBody,
                positionResidualM = Vector3.Distance(
                    side == SeatedHandSide.Left
                        ? (_leftHasIkTarget ? _leftIkTarget : pose.wristPositionBodyM)
                        : (_rightHasIkTarget ? _rightIkTarget : pose.wristPositionBodyM),
                    pose.wristPositionBodyM),
                orientationResidualDeg = Quaternion.Angle(
                    side == SeatedHandSide.Left
                        ? (_leftHasIkTarget ? _leftIkRotation : pose.wristRotationBody)
                        : (_rightHasIkTarget ? _rightIkRotation : pose.wristRotationBody),
                    pose.wristRotationBody)
            };
            MotionFrameProduced?.Invoke(frame);
        }

        static UpperLimbJointAngles MoveToward(
            UpperLimbJointAngles current, UpperLimbJointAngles target, float maxDeltaDeg)
        {
            UpperLimbJointAngles result = current;
            for (int i = 0; i < 7; i++)
                result = result.With(i, Mathf.MoveTowards(current.Get(i), target.Get(i), maxDeltaDeg));
            return result;
        }

        static bool IsValidControls(float[] controls)
        {
            if (controls == null || controls.Length != 20)
                return false;
            for (int i = 0; i < controls.Length; i++)
                if (float.IsNaN(controls[i]) || float.IsInfinity(controls[i]) ||
                    controls[i] < 0f || controls[i] > 1f)
                    return false;
            return true;
        }

        static bool IsUnitScale(Vector3 scale) =>
            Mathf.Abs(scale.x - 1f) <= 0.001f && Mathf.Abs(scale.y - 1f) <= 0.001f &&
            Mathf.Abs(scale.z - 1f) <= 0.001f;
    }

    static class UpperLimbQuaternionValidation
    {
        public static bool IsFinite(this Quaternion value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z) &&
            !float.IsNaN(value.w) && !float.IsInfinity(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;
    }
}
