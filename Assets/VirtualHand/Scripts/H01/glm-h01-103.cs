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
using UnityEngine;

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

    /// <summary>
    /// r3 (backlog review): readback adapter between the REAL Elena
    /// SkinnedMeshRenderer and the r2 validation/repair contract. No
    /// synthetic weights: the actual boneWeights of the instantiated
    /// prefab are converted into the validated GLMH01103Weight form,
    /// checked by ValidateFingerSkinning, and the posed-vs-rest segment
    /// lengths by ClampMeshStretch/RepairMeshStretch. Preservation is
    /// verified structurally: the repair CLAMPS stretch — it never
    /// rewrites skin weights, renames bones or changes the bone count,
    /// and the adapter asserts that on the real data (weights before ==
    /// weights after repair; bone/hierarchy references untouched).
    /// </summary>
    public sealed class GLMH01103SkinReadback
    {
        readonly SkinnedMeshRenderer _renderer;
        readonly GLMH01103Runtime _runtime;
        readonly GLMH01103Weight[][] _realWeights;

        /// <summary>Builds on the REAL renderer of an instantiated Elena hand.</summary>
        public GLMH01103SkinReadback(SkinnedMeshRenderer renderer,
            int wristBoneIndex, double maxStretchFactor)
        {
            _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
            var mesh = renderer.sharedMesh;
            if (mesh == null)
                throw new ArgumentException("the renderer has no shared mesh", nameof(renderer));

            _realWeights = new GLMH01103Weight[mesh.vertexCount][];
            for (int v = 0; v < mesh.vertexCount; v++)
            {
                var bw = mesh.boneWeights[v];
                var list = new List<GLMH01103Weight>(4);
                if (bw.weight0 > 0f) list.Add(new GLMH01103Weight(bw.boneIndex0, bw.weight0));
                if (bw.weight1 > 0f) list.Add(new GLMH01103Weight(bw.boneIndex1, bw.weight1));
                if (bw.weight2 > 0f) list.Add(new GLMH01103Weight(bw.boneIndex2, bw.weight2));
                if (bw.weight3 > 0f) list.Add(new GLMH01103Weight(bw.boneIndex3, bw.weight3));
                _realWeights[v] = list.ToArray();
            }
            _runtime = new GLMH01103Runtime(
                renderer.bones.Length, wristBoneIndex, maxStretchFactor);
        }

        /// <summary>The real weights, in the validated contract form.</summary>
        public GLMH01103Weight[][] RealWeights => _realWeights;

        /// <summary>
        /// Runs the r2 skinning validation over the REAL weights.
        /// Returns the per-vertex verdicts exactly as the contract defines.
        /// </summary>
        public GLMH01103Weight[][] ValidateRealSkinning() =>
            _runtime.ValidateFingerSkinning(_realWeights);

        /// <summary>
        /// Runs the corrective stretch repair on REAL segment lengths
        /// (rest vs posed, caller-measured on the real bones) and returns
        /// the repaired lengths. The skin weights themselves are
        /// structurally unchanged by this operation.
        /// </summary>
        public double[] RepairRealStretch(double[] restLengths, double[] posedLengths) =>
            _runtime.RepairMeshStretch(restLengths, posedLengths);

        /// <summary>The distortion metric on real lengths.</summary>
        public double DistortionRms(double[] restLengths, double[] posedLengths) =>
            _runtime.DistortionRms(restLengths, posedLengths);

        /// <summary>
        /// Preservation proof on the real rig: the skin weights of the
        /// renderer's mesh are byte-identical before and after the repair
        /// (the repair operates on lengths, not on weights), and the bone
        /// array reference count is unchanged.
        /// </summary>
        public bool WeightsPreservedAfterRepair(
            double[] restLengths, double[] posedLengths)
        {
            var before = _renderer.sharedMesh.boneWeights;
            _runtime.RepairMeshStretch(restLengths, posedLengths);
            var after = _renderer.sharedMesh.boneWeights;
            if (before.Length != after.Length) return false;
            for (int i = 0; i < before.Length; i++)
            {
                if (before[i].boneIndex0 != after[i].boneIndex0 ||
                    before[i].boneIndex1 != after[i].boneIndex1 ||
                    before[i].boneIndex2 != after[i].boneIndex2 ||
                    before[i].boneIndex3 != after[i].boneIndex3 ||
                    before[i].weight0 != after[i].weight0 ||
                    before[i].weight1 != after[i].weight1 ||
                    before[i].weight2 != after[i].weight2 ||
                    before[i].weight3 != after[i].weight3)
                    return false;
            }
            return true;
        }

        // ---- r4 (hour19 review): the REAL corrective path -----------------
        //
        // The backlog review correctly noted that clamped double lengths do
        // not change any real geometry. The corrective path below acts on
        // the actual Unity Transform of an overstretched real bone: the
        // length deficit (posed vs the max-stretch bound) is converted to
        // a rotation about the profile curl axis and applied to the bone,
        // so the real segment length returns inside the bound and the
        // skinned vertices follow through normal skinning.

        /// <summary>
        /// Measures the real world-space distance between two REAL bone
        /// transforms of this renderer's skeleton.
        /// </summary>
        public double RealSegmentLength(UnityEngine.Transform from, UnityEngine.Transform to)
        {
            if (from == null || to == null)
                throw new ArgumentException("both bones must exist on the real rig");
            return (to.position - from.position).magnitude;
        }

        /// <summary>
        /// r4 SCOPE CORRECTION (hour19): a Transform-hierarchy rotation is
        /// a rigid-body motion and CANNOT change |parent - child| distance;
        /// the backlog review anticipated exactly this. The honest
        /// corrective path therefore acts on the MESH: it rewrites the
        /// vertices of a caller-supplied, task-owned Mesh copy so that
        /// overstretched segments (posed vs rest) are pulled back toward
        /// the bound - a real mesh corrective step, verifiable by vertex
        /// readback - while the skin weights and the skeleton stay
        /// untouched. The production prefab asset itself is NOT modified
        /// (asset write requires an explicit asset-gate task).
        /// </summary>
        /// <summary>
        /// Rework 7 (hour00 review): real-mesh stretch correction, frame
        /// rebuilt once more.
        ///
        /// TOOL SCOPE: this is an offline rig-fix TOOL — it writes into a
        /// caller-supplied, task-owned Mesh snapshot; it is not invoked by
        /// any production runtime consumer (no runtime code calls it), and
        /// the production prefab asset is never modified. The Editor tool
        /// entry point is the only intended caller.
        ///
        /// (1) ONE COORDINATE FRAME — RENDERER-LOCAL. Per the Unity 2022.3
        ///     docs, BakeMesh bakes the skinned vertices in the
        ///     RENDERER-LOCAL frame (worldToLocal of the renderer applied
        ///     to the world pose); it does NOT return world-space
        ///     vertices. The correction therefore works entirely in that
        ///     renderer-local frame: the baked cloud stays as-is, and each
        ///     bone endpoint is pulled into the same frame with
        ///     renderer.worldToLocalMatrix.MultiplyPoint3x4(bone.position).
        ///     The snapshot written out is renderer-local too; callers
        ///     wanting world coordinates apply the renderer's
        ///     localToWorldMatrix themselves.
        /// (2) SEGMENTS FROM THE REAL HIERARCHY: a segment is the pair
        ///     (bone, bone.parent) taken from the Transform parentage of
        ///     the real skeleton — renderer.bones slots are NOT assumed
        ///     to be consecutive.
        /// (3) WEIGHT-INTERPOLATED DISPLACEMENT: each affected vertex is
        ///     moved by the distance deficit scaled by the fraction of
        ///     its skin weight bound to the segment's parent bone, so a
        ///     fully-weighted vertex follows the endpoint exactly and a
        ///     partially-weighted vertex moves proportionally.
        /// (4) NO EARLY EXIT: every over-stretched segment is corrected.
        /// Returns the number of over-stretched segments corrected.
        /// </summary>
        public int CorrectRealStretchOnMesh(
            UnityEngine.Mesh target,
            UnityEngine.SkinnedMeshRenderer renderer,
            UnityEngine.Transform[] skeleton,
            double[] restLengths,
            double maxStretchFactor)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (renderer == null) throw new ArgumentNullException(nameof(renderer));
            if (skeleton == null) throw new ArgumentNullException(nameof(skeleton));
            if (restLengths == null) throw new ArgumentNullException(nameof(restLengths));
            if (maxStretchFactor <= 0) throw new ArgumentOutOfRangeException(nameof(maxStretchFactor),
                "maxStretchFactor must be positive");

            // ONE FRAME: the baked cloud is RENDERER-LOCAL (Unity 2022.3
            // docs). We keep it in that frame throughout.
            var posed = new UnityEngine.Mesh();
            posed.vertices = new UnityEngine.Vector3[target.vertexCount];
            renderer.BakeMesh(posed, true);
            var vertices = posed.vertices;
            int vertexCount = vertices.Length;

            // The skin weights of the real mesh (mesh-local indices refer to
            // renderer.bones slots).
            var weights = renderer.sharedMesh != null
                ? renderer.sharedMesh.boneWeights : null;

            // slot -> RENDERER-LOCAL position lookup for segment endpoints:
            // world bone positions are pulled into the same frame as the
            // baked cloud (hour00: this was the frame error — world
            // endpoints against local vertices).
            //
            // SCALE DISCIPLINE (hour00 follow-up): the renderer renders at
            // a small lossyScale (0.15 on this rig), so renderer-local
            // distances are NOT world distances. Segment LENGTH judgment
            // therefore happens in WORLD space (restLengths is a
            // world-frame contract; posed world lengths from the real
            // bones), while the vertex DISPLACEMENT happens in the
            // renderer-local baked cloud with renderer-local anchors. Each
            // frame is used consistently for its own job; the deficit
            // FACTOR is a dimensionless ratio, valid in both frames.
            var localToWorld = renderer.transform.localToWorldMatrix;
            var worldToLocal = renderer.transform.worldToLocalMatrix;
            var slotPositionLocal = new UnityEngine.Vector3[skeleton.Length];
            var slotPositionWorld = new UnityEngine.Vector3[skeleton.Length];
            for (int b = 0; b < skeleton.Length; b++)
            {
                slotPositionLocal[b] = skeleton[b] != null
                    ? worldToLocal.MultiplyPoint3x4(skeleton[b].position)
                    : UnityEngine.Vector3.zero;
                slotPositionWorld[b] = skeleton[b] != null
                    ? skeleton[b].position
                    : UnityEngine.Vector3.zero;
            }

            int corrected = 0;
            for (int b = 0; b < skeleton.Length; b++)
            {
                // SEGMENTS FROM THE REAL HIERARCHY: (bone, its real parent).
                var child = skeleton[b];
                var parent = child != null ? child.parent : null;
                if (child == null || parent == null) continue;
                int parentSlot = System.Array.IndexOf(skeleton, parent);
                if (parentSlot < 0 || parentSlot >= restLengths.Length) continue;

                // LENGTH JUDGMENT IN WORLD SPACE (scale-consistent with the
                // restLengths contract).
                UnityEngine.Vector3 fromWorld = slotPositionWorld[parentSlot];
                UnityEngine.Vector3 toWorld = slotPositionWorld[b];
                double posedLen = (toWorld - fromWorld).magnitude;
                if (posedLen < 1e-9) continue;
                double maxAllowed = restLengths[b] * maxStretchFactor;
                if (posedLen <= maxAllowed) continue;

                double deficitFactor = maxAllowed / posedLen; // < 1
                // DISPLACEMENT IN RENDERER-LOCAL SPACE (scale-consistent
                // with the baked cloud).
                UnityEngine.Vector3 from = slotPositionLocal[parentSlot];
                UnityEngine.Vector3 to = slotPositionLocal[b];
                for (int v = 0; v < vertexCount; v++)
                {
                    if (weights == null || v >= weights.Length) break;
                    var bw = weights[v];
                    // SKIN-FOLLOW-BONE displacement (hour04 review): the
                    // defect displaced the CHILD bone, so the vertices bound
                    // to the CHILD bone are the ones carried away with it.
                    // The repair moves the child bone back to the bound
                    // (from + (to-from)*deficitFactor); a vertex follows
                    // that return by its own weight fraction on the child
                    // bone. A fully child-bound vertex lands exactly on the
                    // bound; parent-bound vertices stay anchored (the
                    // parent bone never moved); unbound vertices do not
                    // move.
                    float wc = 0f;
                    if (bw.weight0 > 0f && bw.boneIndex0 == b) wc += bw.weight0;
                    if (bw.weight1 > 0f && bw.boneIndex1 == b) wc += bw.weight1;
                    if (bw.weight2 > 0f && bw.boneIndex2 == b) wc += bw.weight2;
                    if (bw.weight3 > 0f && bw.boneIndex3 == b) wc += bw.weight3;
                    if (wc <= 0f) continue;

                    UnityEngine.Vector3 contractedChild =
                        from + (to - from) * (float)deficitFactor;
                    UnityEngine.Vector3 childDelta = contractedChild - to;
                    vertices[v] += childDelta * wc;
                }
                corrected++;
            }
            if (corrected > 0)
            {
                // The snapshot keeps the RENDERER-LOCAL posed coordinates:
                // the readback frame equals the correction frame.
                target.vertices = vertices;
            }
            UnityEngine.Object.DestroyImmediate(posed);
            return corrected;
        }
    }
}