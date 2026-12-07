using System;
using UnityEngine;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// Additive measured-geometry and joint-output seam for the existing full-body
    /// bone writer. No second component writes arm bones.
    /// </summary>
    public sealed partial class FullBodyPoseController
    {
        const string SharedPoseTargetSourceId = "Neuralife.FullBodyPoseController.Posture";

        [Header("Optional clavicle mapping")]
        [Tooltip("Optional clavicle transform. When omitted, only a direct parent named clavicle_l is detected.")]
        public Transform leftClavicle;
        [Tooltip("Optional clavicle transform. When omitted, only a direct parent named clavicle_r is detected.")]
        public Transform rightClavicle;

        [Header("Optional anatomical joint-axis calibration")]
        [Tooltip("Axes are in the frames named by each field. Leave disabled to use explicitly approximate rig-derived axes.")]
        public UpperLimbSideAxisCalibration leftJointAxisCalibration;
        public UpperLimbSideAxisCalibration rightJointAxisCalibration;

        UpperLimbArmGeometry _leftUpperLimbGeometry;
        UpperLimbArmGeometry _rightUpperLimbGeometry;
        bool _hasLeftUpperLimbGeometry;
        bool _hasRightUpperLimbGeometry;
        UpperLimbJointAngles _leftContinuousJointAngles;
        UpperLimbJointAngles _rightContinuousJointAngles;
        bool _leftContinuousControlActive;
        bool _rightContinuousControlActive;
        public string LastUpperLimbAxisCalibrationError { get; private set; }
        Transform _leftClavicleRestTransform;
        Transform _rightClavicleRestTransform;
        Quaternion _leftClavicleRestLocal = Quaternion.identity;
        Quaternion _rightClavicleRestLocal = Quaternion.identity;
        BilateralUpperLimbController _sharedUpperLimbRuntime;

        bool IsSharedUpperLimbRuntimeDriving(SeatedHandSide side)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            BilateralUpperLimbController runtime = ResolveSharedUpperLimbRuntime();
            // An enabled shared controller owns the bone chain even while its
            // input route is temporarily unavailable. Falling back to this
            // class's direct pose writer during that gap breaks continuity and
            // makes two systems alternately author the same bones.
            return runtime && runtime.isActiveAndEnabled;
        }

        BilateralUpperLimbController ResolveSharedUpperLimbRuntime()
        {
            if (_sharedUpperLimbRuntime)
                return _sharedUpperLimbRuntime;
            _sharedUpperLimbRuntime = GetComponent<BilateralUpperLimbController>();
            if (!_sharedUpperLimbRuntime)
                _sharedUpperLimbRuntime = GetComponentInParent<BilateralUpperLimbController>();
            if (!_sharedUpperLimbRuntime)
                _sharedUpperLimbRuntime = GetComponentInChildren<BilateralUpperLimbController>(true);
            return _sharedUpperLimbRuntime;
        }

        void ApplyRuntimePostureTargets()
        {
            BilateralUpperLimbController runtime = ResolveSharedUpperLimbRuntime();
            if (!runtime || !runtime.isActiveAndEnabled || !runtime.IsReady)
                return;

            ApplyRuntimePostureTarget(runtime, SeatedHandSide.Left, _leftSolution, leftWrist);
            ApplyRuntimePostureTarget(runtime, SeatedHandSide.Right, _rightSolution, rightWrist);
        }

        void ApplyRuntimePostureTarget(
            BilateralUpperLimbController runtime, SeatedHandSide side,
            SeatedArmSolver.Solution solution, Transform wrist)
        {
            bool alreadyOwnsPostureTarget =
                runtime.IsWristTargetInputSource(side, SharedPoseTargetSourceId);
            if (runtime.HasActiveMotionCommand(side) && !alreadyOwnsPostureTarget)
                return;
            if (!solution.IsValid || !wrist)
                return;

            Vector3 targetWorldM = PelvisOrigin + transform.rotation * solution.SolvedWristPositionMeters;
            runtime.TrySetWristTargetWorld(side, targetWorldM, wrist.rotation,
                UpperLimbInputProvenance.KinematicInference,
                SharedPoseTargetSourceId, out _);
        }

        /// <summary>Returns the measured metric geometry for one bound arm.</summary>
        public bool TryGetUpperLimbGeometry(SeatedHandSide side, out UpperLimbArmGeometry geometry)
        {
            geometry = default;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;

            bool cached = side == SeatedHandSide.Left
                ? _hasLeftUpperLimbGeometry : _hasRightUpperLimbGeometry;
            if (cached)
            {
                geometry = side == SeatedHandSide.Left
                    ? _leftUpperLimbGeometry : _rightUpperLimbGeometry;
                return geometry.IsValid;
            }

            Transform upper = side == SeatedHandSide.Left ? leftUpperArm : rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? leftElbow : rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? leftWrist : rightWrist;
            Transform space = bodySpace ? bodySpace : transform;
            Transform clavicle = ResolveUpperLimbClavicle(side, upper);
            if (!upper || !elbow || !wrist || !elbow.IsChildOf(upper) || !wrist.IsChildOf(elbow))
                return false;

            Vector3 upperSegmentWorld = elbow.position - upper.position;
            Vector3 forearmSegmentWorld = wrist.position - elbow.position;
            float upperLength = upperSegmentWorld.magnitude;
            float forearmLength = forearmSegmentWorld.magnitude;
            if (!IsFinite(upperLength) || !IsFinite(forearmLength) ||
                upperLength <= 0.001f || forearmLength <= 0.001f)
                return false;

            float sideSign = side == SeatedHandSide.Right ? 1f : -1f;
            Vector3 neutralUpperDirection = space.InverseTransformDirection(upperSegmentWorld).normalized;
            Vector3 capturedForearmDirection = space.InverseTransformDirection(forearmSegmentWorld).normalized;
            float restElbowFlexionDeg = Vector3.Angle(neutralUpperDirection, capturedForearmDirection);
            Vector3 elbowAxis = Vector3.Cross(neutralUpperDirection, capturedForearmDirection);
            if (elbowAxis.sqrMagnitude < 0.000001f)
            {
                Vector3 forwardInBendPlane = Vector3.ProjectOnPlane(Vector3.forward, neutralUpperDirection);
                if (forwardInBendPlane.sqrMagnitude < 0.000001f)
                    forwardInBendPlane = Vector3.ProjectOnPlane(Vector3.right, neutralUpperDirection);
                elbowAxis = Vector3.Cross(neutralUpperDirection, forwardInBendPlane);
            }
            if (elbowAxis.sqrMagnitude < 0.000001f)
                return false;
            elbowAxis.Normalize();

            Quaternion bodyRotationInverse = Quaternion.Inverse(space.rotation);
            Quaternion neutralUpperRotation = bodyRotationInverse * upper.rotation;
            Quaternion capturedForearmRotation = bodyRotationInverse * elbow.rotation;
            Quaternion neutralForearmRotation = Quaternion.FromToRotation(
                capturedForearmDirection, neutralUpperDirection) * capturedForearmRotation;
            Quaternion neutralHandRotation = bodyRotationInverse * wrist.rotation;
            Vector3 upperSegmentBody = neutralUpperDirection * upperLength;
            Vector3 forearmSegmentBody = capturedForearmDirection * forearmLength;
            Vector3 reachAxis = upperSegmentBody + forearmSegmentBody;
            Vector3 stablePole = Vector3.ProjectOnPlane(upperSegmentBody, reachAxis);
            if (stablePole.sqrMagnitude > 0.000001f)
                stablePole.Normalize();
            else
                stablePole = Vector3.back;

            bool supportsClavicle = clavicle && upper.parent == clavicle;
            if (supportsClavicle)
                CaptureUpperLimbClavicleRest(side, clavicle);

            geometry = new UpperLimbArmGeometry
            {
                side = side,
                shoulderPositionBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(space, upper.position),
                supportsClavicleArticulation = supportsClavicle,
                claviclePivotPositionBodyM = supportsClavicle
                    ? UpperLimbCoordinateFrames.WorldToBodyPosition(space, clavicle.position)
                    : Vector3.zero,
                neutralClavicleRotationBody = supportsClavicle
                    ? bodyRotationInverse * clavicle.rotation
                    : Quaternion.identity,
                clavicleProtractionAxisBody = Vector3.down * sideSign,
                clavicleElevationAxisBody = Vector3.forward * sideSign,
                clavicleAxialRotationAxisBody = Vector3.right * sideSign,
                upperArmLengthM = upperLength,
                forearmLengthM = forearmLength,
                restElbowFlexionDeg = restElbowFlexionDeg,
                neutralUpperDirectionBody = neutralUpperDirection,
                neutralForearmDirectionBody = neutralUpperDirection,
                upperArmSegmentVectorLocalM = upper.InverseTransformDirection(upperSegmentWorld),
                forearmSegmentVectorLocalM = elbow.InverseTransformDirection(forearmSegmentWorld),
                neutralUpperRotationBody = neutralUpperRotation,
                neutralForearmRotationBody = neutralForearmRotation,
                neutralHandRelativeRotation = Quaternion.Inverse(capturedForearmRotation) * neutralHandRotation,
                shoulderFlexionAxisBody = Vector3.left,
                shoulderAbductionAxisBody = Vector3.forward * sideSign,
                shoulderRotationAxisBody = neutralUpperDirection * sideSign,
                elbowFlexionAxisBody = elbowAxis,
                forearmLongAxisLocal = elbow.InverseTransformDirection(forearmSegmentWorld).normalized,
                wristFlexionAxisLocal = wrist.InverseTransformDirection(space.TransformDirection(Vector3.left)).normalized,
                wristDeviationAxisLocal = wrist.InverseTransformDirection(space.TransformDirection(Vector3.forward * sideSign)).normalized,
                stableElbowPoleBody = stablePole,
                axisCalibrationProvenance = UpperLimbAxisCalibrationProvenance.RigDerivedApproximation,
                axisCalibrationId = "Neuralife.FullBodyPoseController.RigDerivedAxes.v1",
                axisCalibrationEvidenceReference = "Bound skeleton geometry and body-space convention; not anatomical-landmark calibration."
            };

            UpperLimbSideAxisCalibration axisCalibration = side == SeatedHandSide.Left
                ? leftJointAxisCalibration : rightJointAxisCalibration;
            if (axisCalibration.enabled)
            {
                if (!axisCalibration.TryApply(ref geometry, out string axisError))
                {
                    LastUpperLimbAxisCalibrationError = side + ": " + axisError;
                    geometry = default;
                    return false;
                }
            }
            LastUpperLimbAxisCalibrationError = null;

            if (!geometry.IsValid)
            {
                LastUpperLimbAxisCalibrationError = side + ": computed arm geometry is invalid.";
                geometry = default;
                return false;
            }
            if (side == SeatedHandSide.Left)
            {
                _leftUpperLimbGeometry = geometry;
                _hasLeftUpperLimbGeometry = true;
            }
            else
            {
                _rightUpperLimbGeometry = geometry;
                _hasRightUpperLimbGeometry = true;
            }
            return true;
        }

        /// <summary>
        /// Applies one side's FK output through this existing bone writer. It
        /// changes rotations only; the imported rig's positions and scales remain intact.
        /// </summary>
        public bool TryApplyUpperLimbJointAngles(
            SeatedHandSide side, UpperLimbJointAngles requested,
            UpperLimbRomProfile rom, out UpperLimbKinematicPose pose,
            out bool wasClamped)
        {
            pose = default;
            wasClamped = false;
            if (!TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry) ||
                !UpperLimbKinematics.TryForward(geometry, requested, rom, out pose, out wasClamped))
                return false;

            Transform upper = side == SeatedHandSide.Left ? leftUpperArm : rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? leftElbow : rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? leftWrist : rightWrist;
            Transform space = bodySpace ? bodySpace : transform;
            if (!upper || !elbow || !wrist || !elbow.IsChildOf(upper) || !wrist.IsChildOf(elbow))
                return false;

            if (geometry.supportsClavicleArticulation)
            {
                Transform clavicle = ResolveUpperLimbClavicle(side, upper);
                if (!clavicle || upper.parent != clavicle)
                    return false;
                clavicle.rotation = BlendPoseTransitionRotation(
                    side, clavicle, space.rotation * pose.clavicleRotationBody);
            }
            upper.rotation = BlendPoseTransitionRotation(side, upper,
                space.rotation * pose.upperArmRotationBody);
            elbow.rotation = BlendPoseTransitionRotation(side, elbow,
                space.rotation * pose.forearmRotationBody);
            wrist.rotation = BlendPoseTransitionRotation(side, wrist,
                space.rotation * pose.wristRotationBody);

            var solution = new SeatedArmSolver.Solution
            {
                ReachStatus = SeatedArmReachStatus.Reachable,
                ShoulderPositionMeters = pose.shoulderPositionBodyM,
                ElbowPositionMeters = pose.elbowPositionBodyM,
                WristPositionMeters = pose.wristPositionBodyM,
                SolvedWristPositionMeters = pose.wristPositionBodyM,
                ShoulderToWristMeters = Vector3.Distance(pose.shoulderPositionBodyM, pose.wristPositionBodyM),
                SolvedReachMeters = Vector3.Distance(pose.shoulderPositionBodyM, pose.wristPositionBodyM),
                DisplayWristSeparationMeters = 0f
            };
            if (side == SeatedHandSide.Left)
            {
                _leftContinuousJointAngles = rom.Clamp(requested, out _);
                _leftSolution = solution;
                _leftContinuousControlActive = true;
                _leftPreviousElbow = pose.elbowPositionBodyM;
                _hasLeftPreviousElbow = true;
            }
            else
            {
                _rightContinuousJointAngles = rom.Clamp(requested, out _);
                _rightSolution = solution;
                _rightContinuousControlActive = true;
                _rightPreviousElbow = pose.elbowPositionBodyM;
                _hasRightPreviousElbow = true;
            }
            return true;
        }

        /// <summary>Solves and applies one body-space wrist target.</summary>
        public bool TrySolveAndApplyUpperLimbTarget(
            SeatedHandSide side, UpperLimbJointAngles initial,
            Vector3 wristTargetBodyM, Quaternion wristRotationBody,
            UpperLimbRomProfile rom, UpperLimbIkOptions options,
            out UpperLimbIkResult result)
        {
            result = default;
            if (!TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry))
                return false;
            result = UpperLimbKinematics.SolveInverse(
                geometry, rom, initial, wristTargetBodyM, wristRotationBody, options);
            if (!result.IsValid || !TryApplyUpperLimbJointAngles(
                    side, result.jointAngles, rom, out UpperLimbKinematicPose appliedPose, out _))
                return false;
            result.pose = appliedPose;
            return true;
        }

        public bool TryGetUpperLimbJointAngles(SeatedHandSide side, out UpperLimbJointAngles angles)
        {
            angles = default;
            if (side == SeatedHandSide.Left && _leftContinuousControlActive)
            {
                angles = _leftContinuousJointAngles;
                return true;
            }
            if (side == SeatedHandSide.Right && _rightContinuousControlActive)
            {
                angles = _rightContinuousJointAngles;
                return true;
            }
            return false;
        }

        public void RecaptureUpperLimbNeutral(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left)
            {
                RestoreUpperLimbClavicleRest(side);
                _hasLeftUpperLimbGeometry = false;
                _leftContinuousControlActive = false;
            }
            else if (side == SeatedHandSide.Right)
            {
                RestoreUpperLimbClavicleRest(side);
                _hasRightUpperLimbGeometry = false;
                _rightContinuousControlActive = false;
            }
        }

        void InvalidateUpperLimbGeometry()
        {
            bool leftRuntimeOwnsChain = IsSharedUpperLimbRuntimeDriving(SeatedHandSide.Left);
            bool rightRuntimeOwnsChain = IsSharedUpperLimbRuntimeDriving(SeatedHandSide.Right);
            if (!leftRuntimeOwnsChain)
            {
                RestoreUpperLimbClavicleRest(SeatedHandSide.Left);
                _hasLeftUpperLimbGeometry = false;
                _leftContinuousControlActive = false;
            }
            if (!rightRuntimeOwnsChain)
            {
                RestoreUpperLimbClavicleRest(SeatedHandSide.Right);
                _hasRightUpperLimbGeometry = false;
                _rightContinuousControlActive = false;
            }
            // A seated/standing pose change is a target change, not a new avatar
            // calibration. Re-capturing anatomical axes from a live articulated
            // pose would reinterpret the existing joint angles and snap the arm.
            ResetTrackedElbowContinuity();
        }

        Transform ResolveUpperLimbClavicle(SeatedHandSide side, Transform upper)
        {
            Transform configured = side == SeatedHandSide.Left ? leftClavicle : rightClavicle;
            if (configured)
                return upper && upper.parent == configured ? configured : null;
            if (!upper || !upper.parent)
                return null;
            string expectedName = side == SeatedHandSide.Left ? "clavicle_l" : "clavicle_r";
            if (!string.Equals(upper.parent.name, expectedName, StringComparison.OrdinalIgnoreCase))
                return null;
            if (side == SeatedHandSide.Left) leftClavicle = upper.parent;
            else rightClavicle = upper.parent;
            return upper.parent;
        }

        void CaptureUpperLimbClavicleRest(SeatedHandSide side, Transform clavicle)
        {
            if (!clavicle)
                return;
            if (side == SeatedHandSide.Left)
            {
                if (_leftClavicleRestTransform == clavicle) return;
                _leftClavicleRestTransform = clavicle;
                _leftClavicleRestLocal = clavicle.localRotation;
            }
            else
            {
                if (_rightClavicleRestTransform == clavicle) return;
                _rightClavicleRestTransform = clavicle;
                _rightClavicleRestLocal = clavicle.localRotation;
            }
        }

        void RestoreUpperLimbClavicleRest(SeatedHandSide side)
        {
            Transform upper = side == SeatedHandSide.Left ? leftUpperArm : rightUpperArm;
            Transform clavicle = ResolveUpperLimbClavicle(side, upper);
            if (!clavicle)
                return;
            CaptureUpperLimbClavicleRest(side, clavicle);
            if (side == SeatedHandSide.Left)
                clavicle.localRotation = _leftClavicleRestLocal;
            else
                clavicle.localRotation = _rightClavicleRestLocal;
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
