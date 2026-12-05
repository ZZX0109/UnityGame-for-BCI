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

            // r17 (hour12): the gate consumes EVERY reviewer-oracle
            // failure condition. The ONLY relaxation is the
            // self-intersection COUNT rule, judged baseline-relative
            // because the frozen absolute threshold (0) is unsatisfiable
            // on the stock asset (baseline 65). Shrink, edge/area strain,
            // seam, non-target, defect-unrepaired and any other oracle
            // failure line fails the gate outright - no selective
            // condition picking, no repackaging a failing oracle.
            var otherFailures = new List<string>();
            foreach (var f in oracle.Failures)
                if (!IsSelfIntersectionFailure(f))
                    otherFailures.Add(f);
            bool pass =
                otherFailures.Count == 0 &&
                delta <= MaxBaselineDelta &&
                oracle.NonTarget.Max <= GLMH01103OracleThresholds.NonTargetCapMetres &&
                oracle.Affected.Rms <= GLMH01103OracleThresholds.AffectedRmsCapMetres &&
                oracle.Seam.Max <= GLMH01103OracleThresholds.NonTargetCapMetres &&
                oracle.EdgeStrainMax <= GLMH01103OracleThresholds.EdgeStrainCap &&
                oracle.AreaStrainMax <= GLMH01103OracleThresholds.AreaStrainCap &&
                oracle.ShrinkRatio >= GLMH01103OracleThresholds.ShrinkDetectionRatio;

            string text = "Gate" + (pass ? "Pass" : "Fail") +
                "|oracleVerdict=" + oracle.Verdict +
                "|affectedRms=" + oracle.Affected.Rms.ToString("F6") +
                "|nonTargetMax=" + oracle.NonTarget.Max.ToString("F6") +
                "|seamMax=" + oracle.Seam.Max.ToString("F6") +
                "|edgeStrainMax=" + oracle.EdgeStrainMax.ToString("F6") +
                "|areaStrainMax=" + oracle.AreaStrainMax.ToString("F6") +
                "|shrink=" + oracle.ShrinkRatio.ToString("F4") +
                "|correctedSelfIntersections=" + oracle.SelfIntersectionCount +
                "|baselineSelfIntersections=" + baseline +
                "|deltaSelfIntersections=" + delta;
            if (otherFailures.Count > 0)
                text += "|gateFailures=" + string.Join("; ", otherFailures);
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

        /// <summary>True when the oracle failure line is the
        /// self-intersection count (the one baseline-relative rule).
        /// Matching is explicit: the oracle phrases it as
        /// "self-intersections on the affected region: N".</summary>
        static bool IsSelfIntersectionFailure(string failure)
        {
            if (failure == null) return false;
            return failure.StartsWith("self-intersections on the affected region",
                System.StringComparison.Ordinal);
        }
    }
}
#endif
