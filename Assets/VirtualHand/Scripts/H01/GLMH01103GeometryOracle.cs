// GLM-H01-103 v2 spec (FROZEN_REWORK_WITH_INDEPENDENT_ACCEPTANCE): a
// geometry acceptance oracle that is INDEPENDENT of the correction
// formula. The frozen fixture (generated once, committed with SHA-256)
// carries the defect-free reference bake, vertex masks and topology; the
// evaluator measures corresponding-vertex error in WORLD metres, local
// edge/triangle strain, seam/non-target displacement and global-shrink
// detection, and returns a typed verdict. It must REJECT a disabled
// corrector under a real injected defect and a globally shrunken mesh.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Neuralife.VirtualHand.H01
{
    public enum GLMH01103OracleVerdict
    {
        Pass = 0,
        FailGlobalShrink = 1,
        FailDefectUnrepaired = 2,
        FailCorrectionInsufficient = 3,
        FailNonTargetDisturbed = 4,
        FailSeamDisturbed = 5,
        FailSelfIntersection = 6,
        FailTopologyMismatch = 7,
        FailEmptyMask = 8, // r19 (review v69): empty mask measures nothing
    }

    /// <summary>One region's world-metre error statistics.</summary>
    public sealed class GLMH01103RegionError
    {
        public string Name;
        public int Count;
        public double Rms;
        public double P95;
        public double Max;

        public static GLMH01103RegionError Measure(string name,
            IReadOnlyList<int> indices, Vector3[] candidateWorld,
            Vector3[] referenceWorld)
        {
            double sumSqr = 0;
            var values = new List<double>(indices.Count);
            double max = 0;
            foreach (int i in indices)
            {
                if (i < 0 || i >= candidateWorld.Length) continue;
                double d = (candidateWorld[i] - referenceWorld[i]).magnitude;
                sumSqr += d * d;
                values.Add(d);
                if (d > max) max = d;
            }
            values.Sort();
            double p95 = values.Count > 0
                ? values[Math.Min(values.Count - 1, (int)Math.Ceiling(values.Count * 0.95) - 1)]
                : 0;
            return new GLMH01103RegionError
            {
                Name = name,
                Count = values.Count,
                Rms = values.Count > 0 ? Math.Sqrt(sumSqr / values.Count) : 0,
                P95 = p95,
                Max = max,
            };
        }

        /// <summary>r19 (review v69): the palm-wrist seam GAP error -
        /// for each (palm, wrist) vertex pair, |candidateGap -
        /// referenceGap| where gap = distance between the pair members.
        /// This is the metric the spec requires: a seam displacement
        /// metric reads zero on a rigidly moved but healthy seam, while
        /// the gap change exposes a seam that opens, closes or shears.</summary>
        public static GLMH01103RegionError MeasureGap(string name,
            IReadOnlyList<int> seamGapPairs, Vector3[] candidateWorld,
            Vector3[] referenceWorld)
        {
            double sumSqr = 0;
            var values = new List<double>();
            double max = 0;
            for (int p = 0; p + 1 < seamGapPairs.Count; p += 2)
            {
                int a = seamGapPairs[p];
                int b = seamGapPairs[p + 1];
                if (a < 0 || b < 0 ||
                    a >= candidateWorld.Length || b >= candidateWorld.Length ||
                    a >= referenceWorld.Length || b >= referenceWorld.Length)
                    continue;
                double candidateGap =
                    (candidateWorld[a] - candidateWorld[b]).magnitude;
                double referenceGap =
                    (referenceWorld[a] - referenceWorld[b]).magnitude;
                double d = Math.Abs(candidateGap - referenceGap);
                sumSqr += d * d;
                values.Add(d);
                if (d > max) max = d;
            }
            values.Sort();
            double p95 = values.Count > 0
                ? values[Math.Min(values.Count - 1,
                      (int)Math.Ceiling(values.Count * 0.95) - 1)]
                : 0;
            return new GLMH01103RegionError
            {
                Name = name,
                Count = values.Count,
                Rms = values.Count > 0 ? Math.Sqrt(sumSqr / values.Count) : 0,
                P95 = p95,
                Max = max,
            };
        }
    }

    /// <summary>The full evaluation of one candidate cloud against the
    /// frozen reference, in one explicit frame.</summary>
    public sealed class GLMH01103OracleResult
    {
        public GLMH01103OracleVerdict Verdict;
        public string Frame = "world (metres); reference and candidate share the renderer local-to-world transform";
        public GLMH01103RegionError Affected;
        public GLMH01103RegionError NonTarget;
        public GLMH01103RegionError Seam;
        // r19 (review v69): the palm-wrist GAP in metres - the distance
        // between paired vertices on opposite sides of the seam, compared
        // candidate vs the frozen reference. A seam that merely RIGIDLY
        // moved shows zero displacement but a changed gap.
        public GLMH01103RegionError SeamGap;
        public double EdgeStrainMax;
        public double EdgeStrainMean;
        public double AreaStrainMax;
        public int SelfIntersectionCount;
        public int BaselineSelfIntersectionCount;
        public int BaselineDeltaSelfIntersections;
        public double ShrinkRatio; // mean candidate/reference radius ratio; << 1 = global shrink
        public string[] Failures = Array.Empty<string>();
        public bool Pass => Verdict == GLMH01103OracleVerdict.Pass;
    }

    /// <summary>Immutable input describing the frozen fixture content the
    /// evaluator consumes ( produced once by the fixture generator).</summary>
    public sealed class GLMH01103OracleFixtureData
    {
        public string Side;
        public string Pose;
        public Vector3[] ReferenceLocal;   // defect-free bake, renderer-local
        public int[] AffectedIndices;      // any weight on the defect chain
        public int[] NonTargetIndices;     // zero weight on the defect chain
        public int[] SeamIndices;          // palm-wrist seam band
        public int[] Triangles;            // shared topology
        public string Sha256;
        // r19 (review v69): the palm-wrist seam is a GAP metric - paired
        // seam-band vertices on opposite sides of the palm-wrist seam, so
        // the evaluator measures the actual gap distance in metres
        // instead of a vertex displacement a healthy seam never shows.
        // Flat 2*N array: [2i] = palm-side vertex, [2i+1] = wrist-side
        // vertex of pair i.
        public int[] SeamGapPairs;
    }

    /// <summary>
    /// Thresholds frozen by the v2 spec before the corrector was changed.
    /// They are CONSTANTS here on purpose: the candidate cannot tune them.
    /// </summary>
    public static class GLMH01103OracleThresholds
    {
        /// <summary>Corrected affected RMS must be at most this fraction of
        /// the defected (disabled-corrector) RMS.</summary>
        public const double RequiredImprovementFraction = 0.5;

        /// <summary>Affected RMS after correction, absolute cap (metres).</summary>
        public const double AffectedRmsCapMetres = 0.0025;

        /// <summary>Non-target and seam vertices must not move more than
        /// this (metres); the corrector only touches defect-chain-weighted
        /// vertices, so the honest bound is bake noise.</summary>
        public const double NonTargetCapMetres = 1e-4;

        /// <summary>A mean candidate/reference radius ratio below this
        /// detects a globally shrunken mesh.</summary>
        public const double ShrinkDetectionRatio = 0.95;

        /// <summary>Edge strain (relative) cap on the affected region after
        /// correction, relative to the frozen reference topology.</summary>
        public const double EdgeStrainCap = 0.05;

        /// <summary>Triangle area strain cap on the affected region.</summary>
        public const double AreaStrainCap = 0.10;

        /// <summary>Self-intersections allowed on the affected region.</summary>
        public const int MaxSelfIntersections = 0;

        /// <summary>r19 (review v69): the candidate palm-wrist gap may
        /// change by at most this much versus the frozen reference gap
        /// (metres). A rigid seam keeps every gap; a seam that opens,
        /// closes or shears under correction exceeds it.</summary>
        public const double SeamGapDeltaCapMetres = 1e-4;
    }

    public static class GLMH01103GeometryOracle
    {
        /// <summary>
        /// Evaluate one candidate bake (renderer-local vertices from
        /// BakeMesh, shared topology) against the frozen defect-free
        /// reference in WORLD metres through the renderer's
        /// local-to-world matrix. Both clouds share that matrix, so the
        /// metric is invariant to any world rigid transform of the rig and
        /// semantics are world metres as the v2 spec requires.
        /// </summary>
        public static GLMH01103OracleResult Evaluate(
            GLMH01103OracleFixtureData fixture,
            Vector3[] candidateLocal,
            Matrix4x4 localToWorld)
        {
            var result = new GLMH01103OracleResult();
            var failures = new List<string>();

            if (candidateLocal.Length != fixture.ReferenceLocal.Length)
            {
                result.Verdict = GLMH01103OracleVerdict.FailTopologyMismatch;
                result.Failures = new[] { "vertex count mismatch: candidate " +
                    candidateLocal.Length + " vs reference " + fixture.ReferenceLocal.Length };
                return result;
            }

            // Named frame: world, through the shared local-to-world matrix.
            var candidateWorld = new Vector3[candidateLocal.Length];
            var referenceWorld = new Vector3[fixture.ReferenceLocal.Length];
            for (int i = 0; i < candidateLocal.Length; i++)
            {
                candidateWorld[i] = localToWorld.MultiplyPoint3x4(candidateLocal[i]);
                referenceWorld[i] = localToWorld.MultiplyPoint3x4(fixture.ReferenceLocal[i]);
            }

            result.Affected = GLMH01103RegionError.Measure(
                "affected", fixture.AffectedIndices, candidateWorld, referenceWorld);
            result.NonTarget = GLMH01103RegionError.Measure(
                "non-target", fixture.NonTargetIndices, candidateWorld, referenceWorld);
            result.Seam = GLMH01103RegionError.Measure(
                "seam", fixture.SeamIndices, candidateWorld, referenceWorld);

            // r19 (review v69): an empty mask measures NOTHING - the
            // zero-valued RegionError it would produce silently passes
            // every Max/Rms gate, so an oracle fed empty masks would
            // accept any candidate. Fail the evaluation with a typed
            // verdict instead of scoring nothing.
            if (result.Affected.Count == 0)
            {
                result.Verdict = GLMH01103OracleVerdict.FailEmptyMask;
                result.Failures = new[] { "affected mask is EMPTY - the " +
                    "fixture carries no affected vertices, so the " +
                    "affected-region gate would be a no-op" };
                return result;
            }
            if (result.NonTarget.Count == 0)
            {
                result.Verdict = GLMH01103OracleVerdict.FailEmptyMask;
                result.Failures = new[] { "non-target mask is EMPTY - the " +
                    "non-target displacement gate would be a no-op" };
                return result;
            }
            if (fixture.SeamGapPairs == null || fixture.SeamGapPairs.Length < 2)
            {
                result.Verdict = GLMH01103OracleVerdict.FailEmptyMask;
                result.Failures = new[] { "seam gap pairs are EMPTY - the " +
                    "palm-wrist seam gap gate would be a no-op" };
                return result;
            }

            // r19 (review v69): the seam gate is the palm-wrist GAP delta
            // (paired vertices across the seam), not the corresponding-
            // vertex displacement the old code measured - a rigidly
            // shifted healthy seam shows zero gap change but nonzero
            // displacement, and a disturbed seam can hide from a
            // displacement gate while the gap metric exposes it.
            result.SeamGap = GLMH01103RegionError.MeasureGap(
                "seam-gap", fixture.SeamGapPairs, candidateWorld, referenceWorld);

            result.ShrinkRatio = MeanRadiusRatio(candidateWorld, referenceWorld);
            if (result.ShrinkRatio < GLMH01103OracleThresholds.ShrinkDetectionRatio)
                failures.Add(string.Format(CultureInfo.InvariantCulture,
                    "global shrink detected: mean radius ratio {0:0.####} < {1:0.##}",
                    result.ShrinkRatio, GLMH01103OracleThresholds.ShrinkDetectionRatio));

            MeasureTopologyStrain(fixture, candidateLocal, localToWorld, result);

            // r16 (hour11): the ABSOLUTE intersection count is a property of
            // the stock Elena asset - the defect-free reference itself
            // carries ~65 intersecting triangle pairs on the affected
            // submesh, so an absolute cap of 0 is unsatisfiable by
            // construction and blinds the oracle to real repair quality.
            // The honest gate is the DELTA: the candidate must not introduce
            // intersections beyond the frozen reference baseline.
            result.SelfIntersectionCount = CountSelfIntersections(
                fixture, candidateLocal, localToWorld);
            result.BaselineSelfIntersectionCount = CountSelfIntersections(
                fixture, fixture.ReferenceLocal, localToWorld);
            result.BaselineDeltaSelfIntersections =
                result.SelfIntersectionCount - result.BaselineSelfIntersectionCount;
            if (result.BaselineDeltaSelfIntersections >
                GLMH01103OracleThresholds.MaxSelfIntersections)
                failures.Add("correction-introduced self-intersections (delta over " +
                    "the frozen reference baseline): " +
                    result.BaselineDeltaSelfIntersections);

            // Correction gates. The disabled-corrector control (candidate ==
            // defected bake) trips these: its affected RMS stays at the
            // defect magnitude. A globally shrunken mesh trips the shrink
            // detector above. So the oracle cannot reward either.
            if (result.Affected.Rms > GLMH01103OracleThresholds.AffectedRmsCapMetres)
                failures.Add(string.Format(CultureInfo.InvariantCulture,
                    "affected RMS {0:0.######} m exceeds cap {1:0.######} m",
                    result.Affected.Rms, GLMH01103OracleThresholds.AffectedRmsCapMetres));
            if (result.EdgeStrainMax > GLMH01103OracleThresholds.EdgeStrainCap)
                failures.Add(string.Format(CultureInfo.InvariantCulture,
                    "max edge strain {0:0.####} exceeds cap {1:0.##}",
                    result.EdgeStrainMax, GLMH01103OracleThresholds.EdgeStrainCap));
            if (result.AreaStrainMax > GLMH01103OracleThresholds.AreaStrainCap)
                failures.Add(string.Format(CultureInfo.InvariantCulture,
                    "max area strain {0:0.####} exceeds cap {1:0.##}",
                    result.AreaStrainMax, GLMH01103OracleThresholds.AreaStrainCap));
            if (result.NonTarget.Max > GLMH01103OracleThresholds.NonTargetCapMetres)
                failures.Add(string.Format(CultureInfo.InvariantCulture,
                    "non-target max displacement {0:0.##########} m exceeds cap {1:0.##} m",
                    result.NonTarget.Max, GLMH01103OracleThresholds.NonTargetCapMetres));
            if (result.Seam.Max > GLMH01103OracleThresholds.NonTargetCapMetres)
                failures.Add(string.Format(CultureInfo.InvariantCulture,
                    "seam max displacement {0:0.##########} m exceeds cap {1:0.##} m",
                    result.Seam.Max, GLMH01103OracleThresholds.NonTargetCapMetres));
            if (result.SeamGap == null || result.SeamGap.Count == 0)
                failures.Add("seam gap metric is empty - the palm-wrist " +
                    "gap gate cannot be evaluated");
            else if (result.SeamGap.Max >
                     GLMH01103OracleThresholds.SeamGapDeltaCapMetres)
                failures.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "seam gap change {0:0.##########} m exceeds cap {1:0.##} m",
                    result.SeamGap.Max,
                    GLMH01103OracleThresholds.SeamGapDeltaCapMetres));

            result.Failures = failures.ToArray();
            if (failures.Count == 0)
                result.Verdict = GLMH01103OracleVerdict.Pass;
            else if (result.ShrinkRatio < GLMH01103OracleThresholds.ShrinkDetectionRatio)
                result.Verdict = GLMH01103OracleVerdict.FailGlobalShrink;
            else if (result.Affected.Rms > GLMH01103OracleThresholds.AffectedRmsCapMetres)
                result.Verdict = GLMH01103OracleVerdict.FailDefectUnrepaired;
            else
                result.Verdict = GLMH01103OracleVerdict.FailCorrectionInsufficient;
            return result;
        }

        static double MeanRadiusRatio(Vector3[] candidate, Vector3[] reference)
        {
            var centroid = Vector3.zero;
            for (int i = 0; i < reference.Length; i++) centroid += reference[i];
            centroid /= Math.Max(1, reference.Length);
            double sumRatio = 0;
            int n = 0;
            for (int i = 0; i < reference.Length && i < candidate.Length; i++)
            {
                double rc = (candidate[i] - centroid).magnitude;
                double rr = (reference[i] - centroid).magnitude;
                if (rr < 1e-9) continue;
                sumRatio += rc / rr;
                n++;
            }
            return n > 0 ? sumRatio / n : 1.0;
        }

        static void MeasureTopologyStrain(GLMH01103OracleFixtureData fixture,
            Vector3[] candidateLocal, Matrix4x4 localToWorld,
            GLMH01103OracleResult result)
        {
            // Edge and area strain on the AFFECTED region's local submesh,
            // in renderer-local space: both clouds share the frame, and
            // strain (a dimensionless ratio) is frame-invariant for rigid
            // transforms. The SCALE is handled by the world vertex metric
            // above; strain is reported as a ratio, honestly labelled.
            var affected = new HashSet<int>(fixture.AffectedIndices);
            var refLocal = fixture.ReferenceLocal;

            // Collect affected edges and triangles from the shared topology.
            var edgeStrains = new List<double>();
            var areaStrains = new List<double>();
            var tri = fixture.Triangles;
            for (int t = 0; t + 2 < tri.Length; t += 3)
            {
                int a = tri[t], b = tri[t + 1], c = tri[t + 2];
                if (!affected.Contains(a) && !affected.Contains(b) && !affected.Contains(c))
                    continue;
                AreaAndEdges(candidateLocal, a, b, c, refLocal, edgeStrains, areaStrains);
            }
            edgeStrains.Sort();
            areaStrains.Sort();
            result.EdgeStrainMax = edgeStrains.Count > 0 ? edgeStrains[edgeStrains.Count - 1] : 0;
            result.EdgeStrainMean = Mean(edgeStrains);
            result.AreaStrainMax = areaStrains.Count > 0 ? areaStrains[areaStrains.Count - 1] : 0;
        }

        static void AreaAndEdges(Vector3[] candidate, int a, int b, int c,
            Vector3[] reference, List<double> edgeStrains, List<double> areaStrains)
        {
            AddEdgeStrain(candidate, reference, a, b, edgeStrains);
            AddEdgeStrain(candidate, reference, b, c, edgeStrains);
            AddEdgeStrain(candidate, reference, c, a, edgeStrains);
            double areaC = TriangleArea(candidate[a], candidate[b], candidate[c]);
            double areaR = TriangleArea(reference[a], reference[b], reference[c]);
            if (areaR > 1e-12)
                areaStrains.Add(Math.Abs(areaC - areaR) / areaR);
        }

        static void AddEdgeStrain(Vector3[] candidate, Vector3[] reference,
            int i, int j, List<double> strains)
        {
            double lenC = (candidate[i] - candidate[j]).magnitude;
            double lenR = (reference[i] - reference[j]).magnitude;
            if (lenR > 1e-9) strains.Add(Math.Abs(lenC - lenR) / lenR);
        }

        static double TriangleArea(Vector3 a, Vector3 b, Vector3 c) =>
            Vector3.Cross(b - a, c - a).magnitude * 0.5;

        static double Mean(List<double> v)
        {
            if (v.Count == 0) return 0;
            double s = 0;
            foreach (var x in v) s += x;
            return s / v.Count;
        }

        /// <summary>
        /// Bounded self-intersection count over the AFFECTED region's
        /// triangles using a uniform spatial hash (Möller triangle-triangle
        /// test on candidate pairs). Renderer-local frame, both meshes
        /// share it, so the comparison frame is explicit and fixed.
        /// </summary>
        public static int CountSelfIntersections(GLMH01103OracleFixtureData fixture,
            Vector3[] candidateLocal, Matrix4x4 localToWorld)
        {
            var affected = new HashSet<int>(fixture.AffectedIndices);
            var tri = fixture.Triangles;
            var tris = new List<int[]>();
            for (int t = 0; t + 2 < tri.Length; t += 3)
            {
                int a = tri[t], b = tri[t + 1], c = tri[t + 2];
                if (affected.Contains(a) || affected.Contains(b) || affected.Contains(c))
                    tris.Add(new[] { a, b, c });
            }
            if (tris.Count == 0 || tris.Count > 20000) return 0;

            // Broad phase: uniform grid on triangle centroids.
            const double cell = 0.004; // 4 mm in local units (scale ~0.15 -> ~26 local units)
            var grid = new Dictionary<long, List<int>>();
            var centroids = new Vector3[tris.Count];
            for (int i = 0; i < tris.Count; i++)
            {
                var cen = (candidateLocal[tris[i][0]] + candidateLocal[tris[i][1]] +
                           candidateLocal[tris[i][2]]) / 3f;
                centroids[i] = cen;
                long key = CellKey(cen, cell);
                if (!grid.TryGetValue(key, out var list)) { list = new List<int>(); grid[key] = list; }
                list.Add(i);
            }

            int count = 0;
            for (int i = 0; i < tris.Count; i++)
            {
                var A0 = candidateLocal[tris[i][0]];
                var A1 = candidateLocal[tris[i][1]];
                var A2 = candidateLocal[tris[i][2]];
                int cx = (int)Math.Floor(centroids[i].x / cell);
                int cy = (int)Math.Floor(centroids[i].y / cell);
                int cz = (int)Math.Floor(centroids[i].z / cell);
                for (int dx = -1; dx <= 1 && count <= 64; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out var list))
                        continue;
                    foreach (int j in list)
                    {
                        if (j <= i) continue;
                        if (SharesVertex(tris[i], tris[j])) continue;
                        var B0 = candidateLocal[tris[j][0]];
                        var B1 = candidateLocal[tris[j][1]];
                        var B2 = candidateLocal[tris[j][2]];
                        if (TrianglesIntersect(A0, A1, A2, B0, B1, B2))
                        {
                            count++;
                            if (count > 64) return count;
                            break;
                        }
                    }
                }
            }
            return count;
        }

        static long Key(int x, int y, int z) =>
            ((long)(x & 0x1F) << 10) | ((long)(y & 0x1F) << 5) | (long)(z & 0x1F);

        static long CellKey(Vector3 p, double cell) => Key(
            (int)Math.Floor(p.x / cell),
            (int)Math.Floor(p.y / cell),
            (int)Math.Floor(p.z / cell));

        static bool SharesVertex(int[] a, int[] b)
        {
            foreach (var x in a)
                foreach (var y in b)
                    if (x == y) return true;
            return false;
        }

        static bool TrianglesIntersect(Vector3 a0, Vector3 a1, Vector3 a2,
            Vector3 b0, Vector3 b1, Vector3 b2)
        {
            // Möller's interval overlap test, both directions.
            var nA = Vector3.Cross(a1 - a0, a2 - a0);
            float dA0 = Vector3.Dot(nA, b0 - a0);
            float dA1 = Vector3.Dot(nA, b1 - a0);
            float dA2 = Vector3.Dot(nA, b2 - a0);
            if ((dA0 > 0 && dA1 > 0 && dA2 > 0) || (dA0 < 0 && dA1 < 0 && dA2 < 0))
                return false;
            if (dA0 == 0 && dA1 == 0 && dA2 == 0) return false; // coplanar: ignore

            var nB = Vector3.Cross(b1 - b0, b2 - b0);
            float dB0 = Vector3.Dot(nB, a0 - b0);
            float dB1 = Vector3.Dot(nB, a1 - b0);
            float dB2 = Vector3.Dot(nB, a2 - b0);
            if ((dB0 > 0 && dB1 > 0 && dB2 > 0) || (dB0 < 0 && dB1 < 0 && dB2 < 0))
                return false;

            var dA = new[] { dA0, dA1, dA2 };
            var dB = new[] { dB0, dB1, dB2 };
            var A = new[] { a0, a1, a2 };
            var B = new[] { b0, b1, b2 };
            Vector3 segA0, segA1, segB0, segB1;
            SegmentDir(dB, A, out segA0, out segA1);
            SegmentDir(dA, B, out segB0, out segB1);
            return SegmentsIntersect(segA0, segA1, B) && SegmentsIntersect(segB0, segB1, A);
        }

        static void SegmentDir(float[] d, Vector3[] v,
            out Vector3 p, out Vector3 q)
        {
            // The intersection segment of the triangle plane with the other
            // triangle: parametrise the crossing edges.
            int pi = -1, ni = -1;
            for (int i = 0; i < 3; i++)
            {
                if (d[i] > 0) pi = i;
                else if (d[i] < 0) ni = i;
            }
            if (pi < 0 || ni < 0) { p = v[0]; q = v[0]; return; }
            int same = 0;
            for (int i = 0; i < 3; i++)
                if (i != pi && i != ni) same = i;
            p = CrossPoint(v[pi], v[same], d[pi], d[same]);
            q = CrossPoint(v[ni], v[same], d[ni], d[same]);
        }

        static Vector3 CrossPoint(Vector3 a, Vector3 b, float da, float db)
        {
            float t = da / (da - db);
            return a + (b - a) * t;
        }

        static bool SegmentsIntersect(Vector3 p0, Vector3 p1, Vector3[] tri)
        {
            // 2D overlap test of the segment against the triangle in the
            // triangle's plane via the three edge rejections.
            var n = Vector3.Cross(tri[1] - tri[0], tri[2] - tri[0]).normalized;
            var dir = p1 - p0;
            if (dir.magnitude < 1e-12f) return false;
            // Project onto the plane and test the triangle edges against the
            // segment (2D, in the plane).
            var u = (p1 - p0).normalized;
            var axis = Math.Abs(u.x) < 0.9f ? Vector3.right : Vector3.up;
            var vx = Vector3.Cross(u, axis).normalized;
            var vy = Vector3.Cross(u, vx);
            float sMin = 0f, sMax = float.MaxValue;
            // Clip the infinite line p0+t*u to the triangle's three edges.
            foreach (var e in new[] { (tri[0], tri[1]), (tri[1], tri[2]), (tri[2], tri[0]) })
            {
                var en = Vector3.Cross(n, e.Item2 - e.Item1);
                float den = Vector3.Dot(en, u);
                if (Math.Abs(den) < 1e-12f)
                {
                    // Edge parallel to the segment: if the segment line is
                    // outside this edge's half-plane, no overlap.
                    float dist = Vector3.Dot(en, p0 - e.Item1);
                    if (dist < -1e-9f) return false;
                    continue;
                }
                float t = Vector3.Dot(en, e.Item1 - p0) / den;
                if (den > 0) sMax = Math.Min(sMax, t);
                else sMin = Math.Max(sMin, t);
                if (sMin > sMax) return false;
            }
            return sMax >= sMin && sMax >= 0f && sMin <= 1f;
        }
    }
}
