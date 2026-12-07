using System;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// Drives whole-avatar arm poses in body space.  Body space is metres with the origin
    /// at the seated pelvis centre, +Y up, +X the wearer's right and +Z forward.
    /// Skeletal rigs use measured segment lengths and joint rotations. The pelvis
    /// supplies the origin; the avatar root supplies the anatomical axes. Independent
    /// preview markers continue to use their explicit body-space transform.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Body/Full Body Pose Controller")]
    [DisallowMultipleComponent]
    public sealed partial class FullBodyPoseController : MonoBehaviour
    {
        public const string PoseLeftArmForward = "LeftArmForward";
        public const string PoseRightArmForward = "RightArmForward";
        public const string PoseHandsOnLap = "HandsOnLap";
        public const string PoseNaturalSeated = "NaturalSeated";
        public const string PoseStanding = "Standing";
        public const string PoseBothArmsForward = "BothArmsForward";

        public const string PoseBothArmsRaised = "BothArmsRaised";
        public const string PoseArmsCrossed = "ArmsCrossed";
        public const string PoseDesktopHandsVisible = "DesktopHandsVisible";

        static readonly string[] KnownPoseNames =
        {
            PoseLeftArmForward, PoseRightArmForward, PoseHandsOnLap, PoseNaturalSeated, PoseStanding,
            PoseBothArmsForward, PoseBothArmsRaised, PoseArmsCrossed, PoseDesktopHandsVisible
        };

        [Header("Rig mapping (optional)")]
        [Tooltip("Transform defining body space (origin at the seated pelvis centre, +Y up, +X the wearer's right, +Z forward). Defaults to this component's transform.")]
        public Transform bodySpace;
        [Tooltip("Optional elbow transforms driven with solved body-space positions.")]
        public Transform leftElbow;
        public Transform rightElbow;
        [Tooltip("Optional wrist transforms driven with solved body-space positions.")]
        public Transform leftWrist;
        public Transform rightWrist;
        [Tooltip("Optional upper arm transforms rotated so the bone aims along the solved shoulder-to-elbow direction.")]
        public Transform leftUpperArm;
        public Transform rightUpperArm;

        [Header("Solver")]
        [Tooltip("Body-space direction that keeps the elbow bend hemisphere stable.")]
        public Vector3 stableElbowPole = Vector3.down;

        [Header("Transitions")]
        [Tooltip("When enabled, ApplyPose solves without snapping. Set autoUpdatePoseTransitions to drive LateUpdate, or step BlendTowardCurrent manually.")]
        public bool blendPoseTransitions = false;
        [Tooltip("When enabled, LateUpdate advances enabled pose transitions. Disable only when another runtime driver calls BlendTowardCurrent itself.")]
        public bool autoUpdatePoseTransitions = true;
        [Min(0.01f)]
        [Tooltip("Smoothstep duration used when the existing bilateral joint driver applies input during a body-pose transition.")]
        public float poseTransitionDurationSeconds = 0.25f;

        sealed class ArmRest
        {
            public Transform upper, elbow;
            public Quaternion upperLocal, elbowLocal;
        }

        sealed class ArmPoseTransition
        {
            public bool active;
            public float elapsedSeconds;
            public Transform clavicle, upper, elbow, wrist;
            public Quaternion clavicleStart, upperStart, elbowStart, wristStart;
        }

        readonly ArmRest _leftRest = new ArmRest();
        readonly ArmRest _rightRest = new ArmRest();
        readonly ArmPoseTransition _leftPoseTransition = new ArmPoseTransition();
        readonly ArmPoseTransition _rightPoseTransition = new ArmPoseTransition();
        bool _seated = true;
        string _currentPoseName = PoseNaturalSeated;
        Vector3 _leftPreviousElbow;
        Vector3 _rightPreviousElbow;
        bool _hasLeftPreviousElbow;
        bool _hasRightPreviousElbow;
        // Tracked-wrist continuity: previous solved elbow per side, in BODY space, so
        // the bend hemisphere stays stable across midline/pole crossings and survives
        // any world-space motion or rotation of the avatar root between frames.
        Vector3 _leftTrackedPreviousElbow;
        Vector3 _rightTrackedPreviousElbow;
        bool _hasLeftTrackedPreviousElbow;
        bool _hasRightTrackedPreviousElbow;
        Vector3 _leftTrackedRadial;
        Vector3 _rightTrackedRadial;

        SeatedArmSolver.Solution _leftSolution;
        SeatedArmSolver.Solution _rightSolution;

        void LateUpdate()
        {
            if (autoUpdatePoseTransitions)
                BlendTowardCurrent(Time.deltaTime);
        }

        /// <summary>Seat or stand the avatar.  Crossing modes auto-applies the mode's idle pose.</summary>
        public bool Seated
        {
            get { return _seated; }
            set
            {
                if (_seated == value)
                    return;
                _seated = value;
                if (_currentPoseName == PoseStanding && _seated)
                    ApplyPose(PoseNaturalSeated);
                else if (_currentPoseName == PoseNaturalSeated && !_seated)
                    ApplyPose(PoseStanding);
            }
        }

        /// <summary>Canonical name of the currently applied pose.</summary>
        public string CurrentPoseName { get { return _currentPoseName; } }

        /// <summary>
        /// Applies a known pose and re-solves both arm chains.  Unknown names are rejected
        /// without changing the current pose.  Known names: LeftArmForward, RightArmForward,
        /// HandsOnLap, NaturalSeated, Standing, BothArmsForward, BothArmsRaised, ArmsCrossed
        /// and DesktopHandsVisible.
        /// </summary>
        public bool ApplyPose(string poseName)
        {
            string resolved = ResolvePoseName(poseName);
            if (resolved == null)
            {
                Debug.LogWarning("[Body] FullBodyPoseController received unknown pose '" + poseName +
                                 "'; keeping '" + _currentPoseName + "'.");
                return false;
            }

            bool poseChanged = _currentPoseName != resolved;
            bool transitionInProgress = _leftPoseTransition.active || _rightPoseTransition.active;
            bool prepareTransition = blendPoseTransitions && (poseChanged || transitionInProgress);
            if (prepareTransition)
            {
                CapturePoseTransitionStart(SeatedHandSide.Left, _leftPoseTransition);
                CapturePoseTransitionStart(SeatedHandSide.Right, _rightPoseTransition);
            }
            else if (!blendPoseTransitions)
            {
                _leftPoseTransition.active = _rightPoseTransition.active = false;
            }

            if (poseChanged)
                _hasLeftPreviousElbow = _hasRightPreviousElbow = false;
            InvalidateUpperLimbGeometry();
            _currentPoseName = resolved;
            // A pose switch is a mode boundary for tracked input too: the old
            // tracked elbow hint belongs to the previous session's hemisphere.
            _hasLeftTrackedPreviousElbow = _hasRightTrackedPreviousElbow = false;
            SolveCurrentPose();
            ApplyRuntimePostureTargets();
            if (prepareTransition)
            {
                PrimePoseTransitionGeometry(SeatedHandSide.Left, _leftPoseTransition, _leftSolution);
                PrimePoseTransitionGeometry(SeatedHandSide.Right, _rightPoseTransition, _rightSolution);
            }
            return true;
        }

        /// <summary>Restores the idle pose of the current seat mode and drops the continuity history.</summary>
        public void ResetToNeutral()
        {
            _hasLeftPreviousElbow = false;
            _hasRightPreviousElbow = false;
            ApplyPose(_seated ? PoseNaturalSeated : PoseStanding);
        }

        /// <summary>Latest solve for one arm; returns false until the first successful ApplyPose.</summary>
        public bool TryGetSolvedArm(SeatedHandSide side, out SeatedArmSolver.Solution solution)
        {
            solution = side == SeatedHandSide.Left ? _leftSolution : _rightSolution;
            return solution.IsValid;
        }

        /// <summary>Body-space shoulder position for one arm, from the presentation-default calibration.</summary>
        public static Vector3 GetBodySpaceShoulder(SeatedHandSide side)
        {
            AvatarBodyCalibration calibration = AvatarBodyCalibration.CreatePresentationDefaults();
            float sideSign = side == SeatedHandSide.Left ? -1f : 1f;
            return new Vector3(sideSign * calibration.shoulderWidth.meters * 0.5f, calibration.torsoHeight.meters, 0f);
        }

        /// <summary>Body-space wrist target of a pose for one arm.  One-sided forward poses keep the other arm on NaturalSeated.</summary>
        public static Vector3 GetBodySpaceWristTarget(string poseName, SeatedHandSide side)
        {
            float sideSign = side == SeatedHandSide.Left ? -1f : 1f;
            switch (ResolvePoseName(poseName))
            {
                case PoseDesktopHandsVisible:
                    // With the camera at the avatar's eye centre these wrists frame
                    // the lower corners while leaving the crossing ahead unobstructed.
                    return new Vector3(sideSign * 0.185f, 0.585f, 0.45f);
                case PoseBothArmsRaised:
                    return new Vector3(sideSign * 0.22f, 0.99f, 0.12f);
                case PoseArmsCrossed:
                    return new Vector3(-sideSign * 0.12f, 0.39f + sideSign * 0.035f, 0.22f);
                case PoseStanding:
                    return new Vector3(sideSign * 0.17f, 0.16f, 0.20f);
                case PoseHandsOnLap:
                    return new Vector3(sideSign * 0.12f, 0.18f, 0.32f);
                case PoseBothArmsForward:
                    return new Vector3(sideSign * 0.18f, 0.50f, 0.52f);
                case PoseLeftArmForward:
                    return side == SeatedHandSide.Left
                        ? new Vector3(-0.18f, 0.50f, 0.52f)
                        : GetBodySpaceWristTarget(PoseNaturalSeated, side);
                case PoseRightArmForward:
                    return side == SeatedHandSide.Right
                        ? new Vector3(0.18f, 0.50f, 0.52f)
                        : GetBodySpaceWristTarget(PoseNaturalSeated, side);
                case PoseNaturalSeated:
                default:
                    return new Vector3(sideSign * 0.16f, 0.28f, 0.18f);
            }
        }

        static string ResolvePoseName(string poseName)
        {
            if (string.IsNullOrEmpty(poseName))
                return null;
            for (int i = 0; i < KnownPoseNames.Length; i++)
            {
                if (string.Equals(KnownPoseNames[i], poseName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return KnownPoseNames[i];
            }
            return null;
        }

        void SolveCurrentPose()
        {
            // Prefabs serialized before the upper-arm fields were added still have both
            // lower-arm bindings. Resolve their known FBX parents before applying a pose.
            if (!leftUpperArm && leftElbow && leftElbow.parent && leftElbow.parent.name == "upperarm_l")
                leftUpperArm = leftElbow.parent;
            if (!rightUpperArm && rightElbow && rightElbow.parent && rightElbow.parent.name == "upperarm_r")
                rightUpperArm = rightElbow.parent;
            AvatarBodyCalibration calibration = AvatarBodyCalibration.CreatePresentationDefaults();
            float upperArmLength = calibration.upperArmLength.meters;
            float lowerArmLength = calibration.forearmLength.meters;
            Vector3 leftShoulder = GetBodySpaceShoulder(SeatedHandSide.Left);
            Vector3 rightShoulder = GetBodySpaceShoulder(SeatedHandSide.Right);

            _leftSolution = SolveArm(SeatedHandSide.Left, leftShoulder, upperArmLength, lowerArmLength,
                ref _leftPreviousElbow, ref _hasLeftPreviousElbow);
            _rightSolution = SolveArm(SeatedHandSide.Right, rightShoulder, upperArmLength, lowerArmLength,
                ref _rightPreviousElbow, ref _hasRightPreviousElbow);
        }

        public bool ApplyTrackedWrist(SeatedHandSide side, Vector3 worldPosition)
        {
            return ApplyTrackedWrist(side, worldPosition, Time.unscaledDeltaTime);
        }

        /// <summary>
        /// Tracked wrist solve with a bounded per-frame elbow-pole relaxation.
        ///
        /// The bend hemisphere is stabilised by the transported previous-elbow
        /// direction. The pole is then rotated IN THE PLANE PERPENDICULAR TO THE
        /// WRIST AXIS toward the natural resting direction by at most
        /// <c>NaturalReturnDegreesPerSecond · validDeltaTime</c> degrees (scaled by
        /// a singularity factor that fades to zero as the arm straightens). The
        /// rotation is per-frame and stateless beyond the previous elbow itself —
        /// there is no accumulated blend that could latch the pole, and the
        /// solver's sign correction cannot trap it because the step toward the
        /// preferred radial is bounded and always taken in the same anatomical
        /// plane. The wrist target itself is never smoothed or delayed; bone
        /// lengths are solved unchanged; sides are fully independent.
        ///
        /// Invalid input (non-finite world position, invalid deltaTime, unknown
        /// side) returns false WITHOUT touching the continuity history.
        /// </summary>
        public bool ApplyTrackedWrist(SeatedHandSide side, Vector3 worldPosition, float deltaTime)
        {
            bool left = side == SeatedHandSide.Left;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right) return false;
            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime < 0f) return false;
            if (!IsFinite(worldPosition)) return false;
            Transform upper = left ? leftUpperArm : rightUpperArm;
            Transform elbow = left ? leftElbow : rightElbow;
            Transform wrist = left ? leftWrist : rightWrist;
            if (!upper || !IsBoneChain(elbow, wrist) || !elbow.IsChildOf(upper)) return false;
            Quaternion toBody = Quaternion.Inverse(transform.rotation);
            Vector3 shoulderBody = toBody * (upper.position - PelvisOrigin);
            Vector3 wristBody = toBody * (worldPosition - PelvisOrigin);
            if (!IsFinite(shoulderBody) || !IsFinite(wristBody)) return false;

            Vector3 previousElbow = left ? _leftTrackedPreviousElbow : _rightTrackedPreviousElbow;
            bool hasPreviousElbow = left ? _hasLeftTrackedPreviousElbow : _hasRightTrackedPreviousElbow;
            float upperLength = Vector3.Distance(upper.position, elbow.position);
            float lowerLength = Vector3.Distance(elbow.position, wrist.position);
            Vector3 axis = wristBody - shoulderBody;
            float reach = axis.magnitude;
            axis = reach > 1e-6f ? axis / reach : Vector3.forward;

            Vector3 pole;
            if (hasPreviousElbow)
            {
                // Transport the last bend plane with the measured wrist.
                // Keep a unit bend direction independently of the elbow position:
                // at full extension the physical elbow radius becomes zero.
                Vector3 transportedPole = left ? _leftTrackedRadial : _rightTrackedRadial;
                if (transportedPole.sqrMagnitude < .5f)
                    transportedPole = previousElbow - shoulderBody;
                if (transportedPole.sqrMagnitude < 1e-10f ||
                    !IsFinite(transportedPole) ||
                    float.IsNaN(transportedPole.x))
                    transportedPole = stableElbowPole;   // history folded onto the shoulder
                transportedPole.Normalize();

                Vector3 wristAxis = wristBody - shoulderBody;
                if (wristAxis.sqrMagnitude > 1e-10f && IsFinite(wristAxis))
                {
                    pole = RotateTowardPreferredInWristPlane(
                        transportedPole, wristAxis.normalized,
                        NaturalTrackedElbowPole(side), side, deltaTime,
                        BendFreedom(reach, upperLength, lowerLength));
                }
                else
                {
                    pole = transportedPole;   // collinear singularity: keep the hint
                }
            }
            else
            {
                pole = NaturalTrackedElbowPole(side);
            }

            Vector3 radial = Vector3.ProjectOnPlane(pole, axis);
            if (radial.sqrMagnitude < 1e-8f)
                radial = Vector3.ProjectOnPlane(NaturalTrackedElbowPole(side), axis);
            if (radial.sqrMagnitude < 1e-8f)
                radial = Vector3.ProjectOnPlane(left ? Vector3.left : Vector3.right, axis);
            radial.Normalize();
            if (!SeatedArmSolver.TrySolve(shoulderBody, wristBody,
                upperLength, lowerLength, side, radial,
                shoulderBody + radial, hasPreviousElbow,
                out var solution)) return false;
            if (left)
            {
                _leftSolution = solution;
                _leftTrackedPreviousElbow = solution.ElbowPositionMeters;
                _hasLeftTrackedPreviousElbow = true;
                _leftTrackedRadial = radial;
            }
            else
            {
                _rightSolution = solution;
                _rightTrackedPreviousElbow = solution.ElbowPositionMeters;
                _hasRightTrackedPreviousElbow = true;
                _rightTrackedRadial = radial;
            }
            BlendArm(side, solution, elbow, wrist, 1f, bodySpace != null ? bodySpace : transform);
            return true;
        }

        /// <summary>
        /// Rotates the transported elbow pole toward the preferred natural radial
        /// direction, inside the plane perpendicular to the wrist axis, by at most
        /// <see cref="NaturalReturnDegreesPerSecond"/>·deltaTime degrees scaled by a
        /// singularity fade (0 exactly at the straight-arm limit). Rotation is
        /// frame-relative; no accumulated state can latch the pole.
        /// </summary>
        static Vector3 RotateTowardPreferredInWristPlane(
            Vector3 transportedPole, Vector3 wristAxis, Vector3 preferredPole,
            SeatedHandSide side, float deltaTime, float bendFreedom)
        {
            // In-plane projections: both candidates are reduced to the wrist plane.
            Vector3 transportedRadial = transportedPole - wristAxis * Vector3.Dot(transportedPole, wristAxis);
            Vector3 preferredRadial = preferredPole - wristAxis * Vector3.Dot(preferredPole, wristAxis);

            if (transportedRadial.sqrMagnitude < 1e-8f)
                return transportedPole;   // pole is collinear with the arm: nothing to rotate

            transportedRadial.Normalize();
            if (preferredRadial.sqrMagnitude < 1e-6f)
                return transportedPole;   // natural direction has no in-plane component here

            float preferenceStrength = Mathf.Clamp01(preferredRadial.magnitude / .35f);
            preferredRadial.Normalize();
            float fade = bendFreedom * preferenceStrength;
            if (fade <= 0f)
                return transportedPole;

            float maxStepDeg = NaturalReturnDegreesPerSecond * Mathf.Min(.05f, deltaTime) * fade;
            float angleDeg = Vector3.Angle(transportedRadial, preferredRadial);
            float stepDeg = Mathf.Min(angleDeg, maxStepDeg);
            if (stepDeg <= 1e-4f)
                return transportedPole;

            // Deterministic rotation axis: perpendicular to both in-plane radials.
            Vector3 rotationAxis = Vector3.Cross(transportedRadial, preferredRadial);
            if (rotationAxis.sqrMagnitude < 1e-8f)
            {
                // Antiparallel radials (180° apart): rotate about the wrist axis
                // itself — deterministic and anatomical, never an arbitrary world
                // basis, and mirrored consistently between left and right.
                rotationAxis = wristAxis * (side == SeatedHandSide.Left ? -1f : 1f);
            }
            rotationAxis.Normalize();

            Quaternion rotation = Quaternion.AngleAxis(stepDeg, rotationAxis);
            Vector3 rotated = rotation * transportedRadial;
            return rotated.normalized;
        }

        static float BendFreedom(float reach, float upper, float lower)
        {
            if (reach < 1e-6f || upper < 1e-6f || lower < 1e-6f) return 0f;
            float d = Mathf.Clamp(reach, Mathf.Abs(upper - lower), upper + lower);
            if (d < 1e-6f) return 0f;
            float along = (upper * upper - lower * lower + d * d) / (2f * d);
            float height = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(height / (upper * .35f)));
        }

        public static Vector3 NaturalTrackedElbowPole(SeatedHandSide side)
        {
            return new Vector3(side == SeatedHandSide.Left ? -.35f : .35f, -1f, .15f).normalized;
        }

        /// <summary>Natural-return speed in degrees per second (bounded per frame).</summary>
        public const float NaturalReturnDegreesPerSecond = 120f;

        /// <summary>
        /// Drops the tracked-wrist elbow continuity hint (both sides). Call on
        /// tracking-source or calibration boundaries so a stale hemisphere hint is
        /// never carried into a genuinely new tracking session.
        /// </summary>
        public void ResetTrackedElbowContinuity()
        {
            _hasLeftTrackedPreviousElbow = false;
            _hasRightTrackedPreviousElbow = false;
        }

        /// <summary>
        /// Per-side variant: drops the continuity hint of exactly one side, so losing
        /// the left optical hand never erases the right hand's elbow history. Call on
        /// per-side input-source transitions, BEFORE the first solve of the new source.
        /// </summary>
        public void ResetTrackedElbowContinuity(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left)
                _hasLeftTrackedPreviousElbow = false;
            else if (side == SeatedHandSide.Right)
                _hasRightTrackedPreviousElbow = false;
        }

        static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
                   !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        SeatedArmSolver.Solution SolveArm(
            SeatedHandSide side,
            Vector3 shoulderPosition,
            float upperArmLength,
            float lowerArmLength,
            ref Vector3 previousElbow,
            ref bool hasPreviousElbow)
        {
            SeatedArmSolver.Solution solution;
            Vector3 wristTarget = GetBodySpaceWristTarget(_currentPoseName, side);
            Transform upper = side == SeatedHandSide.Left ? leftUpperArm : rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? leftElbow : rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? leftWrist : rightWrist;
            if (IsBoneChain(elbow, wrist) && upper != null && elbow.IsChildOf(upper))
            {
                shoulderPosition = Quaternion.Inverse(transform.rotation) * (upper.position - PelvisOrigin);
                upperArmLength = Vector3.Distance(upper.position, elbow.position);
                lowerArmLength = Vector3.Distance(elbow.position, wrist.position);
                if (_currentPoseName == PoseStanding)
                {
                    float outward = side == SeatedHandSide.Left ? -0.065f : 0.065f;
                    wristTarget = shoulderPosition + new Vector3(outward, -0.96f * (upperArmLength + lowerArmLength), 0.045f);
                }
            }
            bool solved = SeatedArmSolver.TrySolve(
                shoulderPosition,
                wristTarget,
                upperArmLength,
                lowerArmLength,
                side,
                stableElbowPole,
                previousElbow,
                hasPreviousElbow,
                out solution);

            if (solved && solution.IsValid)
            {
                previousElbow = solution.ElbowPositionMeters;
                hasPreviousElbow = true;
            }

            ApplyToRig(side, solution);
            return solution;
        }

        void ApplyToRig(SeatedHandSide side, SeatedArmSolver.Solution solution)
        {
            if (!solution.IsValid)
                return;
            if (IsSharedUpperLimbRuntimeDriving(side))
                return;
            if (blendPoseTransitions)
                return;
            Transform space = bodySpace != null ? bodySpace : transform;
            BlendArm(side, solution, side == SeatedHandSide.Left ? leftElbow : rightElbow,
                side == SeatedHandSide.Left ? leftWrist : rightWrist, 1f, space);
        }

        /// <summary>
        /// Glides the bound elbow/wrist transforms toward the latest solved pose and blends the
        /// bound upper arm bones toward the solved shoulder-to-elbow alignment. When
        /// <see cref="autoUpdatePoseTransitions"/> is enabled the runtime calls this from
        /// LateUpdate; external drivers can disable that option and step it themselves. Returns
        /// false when <paramref name="deltaTime"/> is invalid or <see cref="blendPoseTransitions"/>
        /// is off; otherwise applies one exponential smoothing step (τ = 0.15 s).
        /// </summary>
        public bool BlendTowardCurrent(float deltaTime)
        {
            if (!(deltaTime > 0f) || float.IsInfinity(deltaTime) || !blendPoseTransitions)
                return false;
            AdvancePoseTransition(_leftPoseTransition, deltaTime);
            AdvancePoseTransition(_rightPoseTransition, deltaTime);
            float k = 1f - Mathf.Exp(-deltaTime / 0.15f);
            Transform space = bodySpace != null ? bodySpace : transform;
            if (!_leftContinuousControlActive &&
                !IsSharedUpperLimbRuntimeDriving(SeatedHandSide.Left))
                BlendArm(SeatedHandSide.Left, _leftSolution, leftElbow, leftWrist, k, space);
            if (!_rightContinuousControlActive &&
                !IsSharedUpperLimbRuntimeDriving(SeatedHandSide.Right))
                BlendArm(SeatedHandSide.Right, _rightSolution, rightElbow, rightWrist, k, space);
            return true;
        }

        void CapturePoseTransitionStart(SeatedHandSide side, ArmPoseTransition transition)
        {
            transition.active = false;
            transition.elapsedSeconds = 0f;
            transition.upper = side == SeatedHandSide.Left ? leftUpperArm : rightUpperArm;
            transition.elbow = side == SeatedHandSide.Left ? leftElbow : rightElbow;
            transition.wrist = side == SeatedHandSide.Left ? leftWrist : rightWrist;
            transition.clavicle = ResolveUpperLimbClavicle(side, transition.upper);
            if (transition.clavicle) transition.clavicleStart = transition.clavicle.rotation;
            if (transition.upper) transition.upperStart = transition.upper.rotation;
            if (transition.elbow) transition.elbowStart = transition.elbow.rotation;
            if (transition.wrist) transition.wristStart = transition.wrist.rotation;
        }

        void PrimePoseTransitionGeometry(
            SeatedHandSide side, ArmPoseTransition transition, SeatedArmSolver.Solution solution)
        {
            if (!solution.IsValid || !transition.upper || !transition.elbow || !transition.wrist ||
                !transition.elbow.IsChildOf(transition.upper) || !transition.wrist.IsChildOf(transition.elbow))
                return;

            Transform space = bodySpace != null ? bodySpace : transform;
            bool runtimeOwnsBoneChain = IsSharedUpperLimbRuntimeDriving(side);
            if (!runtimeOwnsBoneChain)
                BlendArm(side, solution, transition.elbow, transition.wrist, 1f, space);
            bool hasTargetGeometry = TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry) &&
                                     geometry.IsValid;
            if (!runtimeOwnsBoneChain)
                RestorePoseTransitionStart(transition);
            if (!hasTargetGeometry)
                return;
            transition.elapsedSeconds = 0f;
            transition.active = true;
        }

        void RestorePoseTransitionStart(ArmPoseTransition transition)
        {
            if (transition.clavicle) transition.clavicle.rotation = transition.clavicleStart;
            if (transition.upper) transition.upper.rotation = transition.upperStart;
            if (transition.elbow) transition.elbow.rotation = transition.elbowStart;
            if (transition.wrist) transition.wrist.rotation = transition.wristStart;
        }

        void AdvancePoseTransition(ArmPoseTransition transition, float deltaTime)
        {
            if (!transition.active)
                return;
            float duration = float.IsNaN(poseTransitionDurationSeconds) || float.IsInfinity(poseTransitionDurationSeconds)
                ? 0.25f : Mathf.Max(0.01f, poseTransitionDurationSeconds);
            transition.elapsedSeconds = Mathf.Min(duration, transition.elapsedSeconds + deltaTime);
            if (transition.elapsedSeconds >= duration)
                transition.active = false;
        }

        Quaternion BlendPoseTransitionRotation(SeatedHandSide side, Transform joint, Quaternion target)
        {
            ArmPoseTransition transition = side == SeatedHandSide.Left
                ? _leftPoseTransition : _rightPoseTransition;
            if (!blendPoseTransitions || !transition.active)
                return target;

            float duration = float.IsNaN(poseTransitionDurationSeconds) || float.IsInfinity(poseTransitionDurationSeconds)
                ? 0.25f : Mathf.Max(0.01f, poseTransitionDurationSeconds);
            float t = Mathf.Clamp01(transition.elapsedSeconds / duration);
            t = t * t * (3f - 2f * t);
            Quaternion start;
            if (joint == transition.clavicle) start = transition.clavicleStart;
            else if (joint == transition.upper) start = transition.upperStart;
            else if (joint == transition.elbow) start = transition.elbowStart;
            else if (joint == transition.wrist) start = transition.wristStart;
            else return target;
            return Quaternion.Slerp(start, target, t);
        }

        void BlendArm(
            SeatedHandSide side,
            SeatedArmSolver.Solution solution,
            Transform elbow,
            Transform wrist,
            float k,
            Transform space)
        {
            if (!solution.IsValid)
                return;
            Transform upper = side == SeatedHandSide.Left ? leftUpperArm : rightUpperArm;
            if (IsBoneChain(elbow, wrist))
            {
                if (upper == null || !elbow.IsChildOf(upper)) return;
                Vector3 targetElbow = PelvisOrigin + transform.rotation * solution.ElbowPositionMeters;
                Vector3 targetWrist = PelvisOrigin + transform.rotation * solution.SolvedWristPositionMeters;
                // Solve from the authored axes every time. Chaining shortest-arc swings
                // across unrelated poses otherwise accumulates roll in the sleeve and palm.
                var rest = side == SeatedHandSide.Left ? _leftRest : _rightRest;
                Quaternion upperBefore = upper.localRotation;
                Quaternion elbowBefore = elbow.localRotation;
                if (rest.upper != upper || rest.elbow != elbow)
                {
                    rest.upper = upper;
                    rest.elbow = elbow;
                    rest.upperLocal = upperBefore;
                    rest.elbowLocal = elbowBefore;
                }
                upper.localRotation = rest.upperLocal;
                elbow.localRotation = rest.elbowLocal;
                AimBone(upper, elbow, targetElbow - upper.position, 1f);
                AimBone(elbow, wrist, targetWrist - targetElbow, 1f);
                upper.localRotation = Quaternion.Slerp(upperBefore, upper.localRotation, k);
                elbow.localRotation = Quaternion.Slerp(elbowBefore, elbow.localRotation, k);
                return;
            }
            // Independent target markers used by unskinned preview rigs.
            if (upper != null && elbow != null)
                AimBone(upper, elbow, space.TransformDirection(solution.ElbowPositionMeters - solution.ShoulderPositionMeters), k);
            if (elbow != null && (upper == null || !elbow.IsChildOf(upper)))
                elbow.position = Vector3.Lerp(elbow.position, space.TransformPoint(solution.ElbowPositionMeters), k);
            if (wrist != null)
                wrist.position = Vector3.Lerp(wrist.position, space.TransformPoint(solution.SolvedWristPositionMeters), k);
        }

        Vector3 PelvisOrigin => bodySpace != null ? bodySpace.position : transform.position;

        static bool IsBoneChain(Transform elbow, Transform wrist)
        {
            return elbow != null && wrist != null && wrist.IsChildOf(elbow);
        }

        static void AimBone(Transform joint, Transform child, Vector3 direction, float weight)
        {
            Vector3 axis = child.position - joint.position;
            if (axis.sqrMagnitude < 1e-12f || direction.sqrMagnitude < 1e-12f) return;
            Quaternion rotation = Quaternion.FromToRotation(axis, direction) * joint.rotation;
            joint.rotation = Quaternion.Slerp(joint.rotation, rotation, weight);
        }
    }
}
