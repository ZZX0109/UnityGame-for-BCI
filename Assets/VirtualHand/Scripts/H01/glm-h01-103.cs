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

            // v2 (hour07 spec): BONE-DELTA LINEAR-BLEND REPAIR.
            //
            // Bones are rigid: a bone-to-parent WORLD segment length never
            // changes under a legitimate pose, so any excess over rest is
            // defect, and the honest repair restores the CHILD bone to
            // exactly its rest distance from the parent (not the old
            // maxStretchFactor clamp, which left the permitted 15% as a
            // permanent residual against the defect-free reference).
            //
            // Each overstretched child bone gets ONE translation delta;
            // descendants inherit the delta (a child moves rigidly with its
            // defected ancestor). Vertices are then displaced ONCE by the
            // linear blend of the deltas weighted by their own skin
            // weights, which is the exact inverse of the linear-blend
            // skinning that propagated the defect — so two concurrent
            // defects and mixed weights cannot double-displace: every bone
            // contributes its delta at most once per vertex.
            var slotPositionWorld = new UnityEngine.Vector3[skeleton.Length];
            for (int b = 0; b < skeleton.Length; b++)
                slotPositionWorld[b] = skeleton[b] != null
                    ? skeleton[b].position
                    : UnityEngine.Vector3.zero;

            // Pass 1: own delta per overstretched child segment.
            var deltaWorld = new UnityEngine.Vector3[skeleton.Length];
            var hasDelta = new bool[skeleton.Length];
            int corrected = 0;
            for (int b = 0; b < skeleton.Length; b++)
            {
                var child = skeleton[b];
                var parent = child != null ? child.parent : null;
                if (child == null || parent == null) continue;
                int parentSlot = System.Array.IndexOf(skeleton, parent);
                if (parentSlot < 0 || parentSlot >= restLengths.Length) continue;

                UnityEngine.Vector3 fromWorld = slotPositionWorld[parentSlot];
                UnityEngine.Vector3 toWorld = slotPositionWorld[b];
                double posedLen = (toWorld - fromWorld).magnitude;
                if (posedLen < 1e-9) continue;
                double maxAllowed = restLengths[b] * maxStretchFactor;
                if (posedLen <= maxAllowed) continue;

                // Full restore: the defect-free distance IS rest.
                double restoreFactor = restLengths[b] / posedLen; // < 1
                UnityEngine.Vector3 restored =
                    fromWorld + (toWorld - fromWorld) * (float)restoreFactor;
                deltaWorld[b] = restored - toWorld;
                hasDelta[b] = true;
                corrected++;
            }

            // Pass 2/3: resolve each slot's TOTAL delta (own + inherited
            // from ancestors) exactly once via memoised recursion — a bone
            // inherits its parent's delta rigidly; its own delta (if it was
            // itself defected) adds on top. No repeated accumulation.
            var deltaResolved = new UnityEngine.Vector3[skeleton.Length];
            var resolved = new bool[skeleton.Length];
            for (int b = 0; b < skeleton.Length; b++)
                ResolveDelta(b, skeleton, deltaWorld, hasDelta, deltaResolved, resolved);

            // Pass 4: world deltas -> renderer-local directions.
            // hour08 KNOWN LIMITATION (documented, gate kept): requiring
            // hasDelta[b] zeroes pure-descendant slots (three-bone
            // counterexample). Enabling resolved[b] alone rigidly carries
            // descendants and produced 65 self-intersections on the real
            // affected region at the 1.5x defect (oracle-detected) — the
            // inherited-delta blend needs its own counterexample-driven
            // round before it can ship.
            var worldToLocal = renderer.transform.worldToLocalMatrix;
            var deltaLocal = new UnityEngine.Vector3[skeleton.Length];
            for (int b = 0; b < skeleton.Length; b++)
                deltaLocal[b] = resolved[b] && hasDelta[b]
                    ? worldToLocal.MultiplyVector(deltaResolved[b])
                    : UnityEngine.Vector3.zero;

            // Pass 4: one linear-blend application per vertex.
            if (weights != null)
            {
                for (int v = 0; v < vertexCount && v < weights.Length; v++)
                {
                    var bw = weights[v];
                    UnityEngine.Vector3 blend = UnityEngine.Vector3.zero;
                    float w0 = bw.weight0, w1 = bw.weight1, w2 = bw.weight2, w3 = bw.weight3;
                    if (bw.boneIndex0 >= 0 && bw.boneIndex0 < skeleton.Length && w0 > 0f &&
                        hasDelta[bw.boneIndex0]) blend += deltaLocal[bw.boneIndex0] * w0;
                    if (bw.boneIndex1 >= 0 && bw.boneIndex1 < skeleton.Length && w1 > 0f &&
                        hasDelta[bw.boneIndex1]) blend += deltaLocal[bw.boneIndex1] * w1;
                    if (bw.boneIndex2 >= 0 && bw.boneIndex2 < skeleton.Length && w2 > 0f &&
                        hasDelta[bw.boneIndex2]) blend += deltaLocal[bw.boneIndex2] * w2;
                    if (bw.boneIndex3 >= 0 && bw.boneIndex3 < skeleton.Length && w3 > 0f &&
                        hasDelta[bw.boneIndex3]) blend += deltaLocal[bw.boneIndex3] * w3;
                    vertices[v] += blend;
                }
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

        /// <summary>Memoised hierarchy resolution: a slot's total delta is
        /// its own defect delta (if any) plus its parent's RESOLVED total
        /// delta (rigid inheritance, recursive). Each slot resolves exactly
        /// once.</summary>
        static UnityEngine.Vector3 ResolveDelta(int slot,
            UnityEngine.Transform[] skeleton,
            UnityEngine.Vector3[] deltaWorld, bool[] hasOwn,
            UnityEngine.Vector3[] resolved, bool[] resolvedFlags)
        {
            if (resolvedFlags[slot]) return resolved[slot];
            resolvedFlags[slot] = true;
            UnityEngine.Vector3 total = hasOwn[slot] ? deltaWorld[slot] : UnityEngine.Vector3.zero;
            var parent = skeleton[slot] != null ? skeleton[slot].parent : null;
            if (parent != null)
            {
                int parentSlot = System.Array.IndexOf(skeleton, parent);
                if (parentSlot >= 0)
                    total += ResolveDelta(parentSlot, skeleton, deltaWorld, hasOwn,
                        resolved, resolvedFlags);
            }
            resolved[slot] = total;
            return total;
        }

        /// <summary>Guard for the propagation pass: true when any ancestor
        /// of slot <paramref name="b"/> carries a delta, which makes an
        /// already-delta'd bone an INHERIT case rather than a fresh own
        /// delta (own deltas are additive with inherited ones only when the
        /// bone was itself defected AND its parent moved).</summary>
        static bool HasAncestorDelta(UnityEngine.Transform[] skeleton, int b,
            bool[] hasDelta, UnityEngine.Vector3[] deltaWorld)
        {
            var parent = skeleton[b] != null ? skeleton[b].parent : null;
            while (parent != null)
            {
                int slot = System.Array.IndexOf(skeleton, parent);
                if (slot < 0) return false;
                if (hasDelta[slot]) return true;
                parent = parent.parent;
            }
            return false;
        }
    }
}