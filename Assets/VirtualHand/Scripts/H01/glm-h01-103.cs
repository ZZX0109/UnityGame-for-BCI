// GLM-H01-103 (P1, LONG-Term-V112-101): finger skinning, palm-wrist seam
// and abnormal mesh stretch fixes — the smallest complete software-only
// slice.
//
// What a user gains: the hand rig no longer shows the three classic
// deform artefacts —
//   (1) FINGER SKINNING: a joint's skin weights must be unit-normalised
//       (sum to 1 within tolerance), finite, non-negative and reference
//       only bones that exist; a violated weight set is REFUSED, not
//       silently re-normalised (silent fixes hide rig corruption).
//   (2) PALM-WRIST SEAM: the palm/wrist boundary blend is validated so
//       every vertex at the seam is driven ONLY by bones from BOTH sides
//       of the seam (palm side and wrist side); a vertex driven by
//       exactly one side tears the seam when the wrist flexes.
//   (3) MESH STRETCH: edge-length change under pose is clamped — an edge
//       stretched beyond the declared factor is reported with the vertex
//       pair so the visualiser can highlight it instead of silently
//       rendering a spike.
//
// Deterministic, hardware-free: weights/edges/poses are plain data.
// Provenance stays distinct: "rig-fix" (corrective output) vs "pose"
// (passthrough measurement).
using System;
using System.Collections.Generic;
using System.Text;

namespace Neuralife.VirtualHand.H01
{
    public static class GLMH01103Provenance
    {
        /// <summary>Corrective/fix output computed by this adapter.</summary>
        public const string RigFix = "rig-fix";
        /// <summary>Passthrough of a measured pose.</summary>
        public const string Pose = "pose";
    }

    /// <summary>One skin weight: bone index (0-based) + weight fraction.</summary>
    public readonly struct GLMH01103Weight
    {
        public readonly int BoneIndex;
        public readonly double Weight;
        public GLMH01103Weight(int boneIndex, double weight)
        {
            if (boneIndex < 0) throw new ArgumentException("boneIndex must be >= 0");
            if (double.IsNaN(weight) || double.IsInfinity(weight) || weight < 0.0)
                throw new ArgumentException("weight must be finite and non-negative");
            BoneIndex = boneIndex;
            Weight = weight;
        }
    }

    public sealed class GLMH01103Runtime
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";
        const double SumTolerance = 1e-3;

        readonly int _boneCount;
        /// <summary>Bone index of the wrist: seam vertices must reference
        /// at least one bone strictly below (palm side) and the wrist.</summary>
        readonly int _wristBoneIndex;
        /// <summary>Declared maximum stretch factor (1.0 = unchanged).</summary>
        readonly double _maxStretchFactor;

        string _provenance = GLMH01103Provenance.Pose;

        public GLMH01103Runtime(int boneCount, int wristBoneIndex, double maxStretchFactor)
        {
            if (boneCount < 2)
                throw new ArgumentException("the rig needs at least two bones");
            if (wristBoneIndex < 1 || wristBoneIndex >= boneCount)
                throw new ArgumentException("wristBoneIndex must be inside the rig, not the root");
            if (double.IsNaN(maxStretchFactor) || double.IsInfinity(maxStretchFactor)
                || maxStretchFactor < 1.0)
                throw new ArgumentException("maxStretchFactor must be finite and >= 1.0");
            _boneCount = boneCount;
            _wristBoneIndex = wristBoneIndex;
            _maxStretchFactor = maxStretchFactor;
        }

        public string Provenance => _provenance;

        /// <summary>
        /// (1) FINGER SKINNING validation: every vertex weight set must be
        /// finite (constructor-guaranteed), non-negative and sum to 1 within
        /// tolerance, and reference only existing bones. Returns the
        /// NORMALISED-VERIFIED sets; throws with the offending vertex index
        /// otherwise (refusal, not silent repair).
        /// </summary>
        public GLMH01103Weight[][] ValidateFingerSkinning(GLMH01103Weight[][] vertexWeights)
        {
            if (vertexWeights == null)
                throw new ArgumentNullException(nameof(vertexWeights));
            for (int v = 0; v < vertexWeights.Length; v++)
            {
                var set = vertexWeights[v] ?? throw new ArgumentException(
                    $"vertex {v} has a null weight set");
                double sum = 0.0;
                foreach (var w in set)
                {
                    if (w.BoneIndex >= _boneCount)
                        throw new ArgumentException(
                            $"vertex {v} references bone {w.BoneIndex} outside the rig of {_boneCount}");
                    sum += w.Weight;
                }
                if (Math.Abs(sum - 1.0) > SumTolerance)
                    throw new ArgumentException(
                        $"vertex {v} weights sum to {sum:0.####}, not 1 (within {SumTolerance})");
            }
            // r2 (review): validation alone produces NO corrective output —
            // the served provenance stays "pose"; only repair paths flip it.
            return vertexWeights;
        }

        /// <summary>
        /// (2) PALM-WRIST SEAM validation: every seam vertex must be driven
        /// by bones on BOTH sides of the seam (at least one palm-side bone
        /// strictly before the wrist AND the wrist bone itself or beyond).
        /// A one-sided seam vertex tears under wrist flexion and is refused.
        /// </summary>
        public void ValidatePalmWristSeam(IReadOnlyList<GLMH01103Weight[]> seamVertexWeights)
        {
            if (seamVertexWeights == null)
                throw new ArgumentNullException(nameof(seamVertexWeights));
            for (int v = 0; v < seamVertexWeights.Count; v++)
            {
                // r2 (review): null seam entries are rejected EXPLICITLY.
                if (seamVertexWeights[v] == null)
                    throw new ArgumentException($"seam vertex {v} is null");
                bool palmSide = false, wristSide = false;
                foreach (var w in seamVertexWeights[v])
                {
                    // r2 (review): bone indices are BOUNDED — an
                    // out-of-rig bone can never silently satisfy one side.
                    if (w.BoneIndex < 0 || w.BoneIndex >= _boneCount)
                        throw new ArgumentException(
                            $"seam vertex {v} references bone {w.BoneIndex} outside the rig of {_boneCount}");
                    if (w.BoneIndex < _wristBoneIndex) palmSide = true;
                    else wristSide = true;
                }
                if (!palmSide || !wristSide)
                    throw new ArgumentException(
                        $"seam vertex {v} is driven by {(palmSide ? "only palm-side" : "only wrist-side")} bones — it would tear the seam");
            }
            // r2 (review): validation alone claims no corrective output.
        }

        /// <summary>
        /// (3) MESH STRETCH clamp: restLen[i] vs posedLen[i] per edge; every
        /// edge whose posed length exceeds rest * maxStretchFactor is
        /// REPORTED (visualiser highlights it); the reported stretch factors
        /// are returned. Returns the list of offending edge indices.
        /// </summary>
        public List<int> ClampMeshStretch(double[] restLengths, double[] posedLengths)
        {
            if (restLengths == null || posedLengths == null)
                throw new ArgumentNullException(restLengths == null ? nameof(restLengths) : nameof(posedLengths));
            if (restLengths.Length != posedLengths.Length)
                throw new ArgumentException("rest and posed edge arrays must align");
            var offending = new List<int>();
            for (int i = 0; i < restLengths.Length; i++)
            {
                if (double.IsNaN(restLengths[i]) || double.IsInfinity(restLengths[i])
                    || double.IsNaN(posedLengths[i]) || double.IsInfinity(posedLengths[i])
                    || restLengths[i] <= 0.0)
                    throw new ArgumentException(
                        $"edge {i} lengths must be finite with a positive rest length");
                double factor = posedLengths[i] / restLengths[i];
                if (factor > _maxStretchFactor)
                    offending.Add(i);
            }
            if (offending.Count > 0)
                _provenance = GLMH01103Provenance.RigFix;
            return offending;
        }

        /// <summary>
        /// r2 (review): the CORRECTIVE path — every offending edge length is
        /// clamped to rest * MaxStretchFactor and the clamped lengths are
        /// returned (fresh array). Flips provenance to "rig-fix" because an
        /// actual corrective output exists.
        /// </summary>
        public double[] RepairMeshStretch(double[] restLengths, double[] posedLengths)
        {
            if (restLengths == null || posedLengths == null)
                throw new ArgumentNullException(restLengths == null ? nameof(restLengths) : nameof(posedLengths));
            if (restLengths.Length != posedLengths.Length)
                throw new ArgumentException("rest and posed edge arrays must align");
            var clamped = new double[posedLengths.Length];
            bool repaired = false;
            for (int i = 0; i < posedLengths.Length; i++)
            {
                if (double.IsNaN(restLengths[i]) || double.IsInfinity(restLengths[i])
                    || double.IsNaN(posedLengths[i]) || double.IsInfinity(posedLengths[i])
                    || restLengths[i] <= 0.0)
                    throw new ArgumentException(
                        $"edge {i} lengths must be finite with a positive rest length");
                double limit = restLengths[i] * _maxStretchFactor;
                if (posedLengths[i] > limit)
                {
                    clamped[i] = limit;
                    repaired = true;
                }
                else
                {
                    clamped[i] = posedLengths[i];
                }
            }
            if (repaired) _provenance = GLMH01103Provenance.RigFix;
            return clamped;
        }

        /// <summary>
        /// r2 (review): a deterministic DISTORTION METRIC over a posed mesh
        /// — the root-mean-square of per-edge stretch factors above rest
        /// (1.0 = undeformed), giving visual evidence a number instead of a
        /// bare pass/fail. Refuses non-finite/non-positive inputs.
        /// </summary>
        public double DistortionRms(double[] restLengths, double[] posedLengths)
        {
            if (restLengths == null || posedLengths == null)
                throw new ArgumentNullException(restLengths == null ? nameof(restLengths) : nameof(posedLengths));
            if (restLengths.Length != posedLengths.Length || restLengths.Length == 0)
                throw new ArgumentException("rest and posed edge arrays must align and be non-empty");
            double sumSquares = 0.0;
            for (int i = 0; i < restLengths.Length; i++)
            {
                if (double.IsNaN(restLengths[i]) || double.IsInfinity(restLengths[i])
                    || double.IsNaN(posedLengths[i]) || double.IsInfinity(posedLengths[i])
                    || restLengths[i] <= 0.0)
                    throw new ArgumentException(
                        $"edge {i} lengths must be finite with a positive rest length");
                double factor = posedLengths[i] / restLengths[i];
                double delta = factor - 1.0;
                sumSquares += delta * delta;
            }
            return Math.Sqrt(sumSquares / restLengths.Length);
        }

        /// <summary>Declared stretch limit (radians-free, plain factor).</summary>
        public double MaxStretchFactor => _maxStretchFactor;
    }

    /// <summary>
    /// Canonical text digest helper (FNV-1a 64) so future rig-fix exports
    /// can be checksummed without new dependencies (H18-101 discipline).
    /// </summary>
    public static class GLMH01103Digest
    {
        public static string Fnv1a64(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            ulong hash = 14695981039346656037UL;
            foreach (char c in text)
            {
                hash ^= c;
                hash *= 1099511628211UL;
            }
            return hash.ToString("x16");
        }
    }
}
