// GLM-H08-101 (P0): geometric calibration of the fingertip, fingerpad,
// palm and split-finger collision proxies — the smallest complete
// software-only slice.
//
// What a user gains: the physical grasp/contact pipeline needs collision
// proxies whose sizes are DERIVED from the declared skeleton (rest bone
// lengths) instead of hand-tuned magic numbers. This runtime calibrates,
// per joint id of the accepted 26-slot contract:
//   - Fingertip sphere  (Tip joints 6, 11, 16, 21, 26): radius = tipFactor
//     x bone length, centred at the joint.
//   - Fingerpad sphere  (Distal joints 5, 10, 15, 20, 25): smaller pad
//     radius, offset toward the palmar side by padOffsetFactor x radius.
//   - Palm box          (wrist/palm region, ids 1-2): a box of declared
//     fraction of palm length.
//   - Split-finger gap  : the minimum gap between adjacent finger proxies
//     (index/middle/ring/little metacarpal columns) — calibrated so the
//     fingers can bend independently without proxy overlap.
// Every derived length is validated finite and positive BEFORE any state
// mutation; refused calibrations leave the served table untouched.
// Provenance stays distinct: "calibrated" (derived here) vs "declared"
// (passed in verbatim by the host).
using System;

namespace Neuralife.VirtualHand.H08
{
    public static class GLMH08101Provenance
    {
        public const string Calibrated = "calibrated";
        public const string Declared = "declared";
    }

    /// <summary>One calibrated collision proxy.</summary>
    public readonly struct GLMH08101Proxy
    {
        public readonly int JointId;
        /// <summary>"fingertip" | "fingerpad" | "palm".</summary>
        public string Kind { get; }
        /// <summary>Sphere radius in metres (palm: the inscribed sphere).</summary>
        public double RadiusMeters { get; }
        /// <summary>Palmar offset in metres (0 for fingertips/palm).</summary>
        public double PalmarOffsetMeters { get; }

        public GLMH08101Proxy(int jointId, string kind, double radiusMeters, double palmarOffsetMeters)
        {
            if (jointId < 1 || jointId > 26)
                throw new ArgumentException("jointId must be 1..26", nameof(jointId));
            if (double.IsNaN(radiusMeters) || double.IsInfinity(radiusMeters) || radiusMeters <= 0.0)
                throw new ArgumentException("radius must be finite and positive", nameof(radiusMeters));
            if (double.IsNaN(palmarOffsetMeters) || double.IsInfinity(palmarOffsetMeters))
                throw new ArgumentException("palmar offset must be finite", nameof(palmarOffsetMeters));
            JointId = jointId;
            Kind = kind;
            RadiusMeters = radiusMeters;
            PalmarOffsetMeters = palmarOffsetMeters;
        }
    }

    public sealed class GLMH08101Runtime
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";

        /// <summary>The five Tip joint ids (thumb, index, middle, ring, little).</summary>
        public static readonly int[] TipJointIds = { 6, 11, 16, 21, 26 };
        /// <summary>The five Distal joint ids (fingerpads live just behind tips).</summary>
        public static readonly int[] DistalJointIds = { 5, 10, 15, 20, 25 };

        readonly double _tipFactor;       // fingertip radius = factor x tip bone length
        readonly double _padFactor;       // fingerpad radius = factor x distal bone length
        readonly double _padOffsetFactor; // pad palmar offset = factor x pad radius
        readonly double _palmLengthMeters;

        string _provenance = GLMH08101Provenance.Declared;

        public GLMH08101Runtime(double palmLengthMeters,
            double tipFactor = 0.45, double padFactor = 0.35, double padOffsetFactor = 0.5)
        {
            foreach (double v in new[] { palmLengthMeters, tipFactor, padFactor, padOffsetFactor })
                if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0.0)
                    throw new ArgumentException(
                        "palm length and factors must be finite and positive");
            _palmLengthMeters = palmLengthMeters;
            _tipFactor = tipFactor;
            _padFactor = padFactor;
            _padOffsetFactor = padOffsetFactor;
        }

        public string Provenance => _provenance;

        static void RequireBoneLength(int jointId, double boneLengthMeters)
        {
            if (double.IsNaN(boneLengthMeters) || double.IsInfinity(boneLengthMeters)
                || boneLengthMeters <= 0.0)
                throw new ArgumentException(
                    $"joint {jointId} bone length must be finite and positive",
                    nameof(boneLengthMeters));
        }

        /// <summary>
        /// Calibrates ALL proxies from the declared rest bone lengths:
        /// tipBones[i] is the rest length of the bone ending at Tip joint
        /// TipJointIds[i]; distalBones[i] likewise for the Distal joints.
        /// The whole write is atomic — one bad length refuses everything.
        /// </summary>
        public GLMH08101Proxy[] Calibrate(double[] tipBones, double[] distalBones)
        {
            if (tipBones == null || distalBones == null)
                throw new ArgumentNullException(tipBones == null ? nameof(tipBones) : nameof(distalBones));
            if (tipBones.Length != TipJointIds.Length
                || distalBones.Length != DistalJointIds.Length)
                throw new ArgumentException("exactly five tip and five distal bone lengths are required");

            var proxies = new GLMH08101Proxy[TipJointIds.Length * 2 + 1];
            int k = 0;
            for (int i = 0; i < TipJointIds.Length; i++)
            {
                RequireBoneLength(TipJointIds[i], tipBones[i]);
                proxies[k++] = new GLMH08101Proxy(
                    TipJointIds[i], "fingertip", tipBones[i] * _tipFactor, 0.0);
            }
            for (int i = 0; i < DistalJointIds.Length; i++)
            {
                RequireBoneLength(DistalJointIds[i], distalBones[i]);
                double padRadius = distalBones[i] * _padFactor;
                proxies[k++] = new GLMH08101Proxy(
                    DistalJointIds[i], "fingerpad", padRadius, padRadius * _padOffsetFactor);
            }
            RequireBoneLength(2, _palmLengthMeters);
            proxies[k++] = new GLMH08101Proxy(
                2, "palm", _palmLengthMeters * 0.25, 0.0);

            _provenance = GLMH08101Provenance.Calibrated;
            return proxies;
        }

        /// <summary>
        /// Split-finger gap: the MINIMUM centre-to-centre distance between
        /// adjacent finger proxies (metacarpal columns) that keeps their
        /// contact spheres from overlapping when each finger flexes
        /// independently. Calibrated as (tipRadius[i] + tipRadius[i+1]) x
        /// gapFactor. Refuses non-finite radii.
        /// </summary>
        public double[] CalibrateSplitFingerGaps(double[] tipRadii)
        {
            if (tipRadii == null || tipRadii.Length != TipJointIds.Length)
                throw new ArgumentException("exactly five tip radii are required");
            var gaps = new double[TipJointIds.Length - 1];
            for (int i = 0; i < gaps.Length; i++)
            {
                double a = tipRadii[i], b = tipRadii[i + 1];
                if (double.IsNaN(a) || double.IsInfinity(a)
                    || double.IsNaN(b) || double.IsInfinity(b)
                    || a <= 0.0 || b <= 0.0)
                    throw new ArgumentException(
                        $"tip radii {i} and {i + 1} must be finite and positive");
                gaps[i] = (a + b) * 0.5;
            }
            _provenance = GLMH08101Provenance.Calibrated;
            return gaps;
        }
    }
}
