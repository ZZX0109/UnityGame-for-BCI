using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Rig
{
    /// <summary>
    /// GLM-H06-020: package-free wrist/forearm/arm continuity baseline for
    /// the existing avatar rig. Given the body-space anchors emitted by the
    /// SeatedArmPreview chain (shoulder → elbow → wrist), this class guards
    /// the continuity invariants the rig relies on:
    ///
    ///  1. BONE-LENGTH GUARD — the elbow↔wrist and shoulder↔elbow distances
    ///     may deviate from the calibrated lengths only within a tolerance;
    ///     a stretched or collapsed segment is an continuity BREAK, not a
    ///     pose to render.
    ///  2. ROM GUARD — the interior angle at the elbow stays inside the
    ///     humanly-reachable band (0° = fully folded … 180° = straight);
    ///     outside the band the chain is diagnosed as unreachable.
    ///  3. HANDEDNESS GUARD — left and right arms are calibrated
    ///     independently; nothing in this class mirrors one side from the
    ///     other (that is ContralateralWristPoseMath's explicit job).
    ///
    /// Opt-in calibration: constructing the baseline from live anchor
    /// samples is an explicit caller decision (<see cref="CalibrateFrom"/>);
    /// without it the baseline holds the presentation defaults from
    /// AvatarBodyCalibration. First-person aware: all inputs are body-space
    /// metres, so the same guard serves the seated rig and the
    /// first-person avatar without a separate code path.
    /// </summary>
    public sealed class WristArmContinuity
    {
        /// <summary>Outcome of evaluating one arm's chain for one frame.</summary>
        public enum Verdict
        {
            /// <summary>Chain is continuous within all guards.</summary>
            Continuous = 0,
            /// <summary>A bone segment stretched or collapsed beyond tolerance.</summary>
            BoneLengthBreak = 1,
            /// <summary>The elbow interior angle left the humanly-reachable band.</summary>
            ElbowAngleOutsideRom = 2,
            /// <summary>An input was non-finite or degenerate (zero-length segment).</summary>
            DegenerateInput = 3,
        }

        /// <summary>Per-arm evaluation result with the guarded quantities.</summary>
        public struct Evaluation
        {
            public Verdict Verdict;
            /// <summary>Measured elbow↔wrist distance (metres, body space).</summary>
            public float ForearmLengthMeters;
            /// <summary>Measured shoulder↔elbow distance (metres, body space).</summary>
            public float UpperArmLengthMeters;
            /// <summary>Interior elbow angle in degrees (0 folded … 180 straight).</summary>
            public float ElbowInteriorAngleDegrees;
        }

        /// <summary>
        /// Relative bone-length tolerance (fraction of the calibrated
        /// length). r2 review: validated on write — a NaN tolerance would
        /// silently bypass every comparison (NaN comparisons are false).
        /// Must be finite and within [0.01, 1].
        /// </summary>
        float _boneLengthToleranceFraction = 0.15f;
        public float BoneLengthToleranceFraction
        {
            get => _boneLengthToleranceFraction;
            set
            {
                if (!IsFinite(value) || value < 0.01f || value > 1f)
                    throw new ArgumentOutOfRangeException(nameof(BoneLengthToleranceFraction),
                        $"tolerance must be finite and within [0.01, 1], got {value}");
                _boneLengthToleranceFraction = value;
            }
        }

        float _minElbowInteriorAngleDegrees = 20f;
        float _maxElbowInteriorAngleDegrees = 180f;

        /// <summary>Humanly-reachable interior elbow band lower bound, degrees (finite, 0–180).</summary>
        public float MinElbowInteriorAngleDegrees
        {
            get => _minElbowInteriorAngleDegrees;
            set
            {
                if (!IsFinite(value) || value < 0f || value > 180f)
                    throw new ArgumentOutOfRangeException(nameof(MinElbowInteriorAngleDegrees),
                        $"angle must be finite and within [0, 180], got {value}");
                if (value > _maxElbowInteriorAngleDegrees)
                    throw new ArgumentException("min angle must not exceed the current max", nameof(value));
                _minElbowInteriorAngleDegrees = value;
            }
        }

        /// <summary>Humanly-reachable interior elbow band upper bound, degrees (finite, 0–180, ≥ min).</summary>
        public float MaxElbowInteriorAngleDegrees
        {
            get => _maxElbowInteriorAngleDegrees;
            set
            {
                if (!IsFinite(value) || value < 0f || value > 180f)
                    throw new ArgumentOutOfRangeException(nameof(MaxElbowInteriorAngleDegrees),
                        $"angle must be finite and within [0, 180], got {value}");
                if (value < _minElbowInteriorAngleDegrees)
                    throw new ArgumentException("max angle must not fall below the current min", nameof(value));
                _maxElbowInteriorAngleDegrees = value;
            }
        }

        readonly float _calibratedForearmMeters;
        readonly float _calibratedUpperArmMeters;

        /// <summary>
        /// Creates the baseline from the given calibrated segment lengths
        /// (metres). Both must be finite and positive.
        /// </summary>
        public WristArmContinuity(float calibratedForearmMeters, float calibratedUpperArmMeters)
        {
            if (!IsFinite(calibratedForearmMeters) || calibratedForearmMeters <= 0f)
                throw new ArgumentException("forearm length must be finite and positive", nameof(calibratedForearmMeters));
            if (!IsFinite(calibratedUpperArmMeters) || calibratedUpperArmMeters <= 0f)
                throw new ArgumentException("upper-arm length must be finite and positive", nameof(calibratedUpperArmMeters));
            _calibratedForearmMeters = calibratedForearmMeters;
            _calibratedUpperArmMeters = calibratedUpperArmMeters;
        }

        /// <summary>
        /// Opt-in calibration: derive the baseline lengths from one frame of
        /// live anchor samples (metres, body space). Returns false when the
        /// sample is degenerate (non-finite or zero-length segment) — the
        /// baseline then keeps its previous lengths.
        /// </summary>
        public static bool TryCalibrateFrom(Vector3 shoulderBodyMeters, Vector3 elbowBodyMeters,
            Vector3 wristBodyMeters, out WristArmContinuity baseline)
        {
            baseline = new WristArmContinuity(
                AvatarBodyCalibration.PresentationDefaultForearmLengthMeters,
                AvatarBodyCalibration.PresentationDefaultUpperArmLengthMeters);

            if (!IsFinite(shoulderBodyMeters) || !IsFinite(elbowBodyMeters) || !IsFinite(wristBodyMeters))
                return false;

            // r2 review: finite coordinates can still overflow the
            // subtraction/distance (e.g. ±1e19 m); refuse instead of throwing
            float forearm, upperArm;
            if (!TryDistance(elbowBodyMeters, wristBodyMeters, out forearm) ||
                !TryDistance(shoulderBodyMeters, elbowBodyMeters, out upperArm))
                return false;

            if (forearm <= 0.01f || upperArm <= 0.01f)
                return false; // degenerate sample: refuse the calibration

            baseline = new WristArmContinuity(forearm, upperArm);
            return true;
        }

        /// <summary>
        /// r2 review: overflow-safe distance — finite endpoints can produce
        /// a non-finite distance through subtraction and magnitude
        /// (Vector3.Distance would throw on the cast inside
        /// TryCalibrateFrom's out-assignment otherwise).
        /// </summary>
        static bool TryDistance(Vector3 a, Vector3 b, out float distance)
        {
            distance = 0f;
            float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            if (!IsFinite(dx) || !IsFinite(dy) || !IsFinite(dz))
                return false;
            double sq = (double)dx * dx + (double)dy * dy + (double)dz * dz;
            if (double.IsInfinity(sq) || sq > 9.2e18) // (3.03e9 m)^2 — beyond any rig
                return false;
            distance = (float)Math.Sqrt(sq);
            return IsFinite(distance);
        }

        /// <summary>
        /// Evaluates one arm's chain for one frame. All inputs are body-space
        /// metres; left and right are evaluated independently — nothing is
        /// mirrored here.
        /// </summary>
        public Evaluation Evaluate(Vector3 shoulderBodyMeters, Vector3 elbowBodyMeters, Vector3 wristBodyMeters)
        {
            var result = new Evaluation
            {
                ForearmLengthMeters = _calibratedForearmMeters,
                UpperArmLengthMeters = _calibratedUpperArmMeters,
                ElbowInteriorAngleDegrees = 0f,
            };

            if (!IsFinite(shoulderBodyMeters) || !IsFinite(elbowBodyMeters) || !IsFinite(wristBodyMeters))
            {
                result.Verdict = Verdict.DegenerateInput;
                return result;
            }

            // r2 review: overflow-safe distances (finite inputs, non-finite
            // derived quantity)
            float upper, fore;
            if (!TryDistance(shoulderBodyMeters, elbowBodyMeters, out upper) ||
                !TryDistance(elbowBodyMeters, wristBodyMeters, out fore))
            {
                result.Verdict = Verdict.DegenerateInput;
                return result;
            }

            if (upper <= 1e-6f || fore <= 1e-6f)
            {
                result.Verdict = Verdict.DegenerateInput;
                result.UpperArmLengthMeters = upper;
                result.ForearmLengthMeters = fore;
                return result;
            }

            result.UpperArmLengthMeters = upper;
            result.ForearmLengthMeters = fore;

            // bone-length guard: relative deviation from calibration
            float tolUpper = _calibratedUpperArmMeters * BoneLengthToleranceFraction;
            float tolFore = _calibratedForearmMeters * BoneLengthToleranceFraction;
            if (Math.Abs(upper - _calibratedUpperArmMeters) > tolUpper ||
                Math.Abs(fore - _calibratedForearmMeters) > tolFore)
            {
                result.Verdict = Verdict.BoneLengthBreak;
                return result;
            }

            // ROM guard: interior elbow angle (0 folded … 180 straight)
            float angle = Vector3.Angle((elbowBodyMeters - shoulderBodyMeters).normalized,
                                       (wristBodyMeters - elbowBodyMeters).normalized);
            angle = 180f - angle; // interior angle at the elbow
            result.ElbowInteriorAngleDegrees = angle;
            if (angle < MinElbowInteriorAngleDegrees || angle > MaxElbowInteriorAngleDegrees)
            {
                result.Verdict = Verdict.ElbowAngleOutsideRom;
                return result;
            }

            result.Verdict = Verdict.Continuous;
            return result;
        }

        static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
                   !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
    }
}
