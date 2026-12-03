// GLM-H02-105 (P0, LONG-TERM-V112-105): the full-hand high-dimensional
// joint-pose driving channel — the frozen 20D control channel is admitted
// ONLY as an explicitly mapped compatibility input.
//
// Primary channel: a 26-dimensional pose vector, one flexion angle per
// XR Hands joint id 1..26 (radians, 0 = straight, declared layout).
// Compatibility channel: the 20 frozen finger controls (4 fingers x
// {MCP flexion, PIP flexion, DIP flexion, Tip flexion, Spread}) are
// lifted onto the 26-dim layout through a DECLARED table. The spread
// control has NO lateral joint dimension in the 26-angle layout, so it
// is NOT silently folded anywhere: it is reported through
// CompatDroppedControls (auditable declared absence).
//
// Data contract: neuralife.virtual-hand.joint-frame/1.0.0 semantics —
// radians, angles validated finite and non-negative; provenance stays
// distinct: "fullhand" (primary channel) vs "compat-20d" (mapped
// legacy channel). Software-only, deterministic, no scene objects.
using System;

namespace Neuralife.VirtualHand.H02
{
    public sealed class GLMH02105Runtime
    {
        /// <summary>XR Hands joint ids 1..26, one flexion angle each.</summary>
        public const int JointCount = 26;
        /// <summary>The frozen compat channel: 4 fingers x 5 controls.</summary>
        public const int CompatControlCount = 20;

        public const string ProvenanceFullHand = "fullhand";
        public const string ProvenanceCompat20D = "compat-20d";

        /// <summary>
        /// The declared compat mapping: control c = base + k with
        /// base = 5*(finger-1) for fingers index/middle/ring/little.
        /// k=0 MCP flexion  -> Metacarpal AND Proximal dims (the single
        ///                     MCP control drives both proximal joints),
        /// k=1 PIP flexion  -> Intermediate dim,
        /// k=2 DIP flexion  -> Distal dim,
        /// k=3 Tip flexion  -> Tip dim,
        /// k=4 Spread       -> NO lateral joint dim in the 26-angle layout:
        ///                     declared absence, surfaced via
        ///                     CompatDroppedControls, never folded.
        /// </summary>
        static readonly int[] CompatControlTargetJoint = { 0, 1, 2, 3 }; // k offsets into a finger's 5-dim band

        double[] _pose = new double[JointCount];
        string _provenance = ProvenanceFullHand;
        readonly bool[] _compatDropped = new bool[4]; // per finger: spread dropped

        /// <summary>The served 26-dim pose (radians). Defensive copy out.</summary>
        public double[] CurrentPose => (double[])_pose.Clone();

        /// <summary>Provenance of the last admitted channel write (distinct labels).</summary>
        public string Provenance => _provenance;

        /// <summary>
        /// Per-finger spread controls dropped by the declared compat mapping
        /// (index 0..3 = index..little). True = that finger's spread control
        /// had no 26-dim target and was NOT applied.
        /// </summary>
        public bool CompatDroppedControls(int finger0to3)
        {
            if (finger0to3 < 0 || finger0to3 >= 4)
                throw new ArgumentException("finger index must be 0..3", nameof(finger0to3));
            return _compatDropped[finger0to3];
        }

        static void ValidateFiniteNonNegative(string name, double[] values)
        {
            if (values == null)
                throw new ArgumentNullException(nameof(values));
            for (int i = 0; i < values.Length; i++)
                if (double.IsNaN(values[i]) || double.IsInfinity(values[i]) || values[i] < 0.0)
                    throw new ArgumentException(
                        $"{name}[{i}] must be finite and non-negative (radians)", name);
        }

        /// <summary>
        /// PRIMARY channel: a full-hand 26-dim pose (one flexion per XR
        /// joint id, radians). Marks provenance "fullhand".
        /// </summary>
        public void SetFullHandPose(double[] jointFlexions)
        {
            if (jointFlexions == null)
                throw new ArgumentNullException(nameof(jointFlexions));
            if (jointFlexions.Length != JointCount)
                throw new ArgumentException(
                    $"the full-hand channel is {JointCount}-dimensional, got {jointFlexions.Length}",
                    nameof(jointFlexions));
            ValidateFiniteNonNegative(nameof(jointFlexions), jointFlexions);
            _pose = (double[])jointFlexions.Clone();
            _provenance = ProvenanceFullHand;
        }

        /// <summary>
        /// COMPATIBILITY channel: the frozen 20D finger controls lifted onto
        /// the 26-dim layout through the declared table (MCP flexion drives
        /// Metacarpal+Proximal; PIP/DIP/Tip map 1:1; spread is dropped with
        /// declared absence). Thumb/Wrist/Palm dims are untouched. Marks
        /// provenance "compat-20d".
        /// </summary>
        public void SetCompat20D(double[] controls)
        {
            if (controls == null)
                throw new ArgumentNullException(nameof(controls));
            if (controls.Length != CompatControlCount)
                throw new ArgumentException(
                    $"the compat channel is {CompatControlCount}-dimensional, got {controls.Length}",
                    nameof(controls));
            ValidateFiniteNonNegative(nameof(controls), controls);

            for (int finger = 0; finger < 4; finger++)
            {
                int base5 = 5 * finger;
                int dimBase = 7 + 5 * finger; // joint ids 7..11, 12..16, 17..21, 22..26 → dims idx-1
                // Metacarpal + Proximal both driven by the MCP flexion control.
                _pose[dimBase - 1] = controls[base5];         // Metacarpal (ids 7/12/17/22)
                _pose[dimBase] = controls[base5];             // Proximal  (ids 8/13/18/23)
                _pose[dimBase + 1] = controls[base5 + 1];     // Intermediate
                _pose[dimBase + 2] = controls[base5 + 2];     // Distal
                _pose[dimBase + 3] = controls[base5 + 3];     // Tip
                _compatDropped[finger] = true;                // spread: declared absence
            }
            _provenance = ProvenanceCompat20D;
        }

        /// <summary>The ProvenanceInference-style flexion of one joint id (1..26).</summary>
        public double JointFlexion(int jointId)
        {
            if (jointId < 1 || jointId > JointCount)
                throw new ArgumentException("jointId must be 1..26", nameof(jointId));
            return _pose[jointId - 1];
        }
    }
}
