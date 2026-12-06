// GLM-H06-111 (P0, P0-ANATOMICAL-WRIST-AND-FOREARM): spatial pose controls
// that separate wrist flexion/extension (FE) and radial/ulnar deviation (RU)
// from forearm pronation/supination (PS).
//
// Method (frozen per spec): side-specific axes in the forearm-local frame;
// rotations composed in the frozen order (PS about the forearm twist axis,
// then FE/RU swing about the wrist axes); decomposition without EulerAngles:
//   q_rel = inverse(qNeutral) * qCurrent
//   PS twist  = the component of q_rel about the forearm axis
//   FE/RU     = the swing part (twist-free), split by the wrist axes
//   residual  = the reconstructed-vs-actual angle (must stay tiny)
// A missing forearm bone is an explicit software-reference configuration
// with its own provenance label - never a silent fallback.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.H06
{
    /// <summary>Which hand the calibration belongs to (side-specific axes).</summary>
    public enum WristSide { Left = 0, Right = 1 }

    /// <summary>
    /// Per-side neutral pose + forearm-local axes, captured at calibration
    /// time. Axis conventions (forearm-local, right-handed):
    ///   twistAxis   - along the forearm (PS rotation axis)
    ///   flexionAxis - the FE rotation axis at the wrist
    /// Both are stored in the FOREARM-LOCAL frame of the neutral pose.
    /// </summary>
    [Serializable]
    public struct AnatomicalWristCalibration
    {
        public Quaternion NeutralLocal;
        public Vector3 TwistAxis;
        public Vector3 FlexionAxis;
        public WristSide Side;

        public static AnatomicalWristCalibration Neutral(WristSide side)
        {
            // Software-reference defaults: the forearm runs along +X (twist
            // axis), FE bends about the elbow-lateral axis (world Z in the
            // forearm frame), and RU follows as Cross(twist, flexion) = +Y.
            return new AnatomicalWristCalibration
            {
                NeutralLocal = Quaternion.identity,
                TwistAxis = Vector3.right,
                FlexionAxis = Vector3.forward,
                Side = side,
            };
        }
    }

    /// <summary>
    /// The decomposed anatomical channels (radians). PS is signed (positive =
    /// pronation for a right hand in its neutral frame); FE positive =
    /// flexion (palm side); RU positive = ulnar deviation.
    /// </summary>
    [Serializable]
    public struct AnatomicalWristPose
    {
        public double PronationSupinationRad;
        public double FlexionExtensionRad;
        public double RadialUlnarRad;
        /// <summary>Angle between the reconstructed and the actual rotation.
        /// Must be tiny for a valid decomposition; larger values mean the
        /// pose left the calibrated ROM cone.</summary>
        public double ResidualRad;

        public bool IsWithinRom(double maxChannelRad)
        {
            return Math.Abs(PronationSupinationRad) <= maxChannelRad
                && Math.Abs(FlexionExtensionRad) <= maxChannelRad
                && Math.Abs(RadialUlnarRad) <= maxChannelRad
                && ResidualRad <= 1e-3;
        }
    }

    /// <summary>
    /// Deterministic composition/decomposition of anatomical wrist poses on
    /// the frozen axis conventions. Pure math over quaternions: no hardware,
    /// no EulerAngles, no per-frame state.
    /// </summary>
    public sealed class AnatomicalWristMotionMapper
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";
        /// <summary>Provenance: axes from a REAL forearm bone readback.</summary>
        public const string ProvenanceBone = "bone-readback";
        /// <summary>Provenance: axes from the explicit software reference
        /// (the forearm bone is missing on this rig variant).</summary>
        public const string ProvenanceSoftwareReference = "software-reference";

        public const double RomLimitRad = Math.PI * 0.75; // 135 degrees per channel

        readonly AnatomicalWristCalibration _calibration;
        public string Provenance { get; }

        public AnatomicalWristMotionMapper(AnatomicalWristCalibration calibration,
            string provenance)
        {
            _calibration = calibration;
            Provenance = provenance;
            if (provenance != ProvenanceBone && provenance != ProvenanceSoftwareReference)
                throw new ArgumentException(
                    "provenance must be bone-readback or software-reference", nameof(provenance));
            if (!ValidateCalibration(calibration))
                throw new ArgumentException(
                    "calibration failed validation (unit + orthogonal axes, "
                    + "finite neutral quaternion, side set)", nameof(calibration));
        }

        /// <summary>
        /// Composes the world/local rotation for the given anatomical
        /// channels in the FROZEN order: PS twist first (forearm), then the
        /// FE/RU swing at the wrist. No EulerAngles anywhere.
        /// </summary>
        public Quaternion ComposeCommand(AnatomicalWristPose pose)
        {
            if (!pose.IsWithinRom(RomLimitRad))
                throw new ArgumentOutOfRangeException(nameof(pose),
                    "anatomical channels must stay inside the ROM cone with a tiny residual");
            return ComposeUnchecked(pose);
        }

        // Readback reconstruction must remain available when a valid pose is
        // outside the command ROM. ComposeCommand is the public command gate;
        // this helper exists only so DecomposePose can calculate an honest
        // residual for an out-of-ROM measurement instead of throwing.
        Quaternion ComposeUnchecked(AnatomicalWristPose pose)
        {
            Vector3 twistAxis = _calibration.TwistAxis.normalized;
            Vector3 flexionAxis = _calibration.FlexionAxis.normalized;
            Vector3 radialUlnarAxis = Vector3.Cross(twistAxis, flexionAxis).normalized;
            Quaternion twist = Quaternion.AngleAxis(
                (float)(pose.PronationSupinationRad * 180.0 / Math.PI), twistAxis);
            Quaternion feSwing = Quaternion.AngleAxis(
                (float)(pose.FlexionExtensionRad * 180.0 / Math.PI), flexionAxis);
            Quaternion ruSwing = Quaternion.AngleAxis(
                (float)(pose.RadialUlnarRad * 180.0 / Math.PI), radialUlnarAxis);
            // r2 (hour20): the composed command is expressed against the
            // calibrated NEUTRAL pose - DecomposePose removes NeutralLocal
            // before peeling, so composition must apply it first.
            return _calibration.NeutralLocal * twist * feSwing * ruSwing;
        }

        /// <summary>
        /// Decomposes a current local rotation against the neutral
        /// calibration into PS/FE/RU + residual. The PS root is solved in
        /// closed form from its scalar sinusoidal projection; FE/RU
        /// cross-coupling is then refined by a bounded fixed-point loop.
        /// Once PS is fixed, the remainder x = inverse(PS) * rel is FE * RU
        /// in the planar span of feAxis/ruAxis, and the two channel angles
        /// come out of standard atan2 projections. The reconstruction
        /// residual is reported; anything the solver cannot close keeps
        /// the entry honest via that residual. A nonfinite or near-zero
        /// current quaternion returns the explicit 2pi refusal residual.
        /// </summary>
        public AnatomicalWristPose DecomposePose(Quaternion currentLocal)
        {
            if (!TryNormalizeQuaternion(currentLocal, out var normalizedCurrent))
                return InvalidPose();

            Quaternion rel = Quaternion.Inverse(_calibration.NeutralLocal) * normalizedCurrent;
            rel = Quaternion.Slerp(Quaternion.identity, rel, 1f); // normalize-safe

            Vector3 twistAxis = _calibration.TwistAxis.normalized;
            Vector3 feAxis = _calibration.FlexionAxis.normalized;
            Vector3 ruAxis = Vector3.Cross(twistAxis, feAxis).normalized;

            // Solve twistComponent(PS) == crossTerm. For h=PS/2,
            // twistComponent = A*cos(h) - W*sin(h), so each correction is
            // a constant-time closed-form solve instead of scanning 7201
            // angles. The FE/RU cross term still uses a bounded fixed-point
            // loop (usually 3-5 iterations to 1e-9).
            double crossTerm = 0.0;
            double psDeg = double.NaN;
            double feFinal = 0, ruFinal = 0;
            for (int fix = 0; fix < 8; fix++)
            {
                psDeg = SolvePsRoot(rel, twistAxis, crossTerm);
                if (double.IsNaN(psDeg)) break;
                Quaternion psQx = Quaternion.AngleAxis((float)(psDeg * 180.0 / Math.PI), twistAxis);
                Quaternion x = Quaternion.Inverse(psQx) * rel;
                double fe = 2.0 * Math.Atan2(
                    Vector3.Dot(feAxis, new Vector3(x.x, x.y, x.z)), x.w);
                Quaternion feQ = Quaternion.AngleAxis((float)(fe * 180.0 / Math.PI), feAxis);
                Quaternion ruOnly = Quaternion.Inverse(feQ) * x;
                double ru = 2.0 * Math.Atan2(
                    Vector3.Dot(ruAxis, new Vector3(ruOnly.x, ruOnly.y, ruOnly.z)), ruOnly.w);
                double newCross = Math.Sin(fe / 2) * Math.Sin(ru / 2) *
                    (float)Vector3.Dot(
                        Vector3.Cross(feAxis, ruAxis), twistAxis);
                if (Math.Abs(newCross - crossTerm) < 1e-10)
                {
                    feFinal = fe; ruFinal = ru;
                    crossTerm = newCross;
                    break;
                }
                feFinal = fe; ruFinal = ru;
                crossTerm = newCross;
            }
            if (double.IsNaN(psDeg))
                return InvalidPose();
            Quaternion psQf = Quaternion.AngleAxis((float)(psDeg * 180.0 / Math.PI), twistAxis);
            Quaternion xx = Quaternion.Inverse(psQf) * rel;
            Quaternion feQf = Quaternion.AngleAxis((float)(feFinal * 180.0 / Math.PI), feAxis);
            Quaternion ruOnlyf = Quaternion.Inverse(feQf) * xx;
            ruFinal = 2.0 * Math.Atan2(
                Vector3.Dot(ruAxis, new Vector3(ruOnlyf.x, ruOnlyf.y, ruOnlyf.z)), ruOnlyf.w);
            var pose = new AnatomicalWristPose
            {
                PronationSupinationRad = psDeg,
                FlexionExtensionRad = feFinal,
                RadialUlnarRad = ruFinal,
            };
            Quaternion recomposed = ComposeUnchecked(new AnatomicalWristPose
            {
                PronationSupinationRad = psDeg,
                FlexionExtensionRad = feFinal,
                RadialUlnarRad = ruFinal,
                ResidualRad = 0,
            });
            // r3 (hour21): the residual is compared in the SAME
            // post-neutral-removal frame as rel - ComposeCommand returns
            // NeutralLocal * (PS*FE*RU), so removing NeutralLocal from the
            // recomposed rotation before comparing keeps the residual a
            // pure property of the channel reconstruction. A non-identity
            // neutral now round-trips with a near-zero residual instead of
            // an artificial offset.
            Quaternion recomposedRel =
                Quaternion.Inverse(_calibration.NeutralLocal) * recomposed;
            pose.ResidualRad = Math.Acos(Math.Clamp(
                Math.Abs(Quaternion.Dot(recomposedRel, rel)), -1.0, 1.0)) * 2.0;
            return pose;
        }

        static bool TryNormalizeQuaternion(Quaternion value, out Quaternion normalized)
        {
            normalized = Quaternion.identity;
            if (float.IsNaN(value.x) || float.IsInfinity(value.x) ||
                float.IsNaN(value.y) || float.IsInfinity(value.y) ||
                float.IsNaN(value.z) || float.IsInfinity(value.z) ||
                float.IsNaN(value.w) || float.IsInfinity(value.w))
                return false;

            double sq = (double)value.x * value.x + (double)value.y * value.y +
                        (double)value.z * value.z + (double)value.w * value.w;
            if (sq <= 1e-12d || double.IsNaN(sq) || double.IsInfinity(sq))
                return false;

            double magnitude = Math.Sqrt(sq);
            normalized = new Quaternion((float)(value.x / magnitude),
                (float)(value.y / magnitude), (float)(value.z / magnitude),
                (float)(value.w / magnitude));
            return true;
        }

        static AnatomicalWristPose InvalidPose() => new AnatomicalWristPose
        {
            PronationSupinationRad = 0,
            FlexionExtensionRad = 0,
            RadialUlnarRad = 0,
            ResidualRad = Math.PI * 2,
        };

        static double SolvePsRoot(Quaternion rel, Vector3 twistAxis, double crossTarget)
        {
            Vector3 axisUnit = twistAxis.normalized;
            double axisLength = twistAxis.magnitude;
            Vector3 relVector = new Vector3(rel.x, rel.y, rel.z);
            double axisComponent = Vector3.Dot(axisUnit, relVector) * axisLength;
            double scalarComponent = rel.w * axisLength;
            double amplitude = Math.Sqrt(axisComponent * axisComponent +
                                         scalarComponent * scalarComponent);
            if (double.IsNaN(amplitude) || double.IsInfinity(amplitude) ||
                amplitude < 1e-12 || double.IsNaN(crossTarget) ||
                double.IsInfinity(crossTarget))
                return double.NaN;

            double normalizedTarget = crossTarget / amplitude;
            if (normalizedTarget < -1.0 - 1e-10 ||
                normalizedTarget > 1.0 + 1e-10)
                return double.NaN;
            normalizedTarget = Math.Clamp(normalizedTarget, -1.0, 1.0);

            // A*cos(h)-W*sin(h) = R*cos(h+phase). The equation has two
            // solution families per 2pi period; choose the lowest valid PS
            // inside the software ROM, matching the old ascending scan's
            // deterministic branch choice.
            double alpha = Math.Acos(normalizedTarget);
            double phase = Math.Atan2(scalarComponent, axisComponent);
            double best = double.NaN;
            const double twoPi = Math.PI * 2.0;
            const double rangeTolerance = 1e-10;
            for (int turn = -2; turn <= 2; turn++)
            {
                ConsiderPsRoot(2.0 * (alpha - phase + turn * twoPi),
                    rangeTolerance, ref best);
                ConsiderPsRoot(2.0 * (-alpha - phase + turn * twoPi),
                    rangeTolerance, ref best);
            }
            return best;
        }

        static void ConsiderPsRoot(double candidateRad, double rangeTolerance,
                                   ref double best)
        {
            if (double.IsNaN(candidateRad) || double.IsInfinity(candidateRad) ||
                candidateRad < -RomLimitRad - rangeTolerance ||
                candidateRad > RomLimitRad + rangeTolerance)
                return;

            candidateRad = Math.Max(-RomLimitRad,
                Math.Min(RomLimitRad, candidateRad));
            if (double.IsNaN(best) || candidateRad < best)
                best = candidateRad;
        }

        /// <summary>
        /// Validates a calibration: unit axes, an ORTHOGONAL frame (twist
        /// ⊥ flexion - a nonorthogonal frame yields a nonunit RU axis),
        /// a finite neutral quaternion, and a side set. r2 (hour20).
        /// </summary>
        public static bool ValidateCalibration(AnatomicalWristCalibration calibration)
        {
            if (calibration.Side != WristSide.Left && calibration.Side != WristSide.Right)
                return false;
            float t = calibration.TwistAxis.sqrMagnitude;
            float f = calibration.FlexionAxis.sqrMagnitude;
            if (float.IsNaN(t) || float.IsNaN(f)) return false;
            if (t < 0.99f || t > 1.01f || f < 0.99f || f > 1.01f) return false;
            // r2: the frame must be ORTHOGONAL - the RU axis is built as
            // Cross(twist, flexion), and nonorthogonal unit axes produce a
            // nonunit RU axis (magnitude = sin of the angle between them).
            float dot = Vector3.Dot(calibration.TwistAxis, calibration.FlexionAxis);
            if (Math.Abs(dot) > 1e-3f) return false;
            if (float.IsNaN(dot)) return false;
            // Full finite + UNIT check on the neutral quaternion (all four
            // slots finite; magnitude ~1). r3 (hour21): a zero or nonunit
            // neutral quaternion would collapse the inverse() in
            // DecomposePose and must be refused.
            if (float.IsNaN(calibration.NeutralLocal.x) ||
                float.IsNaN(calibration.NeutralLocal.y) ||
                float.IsNaN(calibration.NeutralLocal.z) ||
                float.IsNaN(calibration.NeutralLocal.w)) return false;
            if (float.IsInfinity(calibration.NeutralLocal.x) ||
                float.IsInfinity(calibration.NeutralLocal.y) ||
                float.IsInfinity(calibration.NeutralLocal.z) ||
                float.IsInfinity(calibration.NeutralLocal.w)) return false;
            float nMag = Quaternion.Dot(calibration.NeutralLocal,
                calibration.NeutralLocal);
            if (nMag < 0.99f || nMag > 1.01f) return false;
            return true;
        }

        /// <summary>Restores the neutral calibration for a side.</summary>
        public static AnatomicalWristCalibration ResetNeutral(WristSide side) =>
            AnatomicalWristCalibration.Neutral(side);
    }
}
