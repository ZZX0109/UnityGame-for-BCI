// GLM-H02-104 (P0, LONG-TERM-V112-104): thumb CMC/MCP/IP flexion,
// opposition, reset and thumb-to-finger reach — the smallest complete
// capability slice as a deterministic software-only kinematic model.
//
// Data contract: neuralife.virtual-hand.joint-frame/1.0.0 semantics — SI
// units (metres, radians), angles validated finite and in range, and the
// PROVENANCE of the last pose-writing operation stays distinct:
// "inference" (angles supplied by an external estimator) vs "preset"
// (adapter-local composed motion: opposition / reset). No hardware, no
// packages, no scene objects: pure math so every test is deterministic.
using System;

namespace Neuralife.VirtualHand.H02
{
    /// <summary>A minimal double-precision 3D vector (metres, SI).</summary>
    public readonly struct GLMVec3
    {
        public readonly double X, Y, Z;
        public GLMVec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static GLMVec3 operator +(GLMVec3 a, GLMVec3 b) =>
            new GLMVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static GLMVec3 operator *(GLMVec3 a, double s) =>
            new GLMVec3(a.X * s, a.Y * s, a.Z * s);
        public double DistanceTo(GLMVec3 other)
        {
            double dx = X - other.X, dy = Y - other.Y, dz = Z - other.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }

    /// <summary>The four finger reach targets, ordered index, middle, ring, little.</summary>
    public enum GLMFingerIndex { Index = 0, Middle = 1, Ring = 2, Little = 3 }

    /// <summary>
    /// Deterministic thumb chain model: CMC → MCP → IP → Tip. With every
    /// angle at zero the chain extends along +Z from the CMC origin
    /// (straight thumb). Flexion bends toward +X in the chain plane,
    /// abduction (the opposition axis) lifts the chain plane toward +Y.
    /// SCOPE (r4, codex-review-20261204-hour15 option B): this is a
    /// SYNTHETIC REFERENCE module — declared segment lengths, arbitrary
    /// caller-supplied target points, no consumption of real Elena thumb
    /// bones, local rotations, measured fingertip positions or contact
    /// evidence. It must NOT be counted as real thumb capability; the
    /// production chain on the actual Elena rig is a separate,
    /// dependency-gated task.
    /// </summary>
    public sealed class GLMH02104Runtime
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";
        /// <summary>
        /// Versioned scope statement (r4 narrowing, hour15 review):
        /// synthetic reference only; real-Elena integration excluded.
        /// </summary>
        public const string ScopeDeclaration =
            "synthetic-reference; declared segment lengths; " +
            "no real-Elena bone consumption; not real thumb capability";
        /// <summary>Provenance: angles came from an external estimator.</summary>
        public const string ProvenanceInference = "inference";
        /// <summary>Provenance: a composed adapter motion (opposition/reset).</summary>
        public const string ProvenancePreset = "preset";

        /// <summary>Segment lengths in metres (SI), declared not measured.</summary>
        public const double CmcToMcpLength = 0.045;
        public const double McpToIpLength = 0.032;
        public const double IpToTipLength = 0.028;

        double _cmcFlexion, _cmcAbduction, _mcpFlexion, _ipFlexion;
        string _provenance = ProvenancePreset;

        public double CmcFlexion => _cmcFlexion;
        public double CmcAbduction => _cmcAbduction;
        public double McpFlexion => _mcpFlexion;
        public double IpFlexion => _ipFlexion;

        /// <summary>Provenance of the last pose-writing operation (distinct labels).</summary>
        public string Provenance => _provenance;

        static void RequireFiniteNonNegative(string name, double value, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException($"{name} must be finite", name);
            if (value < 0.0 || value > max)
                throw new ArgumentException(
                    $"{name} must be within [0, {max:0.###}] radians", name);
        }

        /// <summary>
        /// Sets the thumb joint angles (radians). Each angle is finite and
        /// clamped to [0, π/2] — a CMC/MCP/IP flexion beyond a right angle
        /// is not a declared capability of this slice and is refused.
        /// Marks the pose provenance "inference".
        /// </summary>
        public void SetThumbPose(double cmcFlexion, double cmcAbduction,
            double mcpFlexion, double ipFlexion)
        {
            const double quarter = Math.PI / 2.0;
            RequireFiniteNonNegative(nameof(cmcFlexion), cmcFlexion, quarter);
            RequireFiniteNonNegative(nameof(cmcAbduction), cmcAbduction, quarter);
            RequireFiniteNonNegative(nameof(mcpFlexion), mcpFlexion, quarter);
            RequireFiniteNonNegative(nameof(ipFlexion), ipFlexion, quarter);
            _cmcFlexion = cmcFlexion;
            _cmcAbduction = cmcAbduction;
            _mcpFlexion = mcpFlexion;
            _ipFlexion = ipFlexion;
            _provenance = ProvenanceInference;
        }

        /// <summary>
        /// Opposition, amount 0..1: rotates the thumb AWAY from the palm
        /// plane toward the fingers — abduction rises to 60° and CMC/MCP
        /// flexion each to 40°/40° at full amount, on TOP of the current
        /// pose (clamped to the declared maxima). Marks provenance "preset".
        /// </summary>
        public void ApplyOpposition(double amount)
        {
            if (double.IsNaN(amount) || double.IsInfinity(amount)
                || amount < 0.0 || amount > 1.0)
                throw new ArgumentException("opposition amount must be finite within [0,1]", nameof(amount));
            _cmcAbduction = Math.Min(_cmcAbduction + amount * (Math.PI / 3.0), Math.PI / 2.0);
            // r2: the documented +40deg per joint is authoritative — the
            // original PI/9 (20deg) silently halved the composed motion.
            _cmcFlexion = Math.Min(_cmcFlexion + amount * (Math.PI / 4.5), Math.PI / 2.0);
            _mcpFlexion = Math.Min(_mcpFlexion + amount * (Math.PI / 4.5), Math.PI / 2.0);
            _provenance = ProvenancePreset;
        }

        /// <summary>
        /// Reset: every joint angle returns to the neutral straight chain
        /// (the declared复位 semantics). Marks provenance "preset".
        /// </summary>
        public void Reset()
        {
            _cmcFlexion = 0.0;
            _cmcAbduction = 0.0;
            _mcpFlexion = 0.0;
            _ipFlexion = 0.0;
            _provenance = ProvenancePreset;
        }

        /// <summary>
        /// Forward kinematics: the direction of a segment with cumulative
        /// flexion f in the chain plane and abduction b out of it.
        /// Straight chain (f=b=0) points along +Z.
        /// </summary>
        static GLMVec3 SegmentDirection(double flexion, double abduction)
        {
            double cosB = Math.Cos(abduction);
            return new GLMVec3(
                Math.Sin(flexion) * cosB,
                Math.Sin(abduction),
                Math.Cos(flexion) * cosB);
        }

        /// <summary>Thumb TIP position (metres) from the CMC origin by FK.</summary>
        public GLMVec3 ThumbTipPosition()
        {
            GLMVec3 p = SegmentDirection(_cmcFlexion, _cmcAbduction) * CmcToMcpLength;
            p = p + SegmentDirection(_cmcFlexion + _mcpFlexion, _cmcAbduction) * McpToIpLength;
            p = p + SegmentDirection(_cmcFlexion + _mcpFlexion + _ipFlexion, _cmcAbduction) * IpToTipLength;
            return p;
        }

        /// <summary>Straight-line thumb-tip to fingertip distance (metres).</summary>
        public double ReachDistanceTo(GLMVec3 fingertip)
        {
            if (double.IsNaN(fingertip.X) || double.IsInfinity(fingertip.X)
                || double.IsNaN(fingertip.Y) || double.IsInfinity(fingertip.Y)
                || double.IsNaN(fingertip.Z) || double.IsInfinity(fingertip.Z))
                throw new ArgumentException("fingertip must be finite", nameof(fingertip));
            return ThumbTipPosition().DistanceTo(fingertip);
        }

        /// <summary>Reach verdict against a threshold in metres (SI).</summary>
        public bool CanReach(GLMVec3 fingertip, double thresholdMetres)
        {
            if (double.IsNaN(thresholdMetres) || double.IsInfinity(thresholdMetres) || thresholdMetres < 0.0)
                throw new ArgumentException("threshold must be finite and non-negative", nameof(thresholdMetres));
            return ReachDistanceTo(fingertip) <= thresholdMetres;
        }

        /// <summary>
        /// Thumb-to-finger reach over all four fingertips: the INDEX of the
        /// nearest finger and the minimal distance. Fingertips are metres.
        /// Every target point must be finite; an invalid point refuses the
        /// whole query before any distance is computed, so the pose and the
        /// provenance label are left untouched.
        /// </summary>
        public GLMFingerIndex NearestFinger(GLMVec3 index, GLMVec3 middle,
            GLMVec3 ring, GLMVec3 little, out double minimalDistanceMetres)
        {
            EnsureFinite(nameof(index), index);
            EnsureFinite(nameof(middle), middle);
            EnsureFinite(nameof(ring), ring);
            EnsureFinite(nameof(little), little);
            GLMVec3 tip = ThumbTipPosition();
            GLMVec3[] tips = { index, middle, ring, little };
            int best = 0;
            minimalDistanceMetres = tip.DistanceTo(tips[0]);
            for (int i = 1; i < tips.Length; i++)
            {
                double d = tip.DistanceTo(tips[i]);
                if (d < minimalDistanceMetres) { minimalDistanceMetres = d; best = i; }
            }
            return (GLMFingerIndex)best;
        }

        /// <summary>Refuses NaN/Infinity coordinates for the named finger.</summary>
        static void EnsureFinite(string fingerName, GLMVec3 p)
        {
            if (double.IsNaN(p.X) || double.IsInfinity(p.X)
                || double.IsNaN(p.Y) || double.IsInfinity(p.Y)
                || double.IsNaN(p.Z) || double.IsInfinity(p.Z))
                throw new ArgumentException(
                    fingerName + " fingertip must be finite", fingerName);
        }
    }
}
