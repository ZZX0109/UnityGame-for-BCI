using System.Text;
using UnityEngine;

namespace StreetCrossing.Integration
{
    /// <summary>
    /// Pure helpers for the low-rate XR-vs-skeleton hand telemetry. Kept side-effect
    /// free so the formatting and cadence rules are unit-testable without a device
    /// or an XR subsystem; <see cref="StreetTrackedHands"/> owns the sampling.
    /// All strings are built only when a line is actually emitted (≈1 Hz).
    /// </summary>
    public static class HandDiagnosticLog
    {
        /// <summary>Minimum interval between two diagnostics lines at the given rate.</summary>
        public static double IntervalSeconds(double hz)
            => hz > 0.01 ? 1.0 / hz : double.PositiveInfinity;

        /// <summary>True when a line is due; false when the rate is invalid or too soon.</summary>
        public static bool Due(double unscaledNow, double lastEmit, double hz)
            => unscaledNow - lastEmit >= IntervalSeconds(hz);

        /// <summary>Rounded "0.00" or "NA" for unmeasurable values.</summary>
        public static string F(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "NA";
            return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        static string V(Vector3 v)
            => "(" + F(v.x) + "," + F(v.y) + "," + F(v.z) + ")";

        /// <summary>
        /// One compact line per hand: source, tracked joint count, measured curl per
        /// digit, the rendered 20-control array, the last wrist IK target versus the
        /// actual skeleton wrist position, and the tracked-vs-skeleton palm angle.
        /// </summary>
        public static string Line(char side, ref StreetTrackedHands.HandDiagnosticsSample s)
        {
            var sb = new StringBuilder(256);
            sb.Append(side).Append(": src=").Append(s.Source);
            sb.Append(" valid=").Append(s.ValidJointCount);
            sb.Append(" curl=[");
            sb.Append(F(s.ThumbCurl)).Append(',');
            sb.Append(F(s.IndexCurl)).Append(',');
            sb.Append(F(s.MiddleCurl)).Append(',');
            sb.Append(F(s.RingCurl)).Append(',');
            sb.Append(F(s.LittleCurl)).Append(']');

            sb.Append(" ctl=[");
            if (s.RenderedControls == null)
                sb.Append("none");
            else
            {
                for (int i = 0; i < s.RenderedControls.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(F(s.RenderedControls[i]));
                }
            }
            sb.Append(']');

            sb.Append(" tgt=").Append(V(s.WristTarget));
            sb.Append(" wrist=").Append(s.HasWristBone ? V(s.WristBonePosition) : "none");
            sb.Append(" dPos=").Append(s.HasWristBone
                ? F(Vector3.Distance(s.WristTarget, s.WristBonePosition))
                : "NA");
            if (s.HasPalmSample)
            {
                sb.Append(" palm=(").Append(F(s.TrackedPalm.x)).Append(',')
                    .Append(F(s.TrackedPalm.y)).Append(',')
                    .Append(F(s.TrackedPalm.z)).Append(',')
                    .Append(F(s.TrackedPalm.w)).Append(')');
                sb.Append(" dPalm=").Append(F(s.PalmAngleErrorDeg)).Append("deg");
            }
            else
            {
                sb.Append(" palm=none dPalm=NA");
            }
            return sb.ToString();
        }
    }
}
