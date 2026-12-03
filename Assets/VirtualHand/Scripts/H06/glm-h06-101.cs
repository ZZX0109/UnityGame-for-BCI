// GLM-H06-101 (P0, LONG-TERM-V112-101): wrist pose separation — wrist
// flexion/extension, radial-ulnar deviation and forearm pronation/supination
// as THREE DISTINCT, independently validated channels.
//
// Why separate channels: the 20-control legacy contract drove the wrist as
// one blended pose; real users flex the wrist WITHOUT turning the forearm.
// This slice declares the joint-frame/1.0.0 wrist sub-pose as three typed
// dimensions, each with its own anatomical range and its own provenance,
// and composes them into ONE wrist local rotation in a declared order:
//   R_wrist = Rz(pronation) * Ry(deviation) * Rx(flexion)   (Unity radians)
// so a pure pronation never leaks flexion and vice versa (composed-
// channels-only would couple them).
//
// Units: radians (SI), degrees only at the test boundary. Every angle is
// finite and range-checked BEFORE any state mutation; refused writes leave
// the served pose untouched. Provenance stays distinct: "measured" (from
// the device seam) vs "assistance" (adapter-composed neutral correction).
using System;

namespace Neuralife.VirtualHand.H06
{
    /// <summary>Provenance labels for the wrist surface (distinct, per contract).</summary>
    public static class GLMH06101Provenance
    {
        /// <summary>Angles came through the device/estimator seam.</summary>
        public const string Measured = "measured";
        /// <summary>Angles were composed by the adapter (assistance path).</summary>
        public const string Assistance = "assistance";
    }

    /// <summary>Anatomical limits for one wrist/forearm dimension (radians).</summary>
    public readonly struct GLMH06101Range
    {
        public readonly double Min, Max;
        public GLMH06101Range(double min, double max)
        {
            if (double.IsNaN(min) || double.IsInfinity(min)
                || double.IsNaN(max) || double.IsInfinity(max) || max < min)
                throw new ArgumentException("range must be finite with max >= min");
            Min = min;
            Max = max;
        }
        public bool Contains(double v) => v >= Min && v <= Max;
    }

    public sealed class GLMH06101Runtime
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";

        /// <summary>Neutral wrist: all three dimensions at zero.</summary>
        public static readonly GLMH06101Range FlexionExtension = new GLMH06101Range(
            -Math.PI / 2.0, Math.PI / 2.0);              // ±90°
        public static readonly GLMH06101Range RadialUlnarDeviation = new GLMH06101Range(
            -Math.PI / 6.0, Math.PI / 3.0);              // -30° radial .. +60° ulnar
        public static readonly GLMH06101Range PronationSupination = new GLMH06101Range(
            -Math.PI, Math.PI);                          // ±180° forearm twist

        double _flexion, _deviation, _pronation;
        string _provenance = GLMH06101Provenance.Assistance;

        public double Flexion => _flexion;
        public double Deviation => _deviation;
        public double Pronation => _pronation;
        /// <summary>Provenance of the last ADMITTED write (distinct labels).</summary>
        public string Provenance => _provenance;

        static double Validated(string name, double value, GLMH06101Range range)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException($"{name} must be finite", name);
            if (!range.Contains(value))
                throw new ArgumentException(
                    $"{name}={value:0.###} is outside the anatomical range [{range.Min:0.###}, {range.Max:0.###}]",
                    name);
            return value;
        }

        /// <summary>
        /// Sets all three wrist dimensions at once (radians). Every angle is
        /// validated BEFORE any mutation — one bad angle refuses the whole
        /// write and the served pose stays coherent.
        /// </summary>
        public void SetWristPose(double flexion, double deviation, double pronation,
            string provenance)
        {
            double f = Validated(nameof(flexion), flexion, FlexionExtension);
            double d = Validated(nameof(deviation), deviation, RadialUlnarDeviation);
            double p = Validated(nameof(pronation), pronation, PronationSupination);
            if (provenance != GLMH06101Provenance.Measured
                && provenance != GLMH06101Provenance.Assistance)
                throw new ArgumentException(
                    "provenance must be a typed label (measured|assistance)",
                    nameof(provenance));
            _flexion = f;
            _deviation = d;
            _pronation = p;
            _provenance = provenance;
        }

        /// <summary>
        /// THE SEPARATION INVARIANT: each dimension maps to exactly ONE
        /// elementary axis — flexion about X, deviation about Y, pronation
        /// about Z (declared local-axis compensation for the wrist chain).
        /// Setting one dimension NEVER changes the other two.
        /// </summary>
        public static UnityEngine.Quaternion ComposeWristRotation(
            double flexion, double deviation, double pronation)
        {
            if (double.IsNaN(flexion) || double.IsInfinity(flexion)
                || double.IsNaN(deviation) || double.IsInfinity(deviation)
                || double.IsNaN(pronation) || double.IsInfinity(pronation))
                throw new ArgumentException("angles must be finite");
            // The contract is radians; Unity's Euler API is degrees.
            float deg = (float)(180.0 / Math.PI);
            return UnityEngine.Quaternion.Euler(
                (float)flexion * deg, (float)deviation * deg, (float)pronation * deg);
        }

        /// <summary>The composed wrist LOCAL rotation for the served pose.</summary>
        public UnityEngine.Quaternion WristRotation() =>
            ComposeWristRotation(_flexion, _deviation, _pronation);

        /// <summary>
        /// Declared neutral (assistance) reset: all three dimensions return
        /// to zero and the provenance flips to "assistance" — an explicit,
        /// labelled adapter motion, never silently reported as measured.
        /// </summary>
        public void ResetToNeutral()
        {
            _flexion = 0.0;
            _deviation = 0.0;
            _pronation = 0.0;
            _provenance = GLMH06101Provenance.Assistance;
        }
    }
}
