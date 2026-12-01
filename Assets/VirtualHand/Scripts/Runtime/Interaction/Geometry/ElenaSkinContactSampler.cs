using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Geometry
{
    /// <summary>
    /// Reads contact candidates from the actual Elena SkinnedMeshRenderer.
    /// Vertex-to-finger membership is derived from the dominant imported skin
    /// weight on the native distal bone; positions/normals are read from a
    /// baked current-pose mesh.  The frozen 20-control array is never used to
    /// infer a contact point.
    ///
    /// TaskController.ContactCalibration already contains task-private skin
    /// fitting code.  This component deliberately uses Unity's BakeMesh API
    /// instead of copying that private hold-fit implementation, and exposes a
    /// reusable read-only sampler for experiment/export consumers.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ElenaSkinContactSampler : MonoBehaviour
    {
        public FingerContactHand hand;
        public HandRigDriver handDriver;
        public SkinnedMeshRenderer skinRenderer;
        public Transform palmReference;

        Mesh _bakedMesh;
        int[] _fingerByVertex;
        Transform[] _tipTransforms = new Transform[5];
        string[] _tipPaths = new string[5];
        bool _resolved;
        string _resolveError;

        public bool IsResolved => _resolved;
        public string ResolveError => _resolveError ?? string.Empty;
        public Transform PalmReference => palmReference;

        [Serializable]
        public struct SkinSample
        {
            public bool Valid;
            public string InvalidReason;
            public FingerContactHand Hand;
            public FingerContactFinger Finger;
            public string TipBonePath;
            public Vector3 HandSurfaceWorldM;
            public Vector3 HandSurfaceNormalWorld;
            public int SourceVertexIndex;
            public GraspGeometryTarget.Projection Surface;
        }

        void Awake()
        {
            TryResolve(out _);
        }

        void OnDestroy()
        {
            if (_bakedMesh == null)
                return;
            if (Application.isPlaying)
                Destroy(_bakedMesh);
            else
                DestroyImmediate(_bakedMesh);
            _bakedMesh = null;
        }

        public bool TryResolve(out string reason)
        {
            reason = string.Empty;
            _resolved = false;
            _resolveError = string.Empty;

            if ((uint)hand > (uint)FingerContactHand.Right)
                return FailResolve("invalid_hand", out reason);
            if (handDriver == null)
                handDriver = GetComponentInChildren<HandRigDriver>(true);
            if (handDriver == null)
                return FailResolve("missing_hand_rig_driver", out reason);
            if (!handDriver.CacheBones())
                return FailResolve("hand_rig_bones_unavailable", out reason);
            if (skinRenderer == null)
                skinRenderer = handDriver.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skinRenderer == null || skinRenderer.sharedMesh == null)
                return FailResolve("missing_skinned_mesh", out reason);

            Mesh mesh = skinRenderer.sharedMesh;
            BoneWeight[] weights = mesh.boneWeights;
            Transform[] bones = skinRenderer.bones;
            if (mesh.vertexCount == 0 || weights == null || weights.Length != mesh.vertexCount ||
                bones == null || bones.Length == 0)
                return FailResolve("invalid_skin_data", out reason);

            palmReference = palmReference != null ? palmReference :
                FindBone(handDriver.transform, "hand.R_02");
            if (palmReference == null)
                return FailResolve("missing_palm_bone", out reason);

            // Elena's thumb control chain drives the pose, but the imported
            // skin is weighted to the parallel thumb_01/02/03 deform chain.
            // The other fingers use their numbered chains for both roles.
            string[] distal = { "thumb_03", "index_03", "middle_03", "ring_03", "pinky_03" };
            string[] endpoints =
            {
                "thumb_03.R_end", "index_03.R_end", "middle_03.R_end",
                "ring_03.R_end", "pinky_03.R_end"
            };
            int[] counts = new int[5];
            _fingerByVertex = new int[weights.Length];
            for (int i = 0; i < _fingerByVertex.Length; i++)
            {
                int boneIndex = DominantBoneIndex(weights[i]);
                int finger = boneIndex >= 0 && boneIndex < bones.Length && bones[boneIndex] != null
                    ? FingerForBone(bones[boneIndex].name, distal)
                    : -1;
                _fingerByVertex[i] = finger;
                if (finger >= 0)
                    counts[finger]++;
            }

            for (int finger = 0; finger < 5; finger++)
            {
                _tipTransforms[finger] = FindBone(handDriver.transform, endpoints[finger]);
                if (_tipTransforms[finger] == null)
                    return FailResolve("missing_tip_bone:" + ((FingerContactFinger)finger), out reason);
                _tipPaths[finger] = RelativePath(handDriver.transform, _tipTransforms[finger]);
                if (counts[finger] == 0)
                    return FailResolve("missing_distal_skin_vertices:" + ((FingerContactFinger)finger), out reason);
            }

            _resolved = true;
            return true;
        }

        public bool TryGetTipTransform(FingerContactFinger finger, out Transform tip, out string path)
        {
            tip = null;
            path = string.Empty;
            if ((uint)finger >= 5)
                return false;
            if (!_resolved && !TryResolve(out _))
                return false;
            tip = _tipTransforms[(int)finger];
            path = _tipPaths[(int)finger];
            return tip != null;
        }

        public bool TrySampleClosestSurface(FingerContactFinger finger,
                                            GraspGeometryTarget target,
                                            out SkinSample sample)
        {
            sample = new SkinSample
            {
                Hand = hand,
                Finger = finger,
                SourceVertexIndex = -1,
                InvalidReason = string.Empty,
            };
            if ((uint)finger >= 5)
                return InvalidSample("invalid_finger", ref sample);
            if (target == null)
                return InvalidSample("missing_target", ref sample);
            if (!_resolved && !TryResolve(out string resolveReason))
                return InvalidSample(resolveReason, ref sample);

            if (_bakedMesh == null)
            {
                _bakedMesh = new Mesh { name = "ElenaContactReadback_" + hand };
                _bakedMesh.MarkDynamic();
            }

            skinRenderer.BakeMesh(_bakedMesh, true);
            Vector3[] vertices = _bakedMesh.vertices;
            Vector3[] normals = _bakedMesh.normals;
            if (vertices == null || vertices.Length != _fingerByVertex.Length)
                return InvalidSample("baked_vertex_count_mismatch", ref sample);

            bool hasNormals = normals != null && normals.Length == vertices.Length;
            bool found = false;
            float bestAbsoluteDistance = float.PositiveInfinity;
            GraspGeometryTarget.Projection bestProjection = default;
            Vector3 bestHandPoint = default;
            Vector3 bestHandNormal = default;
            int bestIndex = -1;

            for (int i = 0; i < vertices.Length; i++)
            {
                if (_fingerByVertex[i] != (int)finger)
                    continue;
                Vector3 worldPoint = skinRenderer.transform.TransformPoint(vertices[i]);
                if (!target.TryProject(worldPoint, out GraspGeometryTarget.Projection projection))
                {
                    sample.Surface = projection;
                    return InvalidSample(projection.InvalidReason, ref sample);
                }
                float distance = Mathf.Abs(projection.SignedDistanceM);
                if (distance > bestAbsoluteDistance ||
                    Mathf.Approximately(distance, bestAbsoluteDistance) && i > bestIndex)
                    continue;

                Vector3 worldNormal = Vector3.zero;
                if (hasNormals && normals[i].sqrMagnitude > 1e-10f)
                {
                    worldNormal = skinRenderer.transform.localToWorldMatrix.inverse.transpose
                        .MultiplyVector(normals[i]).normalized;
                }
                found = true;
                bestAbsoluteDistance = distance;
                bestProjection = projection;
                bestHandPoint = worldPoint;
                bestHandNormal = worldNormal;
                bestIndex = i;
            }

            if (!found)
                return InvalidSample("no_distal_skin_vertex", ref sample);

            sample.Valid = true;
            sample.TipBonePath = _tipPaths[(int)finger];
            sample.HandSurfaceWorldM = bestHandPoint;
            sample.HandSurfaceNormalWorld = bestHandNormal;
            sample.SourceVertexIndex = bestIndex;
            sample.Surface = bestProjection;
            return true;
        }

        bool FailResolve(string reason, out string output)
        {
            _resolveError = reason;
            output = reason;
            return false;
        }

        static bool InvalidSample(string reason, ref SkinSample sample)
        {
            sample.Valid = false;
            sample.InvalidReason = string.IsNullOrEmpty(reason) ? "unknown" : reason;
            return false;
        }

        static int FingerForBone(string boneName, IReadOnlyList<string> distalNames)
        {
            for (int i = 0; i < distalNames.Count; i++)
                if (ElenaNativeRigProfile.MatchesBone(boneName, distalNames[i]))
                    return i;
            return -1;
        }

        static int DominantBoneIndex(BoneWeight weight)
        {
            float best = weight.weight0;
            int index = weight.boneIndex0;
            if (weight.weight1 > best) { best = weight.weight1; index = weight.boneIndex1; }
            if (weight.weight2 > best) { best = weight.weight2; index = weight.boneIndex2; }
            if (weight.weight3 > best) { index = weight.boneIndex3; }
            return index;
        }

        static Transform FindBone(Transform root, string semanticName)
        {
            if (root == null)
                return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
                if (ElenaNativeRigProfile.MatchesBone(all[i].name, semanticName))
                    return all[i];
            return null;
        }

        static string RelativePath(Transform root, Transform leaf)
        {
            var parts = new List<string>();
            Transform current = leaf;
            while (current != null && current != root)
            {
                parts.Add(current.name);
                current = current.parent;
            }
            if (current != root)
                return string.Empty;
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
