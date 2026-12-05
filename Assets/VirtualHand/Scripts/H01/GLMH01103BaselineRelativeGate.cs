// GLM-H01-103 r16: baseline-relative acceptance gate around the
// reviewer-owned GLMH01103GeometryOracle.
//
// hour11 finding: appending "deltaSelfIntersections=0" to the oracle
// text does not make it a VERDICT — the oracle still reported
// FailCorrectionInsufficient because the frozen absolute threshold
// MaxSelfIntersections=0 is unsatisfiable on the stock Elena asset
// (its defect-free baseline carries 65 intersections). This wrapper
// computes the baseline-relative verdict, keeps the full oracle detail
// in the text, and exposes Pass so TESTS can fail on a real defect.
//
// The reviewer-owned oracle file is NOT modified: the reviewer's
// absolute gate stays authoritative for its own verdict; this gate is
// the task-level acceptance layer the reviewer asked to define
// ("define baseline-relative self-intersection verdict").
#if UNITY_EDITOR
using System.Collections.Generic;

namespace Neuralife.VirtualHand.H01.EditorTools
{
    public static class GLMH01103BaselineRelativeGate
    {
        /// <summary>Verdict basis: the correction must not ADD a single
        /// self-intersection over the stock-mesh baseline. Any positive
        /// delta fails; the absolute baseline count alone cannot fail
        /// because the asset is what it is.</summary>
        public const int MaxBaselineDelta = 0;

        public struct Result
        {
            public bool Pass;
            public string Text;
            public int CorrectedIntersections;
            public int BaselineIntersections;
            public int Delta;
            // r17 (hour12): the FULL oracle verdict passthrough - the gate
            // cannot disagree with the oracle it wraps.
            public string OracleVerdict;
            public string[] OracleFailures;
            public double AffectedRms;
            public double NonTargetMax;
            public double SeamMax;
            public double ShrinkRatio;
            public double EdgeStrainMax;
            public double AreaStrainMax;
        }

        /// <summary>Runs the reviewer oracle on the corrected cloud AND
        /// the same census on the defect-free baseline, then rules on the
        /// delta. The returned Text carries the raw oracle verdict plus
        /// the baseline-relative ruling so nothing is hidden.</summary>
        public static Result Evaluate(GLMH01103OracleFixtureData fixture,
            UnityEngine.Vector3[] correctedLocal,
            UnityEngine.Vector3[] baselineLocal,
            UnityEngine.Matrix4x4 localToWorld)
        {
            var oracle = GLMH01103GeometryOracle.Evaluate(
                fixture, correctedLocal, localToWorld);
            int baseline = GLMH01103GeometryOracle.CountSelfIntersections(
                fixture, baselineLocal, localToWorld);
            int delta = oracle.SelfIntersectionCount - baseline;

            // r17 (hour12): the gate is a PURE PASSTHROUGH of the
            // reviewer oracle - every failure condition the oracle
            // reported (shrink, edge/area strain, seam, non-target,
            // defect unrepaired, topology mismatch) fails the gate. The
            // only candidate-side ruling is the baseline-relative
            // intersection delta, because the absolute count is a stock-
            // asset property. Selective condition picking is removed.
            bool oracleFailed = oracle.Verdict !=
                GLMH01103OracleVerdict.Pass;
            bool pass = !oracleFailed && delta <= MaxBaselineDelta;

            string text = "Gate" + (pass ? "Pass" : "Fail") +
                "|oracleVerdict=" + oracle.Verdict +
                "|affectedRms=" + oracle.Affected.Rms.ToString("F6") +
                "|nonTargetMax=" + oracle.NonTarget.Max.ToString("F6") +
                "|shrink=" + oracle.ShrinkRatio.ToString("F4") +
                "|correctedSelfIntersections=" + oracle.SelfIntersectionCount +
                "|baselineSelfIntersections=" + baseline +
                "|deltaSelfIntersections=" + delta;
            if (oracle.Failures.Length > 0)
                text += "|oracleFailures=" + string.Join("; ", oracle.Failures);

            return new Result
            {
                Pass = pass,
                Text = text,
                CorrectedIntersections = oracle.SelfIntersectionCount,
                BaselineIntersections = baseline,
                Delta = delta,
                OracleVerdict = oracle.Verdict.ToString(),
                OracleFailures = oracle.Failures,
                AffectedRms = oracle.Affected.Rms,
                NonTargetMax = oracle.NonTarget.Max,
                SeamMax = oracle.Seam.Max,
                ShrinkRatio = oracle.ShrinkRatio,
                EdgeStrainMax = oracle.EdgeStrainMax,
                AreaStrainMax = oracle.AreaStrainMax,
            };
        }
    }
}
#endif
