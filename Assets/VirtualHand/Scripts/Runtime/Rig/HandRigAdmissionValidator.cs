using System;
using UnityEngine;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Rig
{
    /// <summary>
    /// GLM-H01-021: one bone of a rig under admission review. Parent is by
    /// name; a null parent marks the rig root. Axis and weight data feed the
    /// axis and skin-weight gates.
    /// </summary>
    public sealed class RigBone
    {
        public string Name { get; }
        public string Parent { get; }
        public UnityEngine.Vector3 AxisX { get; }
        public UnityEngine.Vector3 AxisY { get; }
        public UnityEngine.Vector3 AxisZ { get; }
        public float BoneLength { get; }
        public float SkinWeightSum { get; }
        public bool MirroredFromLeft { get; }

        public RigBone(
            string name, string parent,
            UnityEngine.Vector3 axisX, UnityEngine.Vector3 axisY, UnityEngine.Vector3 axisZ,
            float boneLength, float skinWeightSum, bool mirroredFromLeft)
        {
            Name = name;
            Parent = parent;
            AxisX = axisX;
            AxisY = axisY;
            AxisZ = axisZ;
            BoneLength = boneLength;
            SkinWeightSum = skinWeightSum;
            MirroredFromLeft = mirroredFromLeft;
        }
    }

    /// <summary>
    /// Typed admission result: Accepted or refused with a code and the exact
    /// offending bone (bone-length drift reports the delta, not a vague fail).
    /// </summary>
    public sealed class HandRigValidationResult
    {
        public bool Accepted { get; }
        public string Code { get; }
        public string Bone { get; }
        public string Detail { get; }

        public HandRigValidationResult(bool accepted, string code, string bone, string detail)
        {
            Accepted = accepted;
            Code = code;
            Bone = bone;
            Detail = detail;
        }
    }

    /// <summary>
    /// Admission validator for a 26-joint hand chain: topology (complete,
    /// acyclic, rooted, no orphans), axis orthonormality, skin-weight sums
    /// and handedness (mirror consistency). Pure static checks over the
    /// declared rig description; no scene or XR dependency.
    ///
    /// The joint name set and parent topology mirror the frozen H18 joint
    /// graph (Wrist root, Palm under Wrist, three finger chains of 4 plus
    /// thumb chain of 4 rooted on Palm/Metacarpal per official layout).
    /// </summary>
    public static class HandRigAdmissionValidator
    {
        public const int RealJointCount = 26;

        private static readonly string[] JointNames =
        {
            "Wrist", "Palm",
            "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip",
            "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip",
            "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip",
            "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip",
            "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip",
        };

        private static readonly string[] OfficialNames =
        {
            null, "Wrist", "Palm",
            "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip",
            "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip",
            "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip",
            "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip",
            "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip",
        };

        private static readonly int?[] OfficialParents =
        {
            null, null, 1, 2, 3, 4, 5, 2, 7, 8, 9, 10, 2, 12, 13, 14, 15,
            2, 17, 18, 19, 20, 2, 22, 23, 24, 25,
        };

        /// <summary>
        /// Validate a rig for one hand. <paramref name="isLeft"/> selects the
        /// handedness gate: for the right hand every MirroredFromLeft bone
        /// must declare a reflection-consistent axis triple (determinant -1
        /// handled by the rig itself; here only the declared flag plus axis
        /// handedness cross product are checked).
        /// </summary>
        public static HandRigValidationResult Validate(IReadOnlyList<RigBone> bones, bool isLeft)
        {
            if (bones == null || bones.Count != RealJointCount)
                return Fail("COUNT", null, $"expected exactly {RealJointCount} bones, got {bones?.Count ?? 0}");

            var byName = new Dictionary<string, RigBone>(StringComparer.Ordinal);
            var parentById = new Dictionary<int, int?>();

            foreach (var bone in bones)
            {
                if (string.IsNullOrEmpty(bone?.Name) || byName.ContainsKey(bone.Name))
                    return Fail("NAME", bone?.Name, "null, empty or duplicate bone name");
                if (Array.IndexOf(JointNames, bone.Name) < 0)
                    return Fail("NAME", bone.Name, "not an official joint name");
                byName[bone.Name] = bone;
            }

            if (byName.Count != RealJointCount)
                return Fail("COUNT", null, "name set incomplete after dedupe");

            // parent graph + orphan detection: structure first (root, orphan),
            // contradiction with the frozen graph LAST so a reparented graph
            // (e.g. a deliberate cycle) is still traversable and reported as
            // CYCLE rather than being short-circuited by TOPOLOGY.
            foreach (var bone in bones)
            {
                int id = Array.IndexOf(JointNames, bone.Name) + 1;
                if (bone.Parent == null)
                {
                    if (bone.Name != "Wrist")
                        return Fail("ROOT", bone.Name, "only Wrist may be the root");
                    parentById[id] = null;
                    continue;
                }
                if (!byName.ContainsKey(bone.Parent))
                    return Fail("ORPHAN", bone.Name, $"parent {bone.Parent} not in rig");
                int parentId = Array.IndexOf(JointNames, bone.Parent) + 1;
                parentById[id] = parentId;
            }

            // cycle detection (walk each chain) BEFORE the frozen-graph
            // contradiction gate: a cycle must be reported as CYCLE exactly.
            foreach (var start in parentById.Keys)
            {
                var seen = new HashSet<int>();
                var current = start;
                while (current != 0 && parentById.TryGetValue(current, out var next) && next != null)
                {
                    if (!seen.Add(current)) return Fail("CYCLE", JointNames[current - 1], "parent cycle");
                    current = next.Value;
                }
            }

            if (!parentById.ContainsKey(1) || parentById[1] != null)
                return Fail("ROOT", "Wrist", "Wrist must exist with a null parent");

            // frozen-graph contradiction gate, after cycle detection
            foreach (var bone in bones)
            {
                int id = Array.IndexOf(JointNames, bone.Name) + 1;
                if (bone.Parent == null) continue;
                int parentId = Array.IndexOf(JointNames, bone.Parent) + 1;
                var expectedParent = OfficialParents[id];
                if (expectedParent == null || parentId != expectedParent.Value)
                    return Fail("TOPOLOGY", bone.Name,
                        $"parent {bone.Parent} contradicts the frozen graph (expected {(expectedParent == null ? "null" : JointNames[expectedParent.Value - 1])})");
            }

            // per-bone axis, length and weight gates
            foreach (var bone in bones)
            {
                // finite-only gate: NaN/Infinity must not slip through any
                // comparison chain
                if (!IsFinite(bone.BoneLength) || !IsFinite(bone.SkinWeightSum)
                    || !IsFiniteVector(bone.AxisX) || !IsFiniteVector(bone.AxisY)
                    || !IsFiniteVector(bone.AxisZ))
                    return Fail("NON_FINITE", bone.Name,
                        "bone length, weight sum and axis components must all be finite");

                if (!IsOrthonormal(bone.AxisX, bone.AxisY, bone.AxisZ))
                    return Fail("AXIS", bone.Name, "axis triple not orthonormal");

                if (bone.BoneLength <= 0f)
                    return Fail("ZERO_BONE", bone.Name,
                        $"zero-length bone ({bone.BoneLength:0.000})");

                if (Math.Abs(bone.SkinWeightSum - 1f) > 0.01f)
                    return Fail("WEIGHTS", bone.Name,
                        $"skin weight sum {bone.SkinWeightSum:0.000} not normalized to 1");

                // handedness: reflection proof, not a world-axis heuristic.
                // The declared axis frame must have the handedness the rig
                // claims: left rig = right-handed axes (det +1), right rig
                // mirrored from the left = left-handed axes (det -1).
                float det = Determinant(bone.AxisX, bone.AxisY, bone.AxisZ);
                bool axisFrameIsRightHanded = det > 0f;
                if (!isLeft && bone.MirroredFromLeft && axisFrameIsRightHanded)
                    return Fail("MIRROR", bone.Name,
                        $"mirrored-from-left bone on a right rig must declare a reflected (det=-1) axis frame; determinant {det:0.000}");
                if (isLeft && !bone.MirroredFromLeft && !axisFrameIsRightHanded)
                    return Fail("MIRROR", bone.Name,
                        $"native left-hand bone must declare a right-handed (det=+1) axis frame; determinant {det:0.000}");
            }

            return new HandRigValidationResult(true, "OK", null, null);
        }

        /// <summary>
        /// Per-vertex skin influence validation: every vertex must carry
        /// influences that are finite, positive and sum to 1 (+- tolerance),
        /// and every referenced bone must exist in the rig. This is the gate
        /// the per-bone SkinWeightSum declaration cannot prove by itself.
        /// </summary>
        public static HandRigValidationResult ValidateVertexInfluences(
            IReadOnlyList<RigBone> bones,
            IReadOnlyList<(string BoneName, float Weight)[]> vertexInfluences,
            float tolerance = 0.01f)
        {
            if (bones == null || vertexInfluences == null)
                return Fail("VERTEX", null, "rig and vertex influences are required");
            var known = new HashSet<string>();
            foreach (var b in bones) known.Add(b.Name);

            for (int v = 0; v < vertexInfluences.Count; v++)
            {
                if (vertexInfluences[v] == null)
                    return Fail("VERTEX", null, $"vertex {v}: influence array is null");
                float sum = 0f;
                foreach (var (boneName, weight) in vertexInfluences[v])
                {
                    if (!known.Contains(boneName))
                        return Fail("VERTEX", boneName, $"vertex {v}: unknown bone");
                    if (!IsFinite(weight) || weight < 0f)
                        return Fail("VERTEX", boneName,
                            $"vertex {v}: influence weights must be finite and non-negative");
                    sum += weight;
                }
                if (Math.Abs(sum - 1f) > tolerance)
                    return Fail("VERTEX", null,
                        $"vertex {v}: influence sum {sum:0.000} not normalized to 1");
            }
            return new HandRigValidationResult(true, "OK", null, null);
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool IsFiniteVector(UnityEngine.Vector3 v)
            => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        private static float Determinant(Vector3 x, Vector3 y, Vector3 z)
            => x.x * (y.y * z.z - y.z * z.y)
               - y.x * (x.y * z.z - x.z * z.y)
               + z.x * (x.y * z.y - y.y * x.z);

        /// <summary>
        /// Bone-length drift report between a rig and its reference: returns
        /// the exact per-bone delta for the worst offender (exact reporting,
        /// not a vague fail).
        /// </summary>
        public static HandRigValidationResult CheckBoneLengthDrift(
            IReadOnlyList<RigBone> rig, IReadOnlyList<RigBone> reference, float tolerance)
        {
            if (reference == null || rig == null || rig.Count != reference.Count)
                return Fail("DRIFT", null, "rig and reference counts differ");
            float worst = 0f;
            string worstName = null;
            float worstDelta = 0f;
            for (int i = 0; i < rig.Count; i++)
            {
                if (rig[i].Name != reference[i].Name)
                    return Fail("DRIFT", rig[i].Name, "name order mismatch vs reference");
                float delta = Math.Abs(rig[i].BoneLength - reference[i].BoneLength);
                if (delta > worst)
                {
                    worst = delta;
                    worstName = rig[i].Name;
                    worstDelta = delta;
                }
            }
            return worst <= tolerance
                ? new HandRigValidationResult(true, "OK", null, null)
                : Fail("DRIFT", worstName, $"bone-length drift {worstDelta:0.0000} exceeds tolerance {tolerance:0.0000}");
        }

        private static bool IsOrthonormal(UnityEngine.Vector3 x, UnityEngine.Vector3 y, UnityEngine.Vector3 z)
        {
            const float eps = 1e-3f;
            if (Math.Abs(x.magnitude - 1f) > eps || Math.Abs(y.magnitude - 1f) > eps || Math.Abs(z.magnitude - 1f) > eps)
                return false;
            if (Math.Abs(UnityEngine.Vector3.Dot(x, y)) > eps) return false;
            if (Math.Abs(UnityEngine.Vector3.Dot(x, z)) > eps) return false;
            if (Math.Abs(UnityEngine.Vector3.Dot(y, z)) > eps) return false;
            return true;
        }

        private static HandRigValidationResult Fail(string code, string bone, string detail)
            => new HandRigValidationResult(false, code, bone, detail);
    }
}
