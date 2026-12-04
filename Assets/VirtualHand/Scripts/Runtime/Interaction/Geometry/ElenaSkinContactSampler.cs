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
        readonly List<Vector3> _bakedVertices = new List<Vector3>();
        readonly List<Vector3> _bakedNormals = new List<Vector3>();
        int[] _fingerByVertex;
        Transform[] _tipTransforms = new Transform[5];
        string[] _tipPaths = new string[5];
        Vector3[] _snapshotWorldVertices;
        Vector3[] _snapshotWorldNormals;
        bool _snapshotHasNormals;
        bool _hasAcceptedSnapshot;
        long _snapshotEpoch;
        long _snapshotRevision;
        int _bakedSnapshotCount;
        bool _resolved;
        string _resolveError;

        public bool IsResolved => _resolved;
        public string ResolveError => _resolveError ?? string.Empty;
        public Transform PalmReference => palmReference;
        /// <summary>Diagnostic count used to prove batch consumers bake once per accepted revision.</summary>
        public int BakedSnapshotCount => _bakedSnapshotCount;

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
            InvalidateAcceptedSnapshot();

            if ((uint)hand > (uint)FingerContactHand.Right)
                return FailResolve("invalid_hand", out reason);
            if (handDriver == null)
                handDriver = GetComponentInChildren<HandRigDriver>(true);
            if (handDriver == null)
                return FailResolve("missing_hand_rig_driver", out reason);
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
            sample = NewSample(finger);
            if ((uint)finger >= 5)
                return InvalidSample("invalid_finger", ref sample);
            if (!ValidateTargetAndRig(target, out string reason))
                return InvalidSample(reason, ref sample);
            // A real Bake attempt supersedes any keyed snapshot even when the
            // renderer later refuses the new readback.
            InvalidateAcceptedSnapshot();
            if (!BakeWorldSnapshot(out reason))
                return InvalidSample(reason, ref sample);
            return ProjectFingerSnapshot(target, (int)finger, ref sample);
        }

        /// <summary>
        /// Samples all five fingers from one baked current-pose Elena mesh.
        /// This overload is intended for one-off editor/export queries. Runtime
        /// accepted observations should use the epoch/revision overload so all
        /// targets in that accepted observation share the same snapshot.
        /// </summary>
        public bool TrySampleAllClosestSurfaces(GraspGeometryTarget target,
                                                out SkinSample[] samples)
        {
            samples = NewSamples();
            if (!ValidateTargetAndRig(target, out string reason))
                return InvalidateAll(reason, samples);
            InvalidateAcceptedSnapshot();
            if (!BakeWorldSnapshot(out reason))
                return InvalidateAll(reason, samples);
            return ProjectSnapshot(target, samples, 0f);
        }

        /// <summary>One-off, non-keyed form of preferred-depth sampling.</summary>
        public bool TrySampleAllSurfacesNearSignedDistance(
            GraspGeometryTarget target, float preferredSignedDistanceM,
            out SkinSample[] samples)
        {
            samples = NewSamples();
            if (!IsFinite(preferredSignedDistanceM))
                return InvalidateAll("non_finite_preferred_signed_distance", samples);
            if (!ValidateTargetAndRig(target, out string reason))
                return InvalidateAll(reason, samples);
            InvalidateAcceptedSnapshot();
            if (!BakeWorldSnapshot(out reason))
                return InvalidateAll(reason, samples);
            return ProjectSnapshot(target, samples, preferredSignedDistanceM);
        }

        /// <summary>
        /// Samples all five fingers for one accepted routed observation.
        /// At most one BakeMesh occurs per (hand, epoch, revision); repeated
        /// calls for different targets reuse the same immutable world snapshot.
        /// Epoch and revision are a joint identity and must both be positive.
        /// </summary>
        public bool TrySampleAllClosestSurfaces(GraspGeometryTarget target,
                                                long epoch,
                                                long revision,
                                                out SkinSample[] samples)
        {
            samples = NewSamples();
            if (epoch <= 0)
                return InvalidateAll("invalid_source_epoch", samples);
            if (revision <= 0)
                return InvalidateAll("invalid_source_revision", samples);
            if (!ValidateTargetAndRig(target, out string reason))
                return InvalidateAll(reason, samples);

            if (!_hasAcceptedSnapshot || _snapshotEpoch != epoch || _snapshotRevision != revision)
            {
                // Commit a key only after its Bake succeeds. A failed newer
                // observation must not leave an older accepted key reusable.
                InvalidateAcceptedSnapshot();
                if (!BakeWorldSnapshot(out reason))
                    return InvalidateAll(reason, samples);
                _snapshotEpoch = epoch;
                _snapshotRevision = revision;
                _hasAcceptedSnapshot = true;
            }
            return ProjectSnapshot(target, samples, 0f);
        }

        /// <summary>
        /// Selects one real Elena distal-skin vertex per finger whose analytic
        /// signed distance is closest to a requested contact depth. This reuses
        /// the same immutable accepted BakeMesh snapshot as closest-surface
        /// sampling. It exists for consumers whose frozen contact FSM requires
        /// a non-zero enter depth; it does not synthesize or offset geometry.
        /// </summary>
        public bool TrySampleAllSurfacesNearSignedDistance(
            GraspGeometryTarget target, long epoch, long revision,
            float preferredSignedDistanceM, out SkinSample[] samples)
        {
            samples = NewSamples();
            if (!IsFinite(preferredSignedDistanceM))
                return InvalidateAll("non_finite_preferred_signed_distance", samples);
            if (epoch <= 0)
                return InvalidateAll("invalid_source_epoch", samples);
            if (revision <= 0)
                return InvalidateAll("invalid_source_revision", samples);
            if (!ValidateTargetAndRig(target, out string reason))
                return InvalidateAll(reason, samples);
            if (!_hasAcceptedSnapshot || _snapshotEpoch != epoch ||
                _snapshotRevision != revision)
            {
                InvalidateAcceptedSnapshot();
                if (!BakeWorldSnapshot(out reason))
                    return InvalidateAll(reason, samples);
                _snapshotEpoch = epoch;
                _snapshotRevision = revision;
                _hasAcceptedSnapshot = true;
            }
            return ProjectSnapshot(target, samples, preferredSignedDistanceM);
        }

        /// <summary>Discard the keyed mesh snapshot after a source revocation or reset.</summary>
        public void InvalidateAcceptedSnapshot()
        {
            _hasAcceptedSnapshot = false;
            _snapshotEpoch = 0;
            _snapshotRevision = 0;
        }

        bool ValidateTargetAndRig(GraspGeometryTarget target, out string reason)
        {
            reason = string.Empty;
            if (target == null)
            {
                reason = "missing_target";
                return false;
            }
            if (!_resolved && !TryResolve(out reason))
                return false;
            return true;
        }

        bool BakeWorldSnapshot(out string reason)
        {
            reason = string.Empty;

            if (_bakedMesh == null)
            {
                _bakedMesh = new Mesh { name = "ElenaContactReadback_" + hand };
                _bakedMesh.MarkDynamic();
            }

            skinRenderer.BakeMesh(_bakedMesh, true);
            _bakedSnapshotCount++;
            _bakedVertices.Clear();
            _bakedNormals.Clear();
            _bakedMesh.GetVertices(_bakedVertices);
            _bakedMesh.GetNormals(_bakedNormals);
            if (_bakedVertices.Count != _fingerByVertex.Length)
            {
                reason = "baked_vertex_count_mismatch";
                return false;
            }

            _snapshotHasNormals = _bakedNormals.Count == _bakedVertices.Count;
            if (_snapshotWorldVertices == null || _snapshotWorldVertices.Length != _bakedVertices.Count)
            {
                _snapshotWorldVertices = new Vector3[_bakedVertices.Count];
                _snapshotWorldNormals = new Vector3[_bakedVertices.Count];
            }
            Matrix4x4 normalMatrix = skinRenderer.transform.localToWorldMatrix.inverse.transpose;
            for (int i = 0; i < _bakedVertices.Count; i++)
            {
                _snapshotWorldVertices[i] = skinRenderer.transform.TransformPoint(_bakedVertices[i]);
                _snapshotWorldNormals[i] = _snapshotHasNormals && _bakedNormals[i].sqrMagnitude > 1e-10f
                    ? normalMatrix.MultiplyVector(_bakedNormals[i]).normalized
                    : Vector3.zero;
            }
            return true;
        }

        bool ProjectSnapshot(GraspGeometryTarget target, SkinSample[] samples,
            float preferredSignedDistanceM)
        {
            var bestAbsoluteDistance = new float[5];
            var bestProjection = new GraspGeometryTarget.Projection[5];
            var bestIndex = new int[5];
            for (int finger = 0; finger < 5; finger++)
            {
                bestAbsoluteDistance[finger] = float.PositiveInfinity;
                bestIndex[finger] = -1;
            }

            for (int i = 0; i < _snapshotWorldVertices.Length; i++)
            {
                int finger = _fingerByVertex[i];
                if ((uint)finger >= 5)
                    continue;
                Vector3 worldPoint = _snapshotWorldVertices[i];
                if (!target.TryProject(worldPoint, out GraspGeometryTarget.Projection projection))
                {
                    for (int sampleIndex = 0; sampleIndex < samples.Length; sampleIndex++)
                        samples[sampleIndex].Surface = projection;
                    return InvalidateAll(projection.InvalidReason, samples);
                }
                float distance = Mathf.Abs(projection.SignedDistanceM -
                                           preferredSignedDistanceM);
                if (distance > bestAbsoluteDistance[finger] ||
                    Mathf.Approximately(distance, bestAbsoluteDistance[finger]) &&
                    i > bestIndex[finger])
                    continue;

                bestAbsoluteDistance[finger] = distance;
                bestProjection[finger] = projection;
                bestIndex[finger] = i;
            }

            bool allValid = true;
            for (int finger = 0; finger < 5; finger++)
            {
                if (bestIndex[finger] < 0)
                {
                    InvalidSample("no_distal_skin_vertex", ref samples[finger]);
                    allValid = false;
                    continue;
                }
                int vertex = bestIndex[finger];
                samples[finger].Valid = true;
                samples[finger].TipBonePath = _tipPaths[finger];
                samples[finger].HandSurfaceWorldM = _snapshotWorldVertices[vertex];
                samples[finger].HandSurfaceNormalWorld = _snapshotWorldNormals[vertex];
                samples[finger].SourceVertexIndex = vertex;
                samples[finger].Surface = bestProjection[finger];
            }
            return allValid;
        }

        bool ProjectFingerSnapshot(GraspGeometryTarget target, int finger,
                                   ref SkinSample sample)
        {
            float bestAbsoluteDistance = float.PositiveInfinity;
            GraspGeometryTarget.Projection bestProjection = default;
            int bestIndex = -1;
            for (int i = 0; i < _snapshotWorldVertices.Length; i++)
            {
                if (_fingerByVertex[i] != finger)
                    continue;
                if (!target.TryProject(_snapshotWorldVertices[i], out var projection))
                {
                    sample.Surface = projection;
                    return InvalidSample(projection.InvalidReason, ref sample);
                }
                float distance = Mathf.Abs(projection.SignedDistanceM);
                if (distance > bestAbsoluteDistance ||
                    Mathf.Approximately(distance, bestAbsoluteDistance) && i > bestIndex)
                    continue;
                bestAbsoluteDistance = distance;
                bestProjection = projection;
                bestIndex = i;
            }
            if (bestIndex < 0)
                return InvalidSample("no_distal_skin_vertex", ref sample);
            sample.Valid = true;
            sample.TipBonePath = _tipPaths[finger];
            sample.HandSurfaceWorldM = _snapshotWorldVertices[bestIndex];
            sample.HandSurfaceNormalWorld = _snapshotWorldNormals[bestIndex];
            sample.SourceVertexIndex = bestIndex;
            sample.Surface = bestProjection;
            return true;
        }

        SkinSample[] NewSamples()
        {
            var samples = new SkinSample[5];
            for (int finger = 0; finger < samples.Length; finger++)
                samples[finger] = NewSample((FingerContactFinger)finger);
            return samples;
        }

        SkinSample NewSample(FingerContactFinger finger) => new SkinSample
        {
            Hand = hand,
            Finger = finger,
            SourceVertexIndex = -1,
            InvalidReason = string.Empty,
        };

        static bool InvalidateAll(string reason, SkinSample[] samples)
        {
            for (int i = 0; i < samples.Length; i++)
                InvalidSample(reason, ref samples[i]);
            return false;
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

        // ------------------------------------------------------------------
        // GLM-H08-101 rework 2 (v3 spec): anatomical contact regions from
        // the REAL skinned mesh — region membership is derived from the
        // dominant imported skin weight on the REAL deform chains
        // (thumb_01..03 / index_.. / middle_.. / ring_.. / pinky_.. plus
        // the palm reference bone), never from the frozen 20-control array.
        // Region vocabulary (v3 spec): tip, middle_phalanx,
        // proximal_phalanx, palm — with pad/side refinements layered on the
        // distal segment when a baked snapshot exists (geometry-derived,
        // never invented).
        // ------------------------------------------------------------------

        /// <summary>Anatomical contact region of one skinned vertex (v3 spec vocabulary).</summary>
        public enum SkinRegion
        {
            Tip = 0,
            Pad = 1,
            Side = 2,
            ProximalPhalanx = 3,
            MiddlePhalanx = 4,
            DistalPhalanx = 5,
            Palm = 6,
        }

        /// <summary>Region label → vertex-index set for ONE hand (deterministic export shape).</summary>
        public sealed class SkinRegionMap
        {
            /// <summary>Region label → ascending vertex indices.</summary>
            public Dictionary<string, List<int>> Regions { get; } = new Dictionary<string, List<int>>();

            public void Add(string region, int vertexIndex)
            {
                if (!Regions.TryGetValue(region, out var list))
                {
                    list = new List<int>();
                    Regions[region] = list;
                }
                list.Add(vertexIndex);
            }

            public int TotalCount
            {
                get
                {
                    int total = 0;
                    foreach (var kv in Regions) total += kv.Value.Count;
                    return total;
                }
            }
        }

        /// <summary>
        /// Classifies every skinned vertex of the resolved mesh into
        /// anatomical regions from the REAL dominant skin weights. Weight-only
        /// regions are deterministic by construction (identical mesh →
        /// identical map, hashable sidecar export): tip = distal chain bone,
        /// middle_phalanx = middle chain bone, proximal_phalanx = proximal
        /// chain bone, palm = the palm reference bone. Vertices dominated by
        /// any other bone (wrist/arm rig) are excluded from the hand maps.
        /// </summary>
        public bool TryBuildRegionMap(out SkinRegionMap[] perFinger, out SkinRegionMap palm, out string reason)
        {
            perFinger = null;
            palm = null;
            if (!_resolved && !TryResolve(out reason))
                return false;

            Mesh mesh = skinRenderer.sharedMesh;
            BoneWeight[] weights = mesh.boneWeights;
            Transform[] bones = skinRenderer.bones;
            if (weights == null || weights.Length != mesh.vertexCount ||
                bones == null || bones.Length == 0)
            {
                reason = "invalid_skin_data";
                return false;
            }

            // Real deform chains per finger (0=thumb .. 4=pinky):
            // [0]=proximal, [1]=middle, [2]=distal.
            string[][] chains =
            {
                new[] { "thumb_01", "thumb_02", "thumb_03" },
                new[] { "index_01", "index_02", "index_03" },
                new[] { "middle_01", "middle_02", "middle_03" },
                new[] { "ring_01", "ring_02", "ring_03" },
                new[] { "pinky_01", "pinky_02", "pinky_03" },
            };
            var boneNameByIndex = new string[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                boneNameByIndex[i] = bones[i] != null ? bones[i].name ?? string.Empty : string.Empty;

            perFinger = new SkinRegionMap[5];
            for (int f = 0; f < 5; f++) perFinger[f] = new SkinRegionMap();
            palm = new SkinRegionMap();
            string palmBone = palmReference != null ? palmReference.name : string.Empty;

            for (int v = 0; v < weights.Length; v++)
            {
                int dominant = DominantBoneIndex(weights[v]);
                if (dominant < 0 || dominant >= boneNameByIndex.Length)
                    continue;
                string bone = boneNameByIndex[dominant];
                if (palmBone.Length > 0 && ElenaNativeRigProfile.MatchesBone(bone, palmBone))
                {
                    palm.Add("palm", v);
                    continue;
                }
                int finger = -1, phalanx = -1;
                for (int fi = 0; fi < 5 && finger < 0; fi++)
                {
                    for (int b = 0; b < 3; b++)
                    {
                        if (ElenaNativeRigProfile.MatchesBone(bone, chains[fi][b]))
                        {
                            finger = fi;
                            phalanx = b; // 0=proximal, 1=middle, 2=distal
                            break;
                        }
                    }
                }
                if (finger < 0)
                    continue; // arm/wrist rig bone: not a hand contact region

                string region = phalanx == 2 ? "tip"
                    : phalanx == 1 ? "middle_phalanx"
                    : "proximal_phalanx";
                perFinger[finger].Add(region, v);
            }
            reason = string.Empty;
            return true;
        }

        /// <summary>
        /// Exports one hand's region map as the deterministic sidecar JSON
        /// shape: hand, bone chains, per-region sorted vertex index arrays
        /// and per-region counts. Sorting and fixed float-free content make
        /// repeated generations byte-identical (rework-2 hash requirement).
        /// </summary>
        public string ExportRegionMapJson(FingerContactHand hand, SkinRegionMap[] perFinger, SkinRegionMap palm)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\n  \"hand\": \"").Append(hand == FingerContactHand.Right ? "right" : "left")
                .Append("\",\n  \"source\": \"ElenaSkinContactSampler/real-skin-weights\",\n");
            sb.Append("  \"fingers\": [\n");
            for (int f = 0; f < 5; f++)
            {
                sb.Append("    { \"finger\": \"").Append(((FingerContactFinger)f).ToString().ToLowerInvariant())
                    .Append("\", \"regions\": {\n");
                AppendRegionJson(sb, perFinger != null && f < perFinger.Length ? perFinger[f] : null, f == 4);
                sb.Append("    } }").Append(f < 4 ? "," : "").Append("\n");
            }
            sb.Append("  ],\n");
            sb.Append("  \"palm\": {\n");
            AppendRegionJson(sb, palm, true);
            sb.Append("  }\n}\n");
            return sb.ToString();
        }

        static void AppendRegionJson(System.Text.StringBuilder sb, SkinRegionMap map, bool noIndentTail)
        {
            if (map == null || map.Regions.Count == 0)
            {
                sb.Append("      \"empty\": []\n");
                return;
            }
            var keys = new List<string>(map.Regions.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                var list = map.Regions[keys[i]];
                list.Sort();
                sb.Append("      \"").Append(keys[i]).Append("\": [");
                for (int j = 0; j < list.Count; j++)
                {
                    if (j > 0) sb.Append(",");
                    sb.Append(list[j]);
                }
                sb.Append("]").Append(i < keys.Count - 1 ? "," : "").Append("\n");
            }
        }

        /// <summary>
        /// GLM-H08-101 rework 3 (ready-wave review): one exportable contact
        /// candidate — the full v3-required field set per point: position,
        /// normal, mesh GUID, bone path, weight confidence and region
        /// status. All values derive from the REAL skinned mesh; nothing is
        /// synthesized.
        /// </summary>
        public struct SkinContactCandidate
        {
            public int VertexIndex;
            public Vector3 WorldPositionM;
            public Vector3 WorldNormal;
            public string MeshGuid;
            public string BonePath;
            /// <summary>The dominant skin weight (0..1] — the classification confidence.</summary>
            public float WeightConfidence;
            public string Region;
            /// <summary>"classified" for every emitted candidate (a refused vertex is absent, not present-with-false).</summary>
            public string Status;
        }

        /// <summary>The Mesh GUID of the resolved skinned mesh (AssetDatabase GUID via the shared-mesh name path is unavailable at runtime; the serialized mesh name + instance id is the stable stand-in recorded alongside).</summary>
        public string MeshGuidOrName
        {
            get
            {
                if (!_resolved && !TryResolve(out _))
                    return string.Empty;
#if UNITY_EDITOR
                var path = UnityEditor.AssetDatabase.GetAssetPath(skinRenderer.sharedMesh);
                if (!string.IsNullOrEmpty(path))
                    return UnityEditor.AssetDatabase.AssetPathToGUID(path);
#endif
                return skinRenderer.sharedMesh.name;
            }
        }

        /// <summary>
        /// Builds the FULL candidate list (per-region: point, normal, mesh
        /// GUID, bone path, weight confidence, status) from one fresh baked
        /// world snapshot of the real skinned mesh. Deterministic ordering:
        /// candidates are appended in ascending vertex index within each
        /// region.
        /// </summary>
        public bool TryBuildRegionCandidates(out SkinRegionMap[] perFinger,
            out SkinRegionMap palm, out List<SkinContactCandidate> candidates,
            out string meshGuid, out string reason)
        {
            perFinger = null;
            palm = null;
            candidates = null;
            meshGuid = string.Empty;
            if (!_resolved && !TryResolve(out reason))
                return false;

            Mesh mesh = skinRenderer.sharedMesh;
            BoneWeight[] weights = mesh.boneWeights;
            Transform[] bones = skinRenderer.bones;
            if (weights == null || weights.Length != mesh.vertexCount ||
                bones == null || bones.Length == 0)
            {
                reason = "invalid_skin_data";
                return false;
            }

            meshGuid = MeshGuidOrName;
            var bonePaths = new Dictionary<int, string>();
            foreach (var b in bones)
                if (b != null)
                    bonePaths[System.Array.IndexOf(bones, b)] = RelativePath(handDriver.transform, b);

            // One deterministic world snapshot for ALL candidates.
            InvalidateAcceptedSnapshot();
            if (!BakeWorldSnapshot(out reason))
                return false;

            string[][] chains =
            {
                new[] { "thumb_01", "thumb_02", "thumb_03" },
                new[] { "index_01", "index_02", "index_03" },
                new[] { "middle_01", "middle_02", "middle_03" },
                new[] { "ring_01", "ring_02", "ring_03" },
                new[] { "pinky_01", "pinky_02", "pinky_03" },
            };
            var boneNameByIndex = new string[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                boneNameByIndex[i] = bones[i] != null ? bones[i].name ?? string.Empty : string.Empty;
            string palmBone = palmReference != null ? palmReference.name : string.Empty;

            perFinger = new SkinRegionMap[5];
            for (int f = 0; f < 5; f++) perFinger[f] = new SkinRegionMap();
            palm = new SkinRegionMap();
            candidates = new List<SkinContactCandidate>();

            for (int v = 0; v < weights.Length; v++)
            {
                var w = weights[v];
                int dominant = DominantBoneIndex(w);
                if (dominant < 0 || dominant >= boneNameByIndex.Length)
                    continue;
                string bone = boneNameByIndex[dominant];
                float confidence = w.weight0;
                string bonePath = bonePaths.TryGetValue(dominant, out var bp) ? bp : bone;

                string region = null;
                int mapFinger = -1;
                if (palmBone.Length > 0 && ElenaNativeRigProfile.MatchesBone(bone, palmBone))
                {
                    region = "palm";
                    palm.Add(region, v);
                    mapFinger = -1;
                }
                else
                {
                    for (int fi = 0; fi < 5 && region == null; fi++)
                    {
                        for (int b = 0; b < 3; b++)
                        {
                            if (ElenaNativeRigProfile.MatchesBone(bone, chains[fi][b]))
                            {
                                region = b == 2
                                    ? ClassifyDistalRegion(fi, bones[dominant], _snapshotWorldVertices[v])
                                    : b == 1 ? "middle_phalanx" : "proximal_phalanx";
                                mapFinger = fi;
                                break;
                            }
                        }
                    }
                }
                if (region == null)
                    continue; // arm/wrist rig bone: not a hand contact region

                candidates.Add(new SkinContactCandidate
                {
                    VertexIndex = v,
                    WorldPositionM = _snapshotWorldVertices[v],
                    WorldNormal = _snapshotWorldNormals[v],
                    MeshGuid = meshGuid,
                    BonePath = bonePath,
                    WeightConfidence = confidence,
                    Region = region,
                    Status = region == "unclassified" ? "unclassified" : "classified",
                });
                if (mapFinger >= 0)
                    perFinger[mapFinger].Add(region, v);
            }
            return true;
        }

        /// <summary>
        /// GLM-H08-101 rework 4 (backlog review): geometric refinement of
        /// one DISTAL-segment vertex into the v3 spec faces, derived from
        /// the baked REAL pose — never invented. The joint→tip axis gives
        /// the longitudinal coordinate; the last 30% of the segment is the
        /// "tip" extremity. For the remaining vertices the radial offset
        /// (⊥ to the axis) is compared with the palm-ward direction
        /// projected onto the radial plane (the palm reference bone sits
        /// volar-ward of the finger axes in the bind pose): facing the
        /// palm = "pad", facing away = the dorsal/nail face
        /// "distal_phalanx", the band between = "side". On-axis vertices
        /// and degenerate segments carry no reliable face and are
        /// "unclassified" (spec: 无法可靠识别者 UNCLASSIFIED).
        /// </summary>
        string ClassifyDistalRegion(int finger, Transform distalBone, Vector3 worldPos)
        {
            if (distalBone == null || _tipTransforms == null ||
                finger < 0 || finger >= _tipTransforms.Length || _tipTransforms[finger] == null)
                return "unclassified";

            Vector3 joint = distalBone.position;
            Vector3 tipEnd = _tipTransforms[finger].position;
            Vector3 axis = tipEnd - joint;
            float length = axis.magnitude;
            if (length < 1e-5f)
                return "unclassified"; // degenerate segment in this pose
            axis /= length;

            Vector3 rel = worldPos - joint;
            float longitudinal = Vector3.Dot(rel, axis);
            if (longitudinal > 0.7f * length)
                return "tip"; // distal extremity

            Vector3 radial = rel - longitudinal * axis;
            if (radial.magnitude < 1e-4f)
                return "unclassified"; // on-axis vertex: no reliable face

            if (palmReference == null)
                return "unclassified";
            Vector3 toPalm = palmReference.position - worldPos;
            toPalm -= Vector3.Dot(toPalm, axis) * axis; // face direction only
            if (toPalm.sqrMagnitude < 1e-10f)
                return "unclassified";
            float volar = Vector3.Dot(radial / radial.magnitude, toPalm.normalized);
            if (volar > 0.5f)
                return "pad";
            if (volar < -0.5f)
                return "distal_phalanx"; // dorsal/nail face
            return "side"; // lateral band
        }

        /// <summary>
        /// Exports the full candidate sidecar: hand, mesh GUID, per-finger
        /// per-region candidate arrays (index, point, normal, bone path,
        /// confidence, status). Deterministic: sorted by region then vertex
        /// index; float formatting is fixed-culture round-trip.
        /// </summary>
        public string ExportCandidatesJson(FingerContactHand hand,
            SkinRegionMap[] perFinger, SkinRegionMap palm,
            List<SkinContactCandidate> candidates, string meshGuid)
        {
            var byRegion = new Dictionary<string, List<SkinContactCandidate>>();
            foreach (var c in candidates)
            {
                if (!byRegion.TryGetValue(c.Region, out var list))
                {
                    list = new List<SkinContactCandidate>();
                    byRegion[c.Region] = list;
                }
                list.Add(c);
            }
            var keys = new List<string>(byRegion.Keys);
            keys.Sort(StringComparer.Ordinal);

            var sb = new System.Text.StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"hand\": \"").Append(hand == FingerContactHand.Right ? "right" : "left").Append("\",\n");
            sb.Append("  \"mesh_guid\": \"").Append(meshGuid).Append("\",\n");
            sb.Append("  \"source\": \"ElenaSkinContactSampler/real-skin-weights\",\n");
            sb.Append("  \"status\": \"classified\",\n");
            sb.Append("  \"candidates\": [\n");
            for (int k = 0; k < keys.Count; k++)
            {
                var list = byRegion[keys[k]];
                list.Sort((a, b) => a.VertexIndex.CompareTo(b.VertexIndex));
                sb.Append("    { \"region\": \"").Append(keys[k]).Append("\", \"points\": [\n");
                for (int i = 0; i < list.Count; i++)
                {
                    var c = list[i];
                    sb.Append("      {\"i\":").Append(c.VertexIndex)
                        .Append(",\"p\":[")
                        .Append(c.WorldPositionM.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(",")
                        .Append(c.WorldPositionM.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(",")
                        .Append(c.WorldPositionM.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                        .Append("],\"n\":[")
                        .Append(c.WorldNormal.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(",")
                        .Append(c.WorldNormal.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(",")
                        .Append(c.WorldNormal.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                        .Append("],\"bone\":\"").Append(c.BonePath)
                        .Append("\",\"w\":")
                        .Append(c.WeightConfidence.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                        .Append(",\"status\":\"").Append(c.Status).Append("\"}")
                        .Append(i < list.Count - 1 ? "," : "").Append("\n");
                }
                sb.Append("    ]}").Append(k < keys.Count - 1 ? "," : "").Append("\n");
            }
            sb.Append("  ]\n}\n");
            return sb.ToString();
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

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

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
