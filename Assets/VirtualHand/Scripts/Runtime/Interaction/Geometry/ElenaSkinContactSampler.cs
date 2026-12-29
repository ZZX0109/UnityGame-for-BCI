using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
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
        readonly List<SurfaceSupport>[] _graspSupports =
        {
            new List<SurfaceSupport>(), new List<SurfaceSupport>(), new List<SurfaceSupport>(),
            new List<SurfaceSupport>(), new List<SurfaceSupport>(),
        };
        readonly int[] _opposingVertices = new int[5];

        sealed class DeskProp
        {
            public Matrix4x4 WorldToLocal;
            public bool Owned;
            public Matrix4x4 AnchorDelta;
            public float AnchorLimit;
            public Vector2 PinchFloor;
            public Vector3 Dimensions, GripSize;
            public float Wall, GripSpacing;
            public GraspGeometryTarget.SurfaceShape Shape;
            public int SamplePoseStamp;
            public float SupportGap;
            public float OppositionLimit;
            public SkinSample[] Samples;
            public float Minimum;
            public float MinimumOther;
            public int SupportMask;
        }

        GraspGeometryTarget[] _deskTargets;
        Dictionary<GraspGeometryTarget, DeskProp> _deskProps;
        Bounds _deskTable;
        int _deskSurfaceStamp;
        Transform[] _skinBones;
        Matrix4x4[] _deskBoneMatrices;
        Matrix4x4 _deskRendererMatrix;
        int _deskPoseStamp;
        int _bakedPoseStamp = -1;

        readonly struct SurfaceSupport
        {
            public readonly int Vertex;
            public readonly float GapM;
            public readonly Vector3 Normal;

            public SurfaceSupport(int vertex, float gapM, Vector3 normal)
            {
                Vertex = vertex;
                GapM = gapM;
                Normal = normal;
            }
        }
        int[] _fingerByVertex;
        internal IReadOnlyList<int> DistalFingerByVertex => _fingerByVertex;
        Transform[] _tipTransforms = new Transform[5];
        string[] _tipPaths = new string[5];
        Vector3[] _snapshotWorldVertices;
        Matrix4x4 _snapshotNormalMatrix;
        bool _snapshotHasNormals;
        bool _normalsPending;
        // Projection is synchronous. Separate per-sampler scratch from the
        // caller-owned samples that can survive later target queries.
        readonly GraspGeometryTarget.Projection[] _closest = new GraspGeometryTarget.Projection[5];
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
            // The opposed contact may be on a different face from the
            // deepest vertex. Keep the latter from this same accepted pose.
            internal int? DeeperDistalVertex;
            public GraspGeometryTarget.Projection Surface;
        }

        void Awake()
        {
            TryResolve(out _);
        }

        // A released rigidbody can cross stationary skin even though the arm
        // sweep is safe. Give PhysX a passive surface from the same snapshot.
        MeshCollider _support;
        Mesh _supportMesh;
        Vector3[] _supportPoints;
        int _supportRevision=-1;

        // Use the vertices that actually feed the passive collider, without
        // invalidating the contact revision or rebaking a hand mid-step.
        internal void ClosestPassiveCylinderPoint(GraspGeometryTarget prop,
            Matrix4x4 worldToPredicted, ref float gap, ref Vector3 normal, ref Vector3 localPoint)
        {
            if (!_support || _supportPoints == null) return;
            Matrix4x4 toLocal = worldToPredicted * _support.transform.localToWorldMatrix;
            for (int i = 0; i < _supportPoints.Length; i++)
            {
                Vector3 p = toLocal.MultiplyPoint3x4(_supportPoints[i]);
                if (prop.OutsideCylinderRange(p, gap) ||
                    !prop.TryProjectLocal(p, out var q, out var n, out float g) || !(g < gap))
                    continue;
                gap = g;
                normal = n;
                localPoint = q;
            }
        }

        public void SyncDeskSupport(Transform desk)
        {
            if(_bakedMesh==null || _snapshotWorldVertices==null || _supportRevision==_bakedSnapshotCount) return;
            bool create=!_support;
            if(create)
            {
                var node=new GameObject(hand+" passive skin");
                node.transform.SetParent(desk,false);
                node.AddComponent<Rigidbody>().isKinematic=true;
                _support=node.AddComponent<MeshCollider>();
                _support.contactOffset=.0001f;
                _supportMesh=new Mesh { name=node.name };
                _supportMesh.MarkDynamic();
                _supportPoints=new Vector3[_snapshotWorldVertices.Length];
            }
            var local=desk.worldToLocalMatrix;
            for(int i=0;i<_supportPoints.Length;i++)
                _supportPoints[i]=local.MultiplyPoint3x4(_snapshotWorldVertices[i]);
            _supportMesh.vertices=_supportPoints;
            if(create)
            {
                // The mirrored Elena hand has reversed winding after baking
                // to desk coordinates. PhysX triangle contacts are one-sided.
                var triangles=_bakedMesh.triangles;
                var o=_supportPoints[0];
                double signedVolume=0;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    var a=_supportPoints[triangles[i]]-o;
                    var b=_supportPoints[triangles[i+1]]-o;
                    var c=_supportPoints[triangles[i+2]]-o;
                    signedVolume+=Vector3.Dot(a,Vector3.Cross(b,c));
                }
                if(signedVolume<0) System.Array.Reverse(triangles);
                _supportMesh.triangles=triangles;
            }
            _supportMesh.RecalculateBounds();
            _support.sharedMesh=_supportMesh;
            _supportRevision=_bakedSnapshotCount;
        }

        void OnDestroy()
        {
            if(_supportMesh)
            {
                if(Application.isPlaying) Destroy(_supportMesh);
                else DestroyImmediate(_supportMesh);
            }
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
            if (_deskProps != null)
                TrackDeskBones(bones);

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
            _palmPatch = null;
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

        PhysicalGraspExecutor DeskLoadExecutor;
        // Read only the existing binding. A receiving hand must still establish
        // its own measured contact and cannot inherit the donor's authority.
        internal bool ReceivingBox()
        {
            if (!DeskLoadExecutor || !OppositeDeskHand) return false;
            foreach (var target in _deskTargets)
                if (target.shape == GraspGeometryTarget.SurfaceShape.Box &&
                    DeskLoadExecutor.TryGetBinding(target.objectId, out var binding) &&
                    binding.Valid && !binding.Separated && binding.OwnerHand != hand)
                    return true;
            return false;
        }

        // Read ownership before the contact step retires the joint. Only an
        // explicit open request from the actual owner can arm pad relief.
        PhysicalGraspExecutor releaseExecutor;
        IReadOnlyList<bool> gripIntent;
        GraspGeometryTarget releasing;
        internal float OpeningClearanceM { get; private set; }

        internal void GuardTaskRelease(PhysicalGraspExecutor executor, IReadOnlyList<bool> intent)
        {
            releaseExecutor = executor;
            gripIntent = intent;
            releasing = null;
        }

        internal GraspGeometryTarget OpeningSurface(out bool first)
        {
            first = false;
            if (!releaseExecutor || gripIntent[(int)hand])
                return releasing = null;
            if (releasing) return releasing;
            foreach (var target in _deskTargets)
                if (releaseExecutor.TryGetBinding(target.objectId, out var binding) &&
                    binding.Valid && !binding.Separated && binding.OwnerHand == hand)
                {
                    // A compressed spring may rebound immediately after the
                    // joint retires. Use this grip's measured anchor error, with
                    // one existing skin tolerance for the integration interval.
                    float slip = binding.MaxObservedSlipM;
                    if (!float.IsFinite(slip)) return null;
                    OpeningClearanceM = Mathf.Clamp(slip + HandRigDriver.DesktopGraspPenetrationToleranceM,
                        .001f, .0015f);
                    first = true;
                    return releasing = target;
                }
            return null;
        }

        internal void EndOpening() => releasing = null;

        internal bool GuardCylinderRelease { get; private set; }

        internal void GuardAssessmentCylinder(PhysicalGraspExecutor executor)
        {
            DeskLoadExecutor = executor;
            GuardCylinderRelease = true;
        }

        internal void ConfigureGraspDesk(GraspGeometryTarget[] targets, Bounds table, PhysicalGraspExecutor looseExecutor)
        {
            GuardCylinderRelease = false;
            DeskLoadExecutor = looseExecutor;
            _deskTargets = targets;
            _deskTable = table;
            _deskProps = new Dictionary<GraspGeometryTarget, DeskProp>(targets.Length);
            foreach (var target in targets)
                _deskProps.Add(target, new DeskProp());
            if (_resolved)
                TrackDeskBones(skinRenderer.bones);
        }

        void TrackDeskBones(Transform[] bones)
        {
            _skinBones = bones;
            _deskBoneMatrices = new Matrix4x4[bones.Length];
            _deskPoseStamp++;
            _bakedPoseStamp = -1;
        }

        // These stamps describe geometry only. Input revisions and contact
        // debounce still advance even when the same geometry is read again.
        internal ElenaSkinContactSampler OppositeDeskHand;
        // Optional non-graspable task geometry (e.g. a blade) limits motion
        // without becoming a finger support or a grasp candidate.
        internal Func<SkinSweep,Matrix4x4,float> ExtraClearance;
        int otherStamp = -1;
        // Last three bone segments per finger, metres. The proxy is used only
        // as a motion stop. It can never award support, ownership or a score.
        readonly Vector3[] chain = new Vector3[20];
        readonly Bounds[] fingerBounds = new Bounds[5];

        void ReadChains(Matrix4x4 delta)
        {
            for (int i = 0; i < 5; i++)
            {
                var joint = _tipTransforms[i];
                var box = new Bounds(delta.MultiplyPoint3x4(joint.position), Vector3.zero);
                for (int j = 0; j < 4; j++, joint = joint.parent)
                {
                    var point = delta.MultiplyPoint3x4(joint.position);
                    chain[4*i+j] = point;
                    box.Encapsulate(point);
                }
                box.Expand(i == 0 ? .018f : .015f);
                fingerBounds[i] = box;
            }
        }

        public float OppositeClearance(Matrix4x4 delta)
        {
            var other = OppositeDeskHand;
            if (!other || !_resolved || !other._resolved) return float.PositiveInfinity;
            ReadChains(delta);
            other.ReadChains(Matrix4x4.identity);
            float gap = float.PositiveInfinity;
            for (int i = 0; i < 5; i++)
                for (int j = 0; j < 5; j++)
                {
                    if (!fingerBounds[i].Intersects(other.fingerBounds[j])) continue;
                    float radius = (i == 0 ? .009f : .0075f) + (j == 0 ? .009f : .0075f);
                    for (int a = 4*i; a < 4*i+3; a++)
                        for (int b = 4*j; b < 4*j+3; b++)
                            gap = Mathf.Min(gap, HandRigDriver.SegmentDistance(chain[a],chain[a+1],
                                other.chain[b],other.chain[b+1]) - radius);
                }
            return gap;
        }

        // Formal task props use their own executor. Do not enable loose-body
        // settling constraints in order to inspect current ownership.
        internal PhysicalGraspExecutor SideGripExecutor { get; set; }
        internal bool UnloadedDeskHand()
        {
            if (!SideGripExecutor || _deskTargets == null) return false;
            foreach (var target in _deskTargets)
                if (SideGripExecutor.TryGetBinding(target.objectId, out var held) &&
                    (!held.Valid || held.OwnerHand==hand)) return false;
            return true;
        }

        internal (int Pose, int Surfaces) ReadDeskState()
        {
            foreach (var target in _deskTargets)
            {
                var prop = _deskProps[target];
                RefreshDeskProp(target, prop);
                if (!DeskLoadExecutor) continue;
                var delta = Matrix4x4.identity;
                bool owned = DeskLoadExecutor.TryGetBinding(target.objectId, out var binding) &&
                    binding.Valid && !binding.Separated && binding.OwnerHand == hand && palmReference;
                if (owned)
                {
                    // Test the same skin against the load's settled pose as well
                    // as its current pose. Neither the body nor the palm is moved.
                    var anchor = Matrix4x4.TRS(palmReference.position + palmReference.rotation * binding.PalmRelativePositionM,
                        palmReference.rotation * binding.PalmRelativeRotationXyzw, Vector3.one);
                    delta = target.transform.localToWorldMatrix * anchor.inverse;
                }
                if (prop.Owned == owned && (!owned || prop.AnchorDelta.Equals(delta))) continue;
                prop.Owned = owned;
                prop.AnchorDelta = delta;
                _deskSurfaceStamp++;
            }
            if (OppositeDeskHand && OppositeDeskHand._resolved && OppositeDeskHand._skinBones != null)
            {
                int stamp = OppositeDeskHand.ReadDeskPoseStamp();
                if (stamp != otherStamp) { otherStamp = stamp; _deskSurfaceStamp++; }
            }
            return ((_resolved || TryResolve(out _)) ? ReadDeskPoseStamp() : 0, _deskSurfaceStamp);
        }

        void RefreshDeskProp(GraspGeometryTarget target, DeskProp prop)
        {
            Matrix4x4 matrix = target.transform.worldToLocalMatrix;
            Vector3 dimensions = target.DimensionsM;
            if (prop.WorldToLocal.Equals(matrix) && prop.Dimensions.Equals(dimensions) &&
                prop.Shape == target.shape && prop.Wall==target.wallM &&
                prop.GripSize.Equals(target.gripSizeM) && prop.GripSpacing==target.gripSpacingM)
                return;
            prop.WorldToLocal = matrix;
            prop.Dimensions = dimensions;
            prop.Shape = target.shape;
            prop.Wall=target.wallM;
            prop.GripSpacing=target.gripSpacingM;
            prop.GripSize=target.gripSizeM;
            prop.Samples = null;
            _deskSurfaceStamp++;
        }

        int ReadDeskPoseStamp()
        {
            Matrix4x4 renderer = skinRenderer.transform.localToWorldMatrix;
            bool changed = !_deskRendererMatrix.Equals(renderer);
            _deskRendererMatrix = renderer;
            for (int i = 0; i < _skinBones.Length; i++)
            {
                Matrix4x4 matrix = _skinBones[i] ? _skinBones[i].localToWorldMatrix : default;
                if (_deskBoneMatrices[i].Equals(matrix))
                    continue;
                _deskBoneMatrices[i] = matrix;
                changed = true;
            }
            if (changed)
                _deskPoseStamp++;
            return _deskPoseStamp;
        }

        public bool TryReadBakedSkin(out IReadOnlyList<Vector3> worldVertices,
            out IReadOnlyList<int> distalFingerByVertex)
        {
            worldVertices = null;
            distalFingerByVertex = null;
            if (!_resolved && !TryResolve(out _)) return false;
            InvalidateAcceptedSnapshot();
            if (!ReadCurrentBakedPose(out _)) return false;
            worldVertices = _snapshotWorldVertices;
            distalFingerByVertex = _fingerByVertex;
            return true;
        }

        // Evaluates the visible skin. A rigid wrist delta can be applied to a
        // baked pose to test the proposed arm motion before writing its bones.
        internal float MeasurePropClearance(IReadOnlyList<GraspGeometryTarget> targets,
                                            Matrix4x4 wristDelta)
        {
            if (!TryReadBakedSkin(out var vertices, out _))
                return float.NegativeInfinity;
            return MeasurePropClearance(targets, vertices, wristDelta);
        }

        // The tabletop is a fixed, world-aligned box. Keep the guard separate from
        // the targets that can generate finger contact and grasp ownership.
#if UNITY_EDITOR
        // Set on the active sampler only by the explicit ADL PlayMode probe.
        internal sealed class FingerWitness
        {
            internal string stage;
            internal GraspGeometryTarget prop;
            internal int vertex;
            internal Vector3 local, surface, normal;
            internal float signed;
            internal void Reset()
            {
                stage = "opposite"; prop = null; vertex = -1;
                local = surface = normal = default; signed = 0f;
            }
        }
        internal FingerWitness FingerTrace { get => _fingerSweep.trace; set => _fingerSweep.trace = value; }
#endif
        readonly SkinSweep _fingerSweep = new SkinSweep();
        // A yielding contact at a grasp root must not grant the fingertip
        // permission to enter a different surface (e.g. the blade or tail).
        // Snapshot once before the digit search. Only withdrawal is allowed
        // when physics has already moved a secondary surface into the skin.
        internal struct ExtraSurfaceLimit
        {
            float floor;
            internal float Evaluate(float gap, float rejectBelow)
            {
                if (!float.IsFinite(gap)) return float.NegativeInfinity;
                if (float.IsNegativeInfinity(rejectBelow))
                    floor = Mathf.Min(0f, gap);
                else if (gap < floor)
                    return float.NegativeInfinity;
                return gap - HandRigDriver.DesktopGraspPenetrationToleranceM;
            }
        }
        ExtraSurfaceLimit _extraSurface;
        internal float FingerLimit(float rejectBelow=float.NegativeInfinity)
        {
#if UNITY_EDITOR
            var trace = FingerTrace;
            trace?.Reset();
#endif
            // Reject the opposite hand before baking, once per trial pose.
            float other=OppositeClearance(Matrix4x4.identity)-HandRigDriver.DesktopGraspPenetrationToleranceM;
            if(other<rejectBelow) return other;
#if UNITY_EDITOR
            if (trace != null) trace.stage = "skin_unavailable";
#endif
            if(!TryReadBakedSkin(out var vertices,out _)) return float.NegativeInfinity;
#if UNITY_EDITOR
            if (trace != null) trace.stage = "table";
#endif
            _fingerSweep.Prepare(vertices);
            float actual = Mathf.Min(other, _fingerSweep.FingerLimit(_deskTargets, _deskTable, rejectBelow, ExtraClearance != null));
#if UNITY_EDITOR
            if (trace != null && actual >= rejectBelow) trace.stage = "extra_surface";
#endif
            if(ExtraClearance!=null && actual>=rejectBelow)
                actual=Mathf.Min(actual,_extraSurface.Evaluate(ExtraClearance(_fingerSweep,Matrix4x4.identity),rejectBelow));
#if UNITY_EDITOR
            if (trace != null && actual >= rejectBelow) trace.stage = "pinch_or_anchor";
#endif
            if (!DeskLoadExecutor || actual < rejectBelow) return actual;
            // A lagging joint can leave a temporary opening. Keep its own
            // depth budget independent of the instantaneous skin clearance.
            foreach (var target in _deskTargets)
            {
                var prop = _deskProps[target];
                // A moving bar may already be pressing against one pad.
                // Preserve the individual floors across the digit sweep:
                // a loaded thumb is no clearance for the opposing index.
                if (target.shape == GraspGeometryTarget.SurfaceShape.Box &&
                    target.FingerStopOffsetM > 0 && target.gripSpacingM <= 0 &&
                    (float.IsNegativeInfinity(rejectBelow) ||
                     rejectBelow < -HandRigDriver.DesktopGraspPenetrationToleranceM))
                {
                    var depths = _fingerSweep.BoxSideClearance(target.transform.worldToLocalMatrix,
                        target.boxSizeM * .5f);
                    if (float.IsNegativeInfinity(rejectBelow))
                        prop.PinchFloor = depths;
                    else if (depths.x < prop.PinchFloor.x || depths.y < prop.PinchFloor.y)
                        return float.NegativeInfinity;
                }
                if (!prop.Owned) continue;
                // Respect the same wall margin at the joint's rest pose. A transient
                // opening on the trailing side is not room for further flexion.
                float gap = _fingerSweep.FingerGap(target, prop.AnchorDelta, ExtraClearance != null);
                if (float.IsNegativeInfinity(rejectBelow))
                    prop.AnchorLimit = Mathf.Min(gap, -HandRigDriver.DesktopGraspPenetrationToleranceM);
                else if (gap < prop.AnchorLimit)
                    return float.NegativeInfinity;
            }
            return actual;
        }

        // Both movement guards compare non-positive limits. Full distances
        // remain available to all contact, scoring and recording paths.
        internal sealed class SkinSweep
        {
#if UNITY_EDITOR
            internal FingerWitness trace;
#endif
            const int Block = 32;
            Bounds[] _blocks = Array.Empty<Bounds>();
            IReadOnlyList<Vector3> _points;
            Vector3[] _array;

            internal void Prepare(IReadOnlyList<Vector3> points)
            {
                _points = points;
                _array = points as Vector3[];
                int count = (points.Count + Block - 1) / Block;
                if (_blocks.Length != count) _blocks = new Bounds[count];
                for (int b = 0; b < count; b++)
                {
                    int first = b * Block;
                    int end = Math.Min(first + Block, points.Count);
                    Vector3 lo = points[first], hi = lo;
                    for (int i = first + 1; i < end; i++)
                    {
                        // The baked buffer is an array. Keep support for list
                        // inputs without paying interface dispatch per vertex.
                        var point = _array != null ? _array[i] : points[i];
                        if (point.x < lo.x) lo.x = point.x;
                        if (point.y < lo.y) lo.y = point.y;
                        if (point.z < lo.z) lo.z = point.z;
                        if (point.x > hi.x) hi.x = point.x;
                        if (point.y > hi.y) hi.y = point.y;
                        if (point.z > hi.z) hi.z = point.z;
                    }
                    _blocks[b].SetMinMax(lo, hi);
                }
            }

            internal float FingerLimit(IReadOnlyList<GraspGeometryTarget> props,Bounds table,float rejectBelow, bool compound = false)
            {
                // Table() is capped at zero. Subtracting tolerance also caps
                // the joint limit at -tolerance, as in the exhaustive guard.
                float limit=Table(table,Matrix4x4.identity)-HandRigDriver.DesktopGraspPenetrationToleranceM;
                for(int i=0;i<props.Count && limit>=rejectBelow;i++)
                {
                    var prop=props[i];
#if UNITY_EDITOR
                    if (trace != null)
                    {
                        trace.stage = "prop"; trace.prop = prop; trace.vertex = -1;
                    }
#endif
                    limit=Mathf.Min(limit,FingerGap(prop, Matrix4x4.identity, compound));
                }
                return limit;
            }

            // Skip only if the entire block stays beyond the SAME plane
            // at both ends. Opposite sides can cross a thin vessel wall.
            static int Outside(Bounds block, Matrix4x4 m, float radius, float half)
            {
                Vector3 p = m.MultiplyPoint3x4(block.center), e = block.extents;
                float x = radius + Mathf.Abs(m.m00)*e.x + Mathf.Abs(m.m01)*e.y + Mathf.Abs(m.m02)*e.z;
                float y = half + Mathf.Abs(m.m10)*e.x + Mathf.Abs(m.m11)*e.y + Mathf.Abs(m.m12)*e.z;
                float z = radius + Mathf.Abs(m.m20)*e.x + Mathf.Abs(m.m21)*e.y + Mathf.Abs(m.m22)*e.z;
                return (p.x>x ? 1 : p.x< -x ? 2 : 0) |
                       (p.y>y ? 4 : p.y< -y ? 8 : 0) |
                       (p.z>z ? 16 : p.z< -z ? 32 : 0);
            }

            internal bool VesselClear(GraspGeometryTarget vessel, Matrix4x4 next)
            {
                if (_array == null || _array.Length == 0 || vessel.wallM <= 0f) return false;
                const float pad = VesselMargin + .00001f;
                float radius = vessel.cylinderRadiusM + pad;
                float half = vessel.cylinderHeightM * .5f + pad;
                var current = vessel.transform.worldToLocalMatrix;
                for (int b=0; b<_blocks.Length; ++b)
                {
                    int start = Outside(_blocks[b], current, radius, half);
                    if (start != 0 && (start & Outside(_blocks[b], next, radius, half)) != 0) continue;
                    int first = b*Block;
                    if (!VesselRangeClear(vessel, _array, current, next, first,
                        Math.Min(first+Block, _array.Length))) return false;
                }
                return true;
            }

            internal float Table(Bounds table, Matrix4x4 delta) =>
                Minimum(null, delta, table.center, table.extents);
            internal float Box(Matrix4x4 inverse,Vector3 half)=>Minimum(null,inverse,Vector3.zero,half);

            // Test against the cooked convex rather than the render mesh.
            // A ray from outside to a known interior point crosses one entry
            // face. A binary "inside" loses the distinction between touching
            // and travelling farther into a body on the next joint step.
            internal float ConvexClearance(MeshCollider hull, Vector3 insideLocal, Matrix4x4 delta, float marginM=0f)
            {
                // A missing or invalid surface cannot establish permission to
                // advance. The same negative sentinel stops fingers and wrist.
                if (!hull || !hull.enabled || !hull.convex || hull.isTrigger ||
                    _blocks.Length==0 || !(marginM>=0f) || !float.IsFinite(marginM))
                    return float.NegativeInfinity;
                var mesh=hull.sharedMesh;
                if (!mesh) return float.NegativeInfinity;
                Bounds local=mesh.bounds;
                if(!local.Contains(insideLocal)) return float.NegativeInfinity;
                Vector3 half=local.extents;
                var transform=hull.transform;
                var toLocal=transform.worldToLocalMatrix*delta;
                if(marginM>0f)
                {
                    // Expand the local broad phase by the projection of the
                    // world-space margin, including nonuniform cooking scales.
                    half.x += marginM * new Vector3(toLocal.m00,toLocal.m01,toLocal.m02).magnitude;
                    half.y += marginM * new Vector3(toLocal.m10,toLocal.m11,toLocal.m12).magnitude;
                    half.z += marginM * new Vector3(toLocal.m20,toLocal.m21,toLocal.m22).magnitude;
                }
                toLocal.m03-=local.center.x;
                toLocal.m13-=local.center.y;
                toLocal.m23-=local.center.z;
                var origin=transform.TransformPoint(insideLocal);
                float span=hull.bounds.size.magnitude;
                if(!(span>0f) || !float.IsFinite(span)) return float.NegativeInfinity;
                float length=span+.001f;
                float radius=Mathf.Max(half.x,half.z)+.0001f;
                float minimum=0;
                for(int b=0;b<_blocks.Length;b++)
                {
                    if(Outside(_blocks[b],toLocal,radius,half.y+.0001f)!=0)continue;
                    int end=Math.Min((b+1)*Block,_points.Count);
                    for(int i=b*Block;i<end;i++)
                    {
                        var point=_array!=null?_array[i]:_points[i];
                        var v=toLocal.MultiplyPoint3x4(point);
                        if(Mathf.Abs(v.x)>half.x || Mathf.Abs(v.y)>half.y || Mathf.Abs(v.z)>half.z)continue;
                        var p=delta.MultiplyPoint3x4(point);
                        var radial=p-origin;
                        // Vector3.normalized returns zero for a nonzero offset
                        // under 10 microns, causing the ray to lose all depth.
                        float distance=radial.magnitude;
                        var n=distance>0f?radial/distance:Vector3.up;
                        // A ray through a known interior point must hit. Do not
                        // infer empty space from a failed closest-point query.
                        if(!hull.Raycast(new Ray(p+length*n,-n),out var hit,2f*length) ||
                           !(Vector3.Dot(n,hit.normal)>0f)) return float.NegativeInfinity;
                        float gap=Vector3.Dot(p-hit.point,hit.normal)-marginM;
                        if(!float.IsFinite(gap)) return float.NegativeInfinity;
                        minimum=Mathf.Min(minimum,gap);
                    }
                }
                return minimum;
            }

            // Extra convex surfaces prevent intrusion without granting a grip.
            internal bool Enters(Collider hull,Matrix4x4 delta)
            {
                var bounds=hull.bounds;
                var center=bounds.center;
                var half=bounds.extents;
                var relative=delta;
                relative.m03-=center.x;
                relative.m13-=center.y;
                relative.m23-=center.z;
                // Outside uses a box with equal X/Z extents. Enclose the
                // entire hull and pad only the broad-phase comparisons.
                float radius=Mathf.Max(half.x,half.z)+.00001f;
                bool interior=false, contact=false;
                for (int b=0; b<_blocks.Length; b++)
                {
                    if (Outside(_blocks[b],relative,radius,half.y+.00001f)!=0) continue;
                    int end=Math.Min((b+1)*Block,_points.Count);
                    for (int i=b*Block; i<end; i++)
                    {
                        Vector3 p=delta.MultiplyPoint3x4(_array!=null?_array[i]:_points[i]);
                        // Keep the original strict bounds test distinct from
                        // the inclusive closest-point test. Different vertices
                        // can satisfy the two conditions.
                        if (!interior && TableClearance(p-center,half)<0f) interior=true;
                        if (!contact && bounds.Contains(p) &&
                            (hull.ClosestPoint(p)-p).sqrMagnitude<1e-12f) contact=true;
                        if (interior && contact) return true;
                    }
                }
                return false;
            }

            // Split by the two sides of the local pinch plane. Positive
            // distances do not enter either penetration budget. The global
            // skin, table and anchor guards still apply to every trial.
            internal Vector2 BoxSideClearance(Matrix4x4 inverse, Vector3 half)
            {
                Vector2 depths = Vector2.zero;
                float radius = Mathf.Max(half.x, half.z) + .00001f;
                for (int b = 0; b < _blocks.Length; b++)
                {
                    if (Outside(_blocks[b], inverse, radius, half.y + .00001f) != 0) continue;
                    int end = Math.Min((b+1)*Block, _points.Count);
                    for (int i=b*Block; i<end; i++)
                    {
                        var v = inverse.MultiplyPoint3x4(_array != null ? _array[i] : _points[i]);
                        float z = Mathf.Abs(v.z) - half.z;
                        if (z >= 0) continue;
                        float d = Mathf.Max(z, Mathf.Max(Mathf.Abs(v.x)-half.x, Mathf.Abs(v.y)-half.y));
                        if (v.z < 0) depths.x = Mathf.Min(depths.x, d);
                        else depths.y = Mathf.Min(depths.y, d);
                    }
                }
                return depths;
            }

            // Both finger thresholds are non-positive. A positive reserve
            // expands the candidate bounds; subtract it only after projection.
            internal float FingerGap(GraspGeometryTarget prop, Matrix4x4 delta, bool compound = false)
            {
                float reserve = prop.FingerStopOffsetM;
                if (reserve <= 0f) return Prop(prop, delta);
                // Preserve the full signed margin on compound grips. Their
                // rail or blade clearance is evaluated separately from the
                // handle at both the live pose and the joint anchor.
                if (compound && prop.shape == GraspGeometryTarget.SurfaceShape.Box && prop.gripSpacingM > 0)
                {
                    // The slab and both grips fit inside this hull. Use the
                    // best signed distance seen so far, even when positive.
                    var half = prop.boxSizeM * .5f;
                    half.y += prop.gripSizeM.y;
                    return Minimum(prop, prop.transform.worldToLocalMatrix * delta,
                        Vector3.zero, half, float.PositiveInfinity, true) - reserve;
                }
                // A cylindrical handle has a separate tool guard. Its enclosing
                // box also bounds signed distance from below, even inside the
                // rim. Keep the full minimum (including positive distances).
                if (compound && prop.shape == GraspGeometryTarget.SurfaceShape.Cylinder &&
                    prop.SolidProfile == null)
                    return Minimum(prop, prop.transform.worldToLocalMatrix * delta, Vector3.zero,
                        prop.DimensionsM * .5f, float.PositiveInfinity, true) - reserve;
                if (compound) return MeasurePropClearance(prop, _points, delta) - reserve;
                return Prop(prop, delta, reserve) - reserve;
            }

            internal float Prop(GraspGeometryTarget prop, Matrix4x4 delta, float reserve = 0f)
            {
                if (prop.shape == GraspGeometryTarget.SurfaceShape.Plane)
                    return Mathf.Min(reserve, MeasurePropClearance(prop, _points, delta));
                Vector3 half = prop.DimensionsM * .5f;
                if (prop.SolidProfile != null)
                {
                    // The neck may extend above the nominal cylindrical body.
                    foreach (var row in prop.SolidProfile)
                    {
                        half.x = half.z = Mathf.Max(half.x, row.y);
                        half.y = Mathf.Max(half.y, Mathf.Abs(row.x));
                    }
                }
                if (prop.shape == GraspGeometryTarget.SurfaceShape.Box && prop.gripSpacingM > 0)
                    half.y += prop.gripSizeM.y;
                return Minimum(prop, prop.transform.worldToLocalMatrix * delta, Vector3.zero,
                    half + Vector3.one * reserve, reserve);
            }

            float Minimum(GraspGeometryTarget prop, Matrix4x4 m, Vector3 center, Vector3 half,
                float minimum = 0f, bool fullGrip = false)
            {
                bool table = ReferenceEquals(prop, null);
                bool sphere = !table && prop.shape == GraspGeometryTarget.SurfaceShape.Sphere;
                float reachSquared = table ? 0f : prop.DimensionsM.sqrMagnitude;
                bool profile = !table && prop.shape==GraspGeometryTarget.SurfaceShape.Cylinder &&
                    prop.SolidProfile!=null;
                // Prop expands the profile hull by any positive reserve first.
                float radialLimit = half.x + .00001f;
                float nearestSquared = float.PositiveInfinity;
                // abs(M) * halfExtent conservatively encloses any rotated block.
                // Pad only the broad phase for rounding. Test original vertices.
                Vector3 x = new Vector3(Mathf.Abs(m.m00), Mathf.Abs(m.m01), Mathf.Abs(m.m02));
                Vector3 y = new Vector3(Mathf.Abs(m.m10), Mathf.Abs(m.m11), Mathf.Abs(m.m12));
                Vector3 z = new Vector3(Mathf.Abs(m.m20), Mathf.Abs(m.m21), Mathf.Abs(m.m22));
                for (int b = 0; b < _blocks.Length; b++)
                {
                    var p = m.MultiplyPoint3x4(_blocks[b].center) - center;
                    var e = _blocks[b].extents;
                    float margin = fullGrip ? Mathf.Max(0f,minimum) : 0f;
                    if (Mathf.Abs(p.x) > half.x + Vector3.Dot(x,e) + .00001f + margin ||
                        Mathf.Abs(p.y) > half.y + Vector3.Dot(y,e) + .00001f + margin ||
                        Mathf.Abs(p.z) > half.z + Vector3.Dot(z,e) + .00001f + margin) continue;
                    int first = b * Block;
                    int end = Math.Min(first + Block, _points.Count);
                    for (int i = first; i < end; i++)
                    {
                        Vector3 v = m.MultiplyPoint3x4(_array != null ? _array[i] : _points[i]);
                        if (profile && (Mathf.Abs(v.y)>half.y+.00001f ||
                            v.x*v.x+v.z*v.z>radialLimit*radialLimit)) continue;
                        if (fullGrip && TableClearance(v, half) > minimum + .00001f) continue;
                        if (table) minimum = Mathf.Min(minimum, TableClearance(v - center, half));
                        else if (sphere) nearestSquared = Mathf.Min(nearestSquared, v.sqrMagnitude);
#if UNITY_EDITOR
                        else if (v.sqrMagnitude <= reachSquared && prop.TryProjectLocal(v, out var projected, out var normal, out float d))
                        {
                            if (trace != null && trace.stage == "prop" && trace.prop == prop && d < minimum)
                            {
                                trace.vertex = i; trace.local = v; trace.surface = projected;
                                trace.normal = normal; trace.signed = d;
                            }
                            minimum = Mathf.Min(minimum, d);
                        }
#else
                        else if (v.sqrMagnitude <= reachSquared && prop.TryProjectLocal(v, out _, out _, out float d))
                            minimum = Mathf.Min(minimum, d);
#endif
                    }
                }
                return sphere ? Mathf.Min(minimum, Mathf.Sqrt(nearestSquared) - prop.sphereRadiusM) : minimum;
            }
        }

        internal static float MeasureTableClearance(Bounds table, IReadOnlyList<Vector3> vertices,
            Matrix4x4 wristDelta)
        {
            float minimum = float.PositiveInfinity;
            Vector3 center = table.center;
            Vector3 extents = table.extents;
            for (int i = 0; i < vertices.Count; i++)
                minimum = Mathf.Min(minimum, TableClearance(wristDelta.MultiplyPoint3x4(vertices[i]) - center, extents));
            return minimum;
        }

        internal static float TableClearance(Vector3 fromCenter, Vector3 extents) =>
            Mathf.Max(Mathf.Abs(fromCenter.x) - extents.x,
                Mathf.Max(Mathf.Abs(fromCenter.y) - extents.y, Mathf.Abs(fromCenter.z) - extents.z));

        internal static float MeasurePropClearance(IReadOnlyList<GraspGeometryTarget> targets,
            IReadOnlyList<Vector3> vertices, Matrix4x4 wristDelta, bool fingerSweep=false)
        {
            float minimum = float.PositiveInfinity;
            // Only reserve wall clearance when closing a finger. Report
            // unmodified signed distances to the physics and recording paths.
            foreach (GraspGeometryTarget target in targets)
                minimum = Mathf.Min(minimum, MeasurePropClearance(target, vertices, wristDelta)
                    - (fingerSweep ? target.FingerStopOffsetM : 0f));
            return minimum;
        }

        internal static float MeasurePropClearance(GraspGeometryTarget target,
            IReadOnlyList<Vector3> vertices, Matrix4x4 wristDelta)
        {
            Matrix4x4 toObject = target.transform.worldToLocalMatrix * wristDelta;
            float minimum = float.PositiveInfinity;
            if (target.shape == GraspGeometryTarget.SurfaceShape.Sphere)
            {
                for (int i = 0; i < vertices.Count; i++)
                    minimum = Mathf.Min(minimum, toObject.MultiplyPoint3x4(vertices[i]).sqrMagnitude);
                return Mathf.Sqrt(minimum) - target.sphereRadiusM;
            }

            bool cylinder = target.shape == GraspGeometryTarget.SurfaceShape.Cylinder;
            float reachSquared = target.DimensionsM.sqrMagnitude;
            for (int i = 0; i < vertices.Count; i++)
            {
                Vector3 point = toObject.MultiplyPoint3x4(vertices[i]);
                if (point.sqrMagnitude <= reachSquared && (!cylinder || !target.OutsideCylinderRange(point,minimum)) &&
                    target.TryProjectLocal(point, out _, out _, out float distance))
                    minimum = Mathf.Min(minimum, distance);
            }
            return minimum;
        }

        // The usual arm sweep moves the skin against the current prop.
        // For a carried vessel, also move the prop against the other skin.
        internal bool TryReadSweepSkin(out Vector3[] skin)
        {
            skin=null;
            if(!_resolved || !ReadCurrentBakedPose(out _))return false;
            skin=_snapshotWorldVertices;
            return skin!=null && skin.Length>0;
        }

        // Reverse the proposed prop motion into the two stationary skin snapshots.
        // Only the thin solid pen and the die use this check. Do not average
        // distances across digits: retreat on one side cannot pay for intrusion on another.
        internal static bool ClearsInHandMotion(GraspGeometryTarget prop, IReadOnlyList<Vector3> skin,
                                                 Pose goal)
        {
            if (!prop || skin == null || skin.Count == 0 || prop.wallM > 0f) return false;
            var t = prop.transform;
            float radius = prop.DimensionsM.magnitude * .5f;
            var origin = t.position;
            var initialRotation = t.rotation;
            float travel = Vector3.Distance(origin, goal.position);
            float arc = Quaternion.Angle(initialRotation, goal.rotation) * Mathf.Deg2Rad;
            float length = travel + arc * (radius + travel);
            if (!float.IsFinite(length) || length > .05f) return false;
            var current = t.worldToLocalMatrix;
            int count = Mathf.Max(1, Mathf.CeilToInt(length / .00025f));
            float reach = radius + travel;
            for (int i = 0; i < skin.Count; i++)
            {
                var point = skin[i];
                var start = current.MultiplyPoint3x4(point);
                if (start.sqrMagnitude > reach * reach) continue;
                if (!prop.TryProjectLocal(start, out _, out _, out float gap)) return false;
                if (gap > length) continue;
                float floor = Mathf.Min(0f, gap);
                for (int n = 1; n <= count; n++)
                {
                    float u = (float)n / count;
                    var rotation = Quaternion.Slerp(initialRotation, goal.rotation, u);
                    var local = Quaternion.Inverse(rotation) * (point - Vector3.Lerp(origin, goal.position, u));
                    if (!prop.TryProjectLocal(local, out _, out _, out float next) ||
                        !float.IsFinite(next) || next < floor - .000001f) return false;
                }
            }
            return true;
        }

        // Allow for sub-step tracking error and the corners of the 32 wall panels.
        const float VesselMargin = .0012f;
        internal static bool VesselSweepClear(GraspGeometryTarget vessel, Vector3[] skin, Matrix4x4 nextToLocal)
        {
            if (skin == null || skin.Length == 0 || vessel.wallM <= 0) return false;
            return VesselRangeClear(vessel, skin, vessel.transform.worldToLocalMatrix, nextToLocal, 0, skin.Length);
        }

        static bool VesselRangeClear(GraspGeometryTarget vessel, Vector3[] skin, Matrix4x4 current,
            Matrix4x4 nextToLocal, int first, int limit)
        {
            const float margin = VesselMargin;
            float radius = vessel.cylinderRadiusM + margin;
            float half = vessel.cylinderHeightM * .5f + margin;
            for (int i=first; i<limit; ++i)
            {
                var point = skin[i];
                Vector3 end = nextToLocal.MultiplyPoint3x4(point);
                Vector3 start = current.MultiplyPoint3x4(point);
                if ((end.y > half && start.y > half) || (end.y < -half && start.y < -half) ||
                    (end.x > radius && start.x > radius) || (end.x < -radius && start.x < -radius) ||
                    (end.z > radius && start.z > radius) || (end.z < -radius && start.z < -radius)) continue;
                // A large relative step can cross an entire thin wall. Use
                // the signed shell distance and allow retreat from contact.
                if (!vessel.TryProjectLocal(start, out _, out _, out float initial)) return false;
                float length = (end-start).magnitude;
                if (initial > length+margin) continue;
                int samples = Mathf.Max(1, Mathf.CeilToInt(length/(.5f*vessel.wallM)));
                float floor = Mathf.Min(initial,margin);
                for (int j=1; j<=samples; j++)
                {
                    var sample = Vector3.Lerp(start,end,(float)j/samples);
                    if (!vessel.TryProjectLocal(sample,out _,out _,out float clearance) ||
                        clearance < floor-.000001f) return false;
                }
            }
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

            if (!EnsureAcceptedSnapshot(epoch, revision, out reason))
                return InvalidateAll(reason, samples);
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
            if (!EnsureAcceptedSnapshot(epoch, revision, out reason))
                return InvalidateAll(reason, samples);
            return ProjectSnapshot(target, samples, preferredSignedDistanceM);
        }

        internal bool TrySampleObjectClearance(GraspGeometryTarget target, long epoch,
            long revision, out SkinSample[] samples, out float minimumHandDistanceM,
            out float minimumOtherSkinDistanceM, out int supportMask,
            float supportGapM = 0f, float oppositionLimit = -1f)
        {
            minimumHandDistanceM = float.NaN;
            minimumOtherSkinDistanceM = float.NaN;
            supportMask = 0;
            if (!ValidateTargetAndRig(target, out string reason) ||
                !target.TryValidate(out reason) ||
                !EnsureAcceptedSnapshot(epoch, revision, out reason))
            {
                samples = NewSamples();
                return InvalidateAll(reason, samples);
            }

            DeskProp prop = null;
            if (_deskProps != null && _deskProps.TryGetValue(target, out prop))
            {
                RefreshDeskProp(target, prop);
                if (prop.Samples != null && prop.SamplePoseStamp == _bakedPoseStamp &&
                    prop.SupportGap == supportGapM && prop.OppositionLimit == oppositionLimit)
                {
                    samples = prop.Samples;
                    minimumHandDistanceM = prop.Minimum;
                    minimumOtherSkinDistanceM = prop.MinimumOther;
                    supportMask = prop.SupportMask;
                    return true;
                }
            }

            samples = NewSamples();
            // Measure penetration on the whole hand, independently of the
            // finger surfaces that supply opposed contacts for the grasp.
            bool findSupports = supportGapM > 0f;
            if (findSupports)
                foreach (var supports in _graspSupports)
                    supports.Clear();
            var toLocal = target.transform.worldToLocalMatrix;
            var closest = new[] { -1, -1, -1, -1, -1 };
            var distances = new[] { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity,
                float.PositiveInfinity, float.PositiveInfinity };
            minimumHandDistanceM = float.PositiveInfinity;
            minimumOtherSkinDistanceM = float.PositiveInfinity;
            bool cylinder = target.shape == GraspGeometryTarget.SurfaceShape.Cylinder;
            for (int i = 0; i < _snapshotWorldVertices.Length; i++)
            {
                Vector3 local = toLocal.MultiplyPoint3x4(_snapshotWorldVertices[i]);
                int finger = _fingerByVertex[i];
                if (cylinder)
                {
                    // Keep all candidates for support, not just the nearest
                    // vertex. Other skin includes every non-thumb/index point.
                    float limit = minimumOtherSkinDistanceM;
                    if (finger>=0)
                        limit=Mathf.Max(limit,Mathf.Max(distances[finger],supportGapM));
                    if (target.OutsideCylinderRange(local,limit)) continue;
                }
                if (!target.TryProjectLocal(local, out _, out Vector3 normal, out float distance) ||
                    !IsFinite(distance))
                    continue;
                minimumHandDistanceM = Mathf.Min(minimumHandDistanceM, distance);
                if (finger != (int)FingerContactFinger.Thumb && finger != (int)FingerContactFinger.Index)
                    minimumOtherSkinDistanceM = Mathf.Min(minimumOtherSkinDistanceM, distance);
                if (finger >= 0 && distance < distances[finger])
                {
                    distances[finger] = distance;
                    closest[finger] = i;
                }
                if (findSupports && finger >= 0 && distance <= supportGapM)
                    _graspSupports[finger].Add(new SurfaceSupport(i, distance, normal));
            }
            if (findSupports)
            {
                System.Span<int> nearest = stackalloc int[5];
                closest.AsSpan().CopyTo(nearest);
                supportMask = SelectOpposingSupports(oppositionLimit, closest);
                for (int i=0; i<5; i++)
                    if (nearest[i]>=0 && nearest[i]!=closest[i])
                        samples[i].DeeperDistalVertex = nearest[i];
            }
            bool complete = IsFinite(minimumHandDistanceM) && IsFinite(minimumOtherSkinDistanceM);
            for (int finger = 0; finger < closest.Length; finger++)
            {
                int vertex = closest[finger];
                if (vertex < 0)
                {
                    InvalidSample("no_distal_skin_vertex", ref samples[finger]);
                    complete = false;
                    continue;
                }
                if (!target.TryProject(_snapshotWorldVertices[vertex], out var projection))
                {
                    InvalidSample(projection.InvalidReason, ref samples[finger]);
                    complete = false;
                    continue;
                }
                ReadVertex(ref samples[finger], vertex, projection);
            }
            if (complete && prop != null)
            {
                prop.SamplePoseStamp = _bakedPoseStamp;
                prop.SupportGap = supportGapM;
                prop.OppositionLimit = oppositionLimit;
                prop.Samples = samples;
                prop.Minimum = minimumHandDistanceM;
                prop.MinimumOther = minimumOtherSkinDistanceM;
                prop.SupportMask = supportMask;
            }
            return complete;
        }

        int SelectOpposingSupports(float oppositionLimit, int[] closest)
        {
            const int thumbIndex = (int)FingerContactFinger.Thumb;
            const int indexMask = 1 << (int)FingerContactFinger.Index;
            int bestMask = 0;
            int bestCount = 0;
            float bestGap = float.PositiveInfinity;
            float bestTotal = float.PositiveInfinity;
            foreach (var thumb in _graspSupports[thumbIndex])
            {
                int mask = 1 << thumbIndex;
                int count = 0;
                float gap = thumb.GapM;
                float total = gap;
                bool hasOpposition = false;
                for (int finger = thumbIndex + 1; finger < _graspSupports.Length; finger++)
                {
                    int vertex = -1;
                    float nearest = float.PositiveInfinity;
                    bool opposed = false;
                    foreach (var support in _graspSupports[finger])
                    {
                        float dot = Vector3.Dot(thumb.Normal, support.Normal);
                        bool strongOpposition = dot <= oppositionLimit;
                        if (dot >= 0f || (opposed && !strongOpposition) ||
                            (opposed == strongOpposition && support.GapM >= nearest))
                            continue;
                        nearest = support.GapM;
                        vertex = support.Vertex;
                        opposed = strongOpposition;
                    }
                    if (vertex < 0)
                        continue;
                    _opposingVertices[finger] = vertex;
                    mask |= 1 << finger;
                    count++;
                    hasOpposition |= opposed;
                    gap = Mathf.Max(gap, nearest);
                    total += nearest;
                }
                // A wrap can include neighbouring faces of a cylinder. It
                // still needs at least one pair with strong opposition.
                if (!hasOpposition || count < bestCount)
                    continue;
                int indexPriority = (mask & indexMask).CompareTo(bestMask & indexMask);
                if (count == bestCount && (indexPriority < 0 ||
                    (indexPriority == 0 && (gap > bestGap || (gap == bestGap && total >= bestTotal)))))
                    continue;
                bestMask = mask;
                bestCount = count;
                bestGap = gap;
                bestTotal = total;
                closest[thumbIndex] = thumb.Vertex;
                for (int finger = thumbIndex + 1; finger < _graspSupports.Length; finger++)
                    if ((mask & (1 << finger)) != 0)
                        closest[finger] = _opposingVertices[finger];
            }
            return bestMask;
        }

        // Reuse the accepted skin snapshot. If the closest vertex switched,
        // sweep the old vertex to its own current position, never between
        // two unrelated points on a moving fingertip.
        internal bool TryReadSnapshotVertex(long epoch,long revision,int vertex,int finger,out Vector3 world)
        {
            world=default;
            if(!_hasAcceptedSnapshot || epoch!=_snapshotEpoch || revision!=_snapshotRevision ||
                _snapshotWorldVertices==null || (uint)vertex>=(uint)_snapshotWorldVertices.Length ||
                _fingerByVertex[vertex]!=finger) return false;
            world=_snapshotWorldVertices[vertex];
            return IsFinite(world.x) && IsFinite(world.y) && IsFinite(world.z);
        }

        // Query the accepted pose only. Re-baking here would invalidate the
        // contact identity used for this physics step.
        internal bool ClearsSnapshotSegment(long epoch,long revision,Ray ray,float length,float radius)
        {
            if(!_hasAcceptedSnapshot || epoch!=_snapshotEpoch || revision!=_snapshotRevision ||
                _snapshotWorldVertices==null || _snapshotWorldVertices.Length==0) return false;
            float limit=radius*radius;
            foreach(var vertex in _snapshotWorldVertices)
            {
                var offset=vertex-ray.origin;
                float axial=Mathf.Clamp(Vector3.Dot(offset,ray.direction),0,length);
                if(!((offset-axial*ray.direction).sqrMagnitude>limit)) return false;
            }
            return true;
        }

        List<int> _palmPatch;

        // Read only after the caller verified a current successful desk sample.
        // No new bake, input submission or mutation of the contact solver.
        public bool TryReadPalmPatch(GraspGeometryTarget target, out Vector3 point, out float gap)
        {
            point = default;
            gap = float.PositiveInfinity;
            if (!_hasAcceptedSnapshot || _snapshotWorldVertices == null || !target ||
                !skinRenderer || !palmReference || !_resolved) return false;
            if (_palmPatch == null)
            {
                var weights = skinRenderer.sharedMesh.boneWeights;
                var bones = skinRenderer.bones;
                _palmPatch = new List<int>();
                for (int i = 0; i < weights.Length; ++i)
                {
                    int b = DominantBoneIndex(weights[i]);
                    if ((uint)b < bones.Length && bones[b] == palmReference) _palmPatch.Add(i);
                }
            }
            var local = target.transform.worldToLocalMatrix;
            foreach (int i in _palmPatch)
            {
                if (i >= _snapshotWorldVertices.Length) return false;
                Vector3 v = _snapshotWorldVertices[i];
                if (!target.TryProjectLocal(local.MultiplyPoint3x4(v), out _, out _, out float distance)
                    || !IsFinite(distance) || distance >= gap) continue;
                gap = distance;
                point = v;
            }
            return IsFinite(gap);
        }

        internal Mesh BakedSkinMesh => _bakedMesh;

        internal bool TryReadAcceptedSkin(long epoch,long revision,out IReadOnlyList<Vector3> vertices)
        {
            vertices=null;
            if(!EnsureAcceptedSnapshot(epoch,revision,out _))return false;
            vertices=_snapshotWorldVertices;
            return vertices!=null && vertices.Count!=0;
        }

        bool EnsureAcceptedSnapshot(long epoch, long revision, out string reason)
        {
            reason = string.Empty;
            if (epoch <= 0 || revision <= 0)
            {
                reason = "invalid_source_epoch";
                return false;
            }
            if (_hasAcceptedSnapshot && _snapshotEpoch == epoch && _snapshotRevision == revision)
                return true;
            // A failed newer bake must not leave an older accepted key reusable.
            InvalidateAcceptedSnapshot();
            if (!ReadCurrentBakedPose(out reason))
                return false;
            _snapshotEpoch = epoch;
            _snapshotRevision = revision;
            _hasAcceptedSnapshot = true;
            return true;
        }

        /// <summary>Discard the keyed mesh snapshot after a source revocation or reset.</summary>
        public void InvalidateAcceptedSnapshot()
        {
            _hasAcceptedSnapshot = false;
            _snapshotEpoch = 0;
            _snapshotRevision = 0;
        }

        /// <summary>Projects the same distal-skin vertex in a newer accepted pose.</summary>
        public bool TryProjectAcceptedDistalVertex(GraspGeometryTarget target, long epoch, long revision,
            FingerContactFinger finger, int vertexIndex, out SkinSample sample)
        {
            sample = NewSample(finger);
            if (!target || !_hasAcceptedSnapshot || _snapshotEpoch != epoch || _snapshotRevision != revision)
                return InvalidSample("missing_accepted_skin_snapshot", ref sample);
            if ((uint)finger >= (uint)_tipPaths.Length || vertexIndex < 0 ||
                vertexIndex >= _fingerByVertex.Length || _fingerByVertex[vertexIndex] != (int)finger)
                return InvalidSample("invalid_distal_skin_vertex", ref sample);
            if (!target.TryProject(_snapshotWorldVertices[vertexIndex], out var projection))
                return InvalidSample(projection.InvalidReason, ref sample);

            ReadVertex(ref sample, vertexIndex, projection);
            return true;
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

        bool ReadCurrentBakedPose(out string reason)
        {
            if (_deskProps == null)
                return BakeWorldSnapshot(out reason);
            int stamp = ReadDeskPoseStamp();
            reason = string.Empty;
            if (_bakedPoseStamp == stamp)
                return true;
            if (!BakeWorldSnapshot(out reason))
                return false;
            _bakedPoseStamp = stamp;
            return true;
        }

        // Read only distal vertices for compound task colliders. Use the
        // exact same bake and world-space projection as R19 geometry queries.
        internal bool ReadDistalSkin(List<Vector3> points, List<int> fingers)
        {
            points.Clear();
            fingers.Clear();
            if (!skinRenderer || !skinRenderer.enabled || (!_resolved && !TryResolve(out _)) ||
                !BakeWorldSnapshot(out _)) return false;
            for (int i = 0; i < _fingerByVertex.Length; ++i)
            {
                if (_fingerByVertex[i] < 0) continue;
                points.Add(_snapshotWorldVertices[i]);
                fingers.Add(_fingerByVertex[i]);
            }
            return points.Count > 0;
        }

        bool BakeWorldSnapshot(out string reason)
        {
            // Sweep reads share this buffer with keyed contact observations.
            InvalidateAcceptedSnapshot();
            reason = string.Empty;
            _bakedPoseStamp = -1;

            if (_bakedMesh == null)
            {
                _bakedMesh = new Mesh { name = "ElenaContactReadback_" + hand };
                _bakedMesh.MarkDynamic();
            }

            skinRenderer.BakeMesh(_bakedMesh, true);
            _bakedSnapshotCount++;
            _bakedVertices.Clear();
            _bakedMesh.GetVertices(_bakedVertices);
            _normalsPending = true;
            if (_bakedVertices.Count != _fingerByVertex.Length)
            {
                reason = "baked_vertex_count_mismatch";
                return false;
            }

            if (_snapshotWorldVertices == null || _snapshotWorldVertices.Length != _bakedVertices.Count)
                _snapshotWorldVertices = new Vector3[_bakedVertices.Count];
            var skin = skinRenderer.transform;
            _snapshotNormalMatrix = skin.localToWorldMatrix.inverse.transpose;
            // Match TransformPoint's native arithmetic. Sub-millimetre pad
            // projections are also inputs to the next grip adjustment.
            _bakedVertices.CopyTo(_snapshotWorldVertices);
            skin.TransformPoints(_snapshotWorldVertices);
            return true;
        }

        bool ProjectSnapshot(GraspGeometryTarget target, SkinSample[] samples,
            float preferredSignedDistanceM)
        {
            var batch = new GraspGeometryTarget.ProjectionBatch(target);
            System.Span<float> bestAbsoluteDistance = stackalloc float[5];
            var bestProjection = _closest;
            System.Span<int> bestIndex = stackalloc int[5];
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
                if (!batch.TryProject(worldPoint, out GraspGeometryTarget.Projection projection))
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
                ReadVertex(ref samples[finger], bestIndex[finger], bestProjection[finger]);
            }
            return allValid;
        }

        bool ProjectFingerSnapshot(GraspGeometryTarget target, int finger,
                                   ref SkinSample sample)
        {
            var batch = new GraspGeometryTarget.ProjectionBatch(target);
            float bestAbsoluteDistance = float.PositiveInfinity;
            GraspGeometryTarget.Projection bestProjection = default;
            int bestIndex = -1;
            for (int i = 0; i < _snapshotWorldVertices.Length; i++)
            {
                if (_fingerByVertex[i] != finger)
                    continue;
                if (!batch.TryProject(_snapshotWorldVertices[i], out var projection))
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
            ReadVertex(ref sample, bestIndex, bestProjection);
            return true;
        }

        void ReadVertex(ref SkinSample sample, int vertex, GraspGeometryTarget.Projection projection)
        {
            // Sweeps only require positions. Fetch normals on the first
            // published vertex and reuse until the next actual BakeMesh.
            if (_normalsPending)
            {
                _bakedNormals.Clear();
                _bakedMesh.GetNormals(_bakedNormals);
                _snapshotHasNormals = _bakedNormals.Count == _bakedVertices.Count;
                _normalsPending = false;
            }
            sample.Valid = true;
            sample.TipBonePath = _tipPaths[(int)sample.Finger];
            sample.HandSurfaceWorldM = _snapshotWorldVertices[vertex];
            // Clearance sweeps use positions alone. Transform only published
            // contact normals, with the matrix from that exact baked pose.
            sample.HandSurfaceNormalWorld = _snapshotHasNormals && _bakedNormals[vertex].sqrMagnitude > 1e-10f
                ? _snapshotNormalMatrix.MultiplyVector(_bakedNormals[vertex]).normalized
                : Vector3.zero;
            sample.SourceVertexIndex = vertex;
            sample.Surface = projection;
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

        static int FingerForBone(string boneName, IReadOnlyList<string> distalNames)
        {
            for (int i = 0; i < distalNames.Count; i++)
                if (ElenaNativeRigProfile.MatchesBone(boneName, distalNames[i]))
                    return i;
            return -1;
        }

        internal static int DominantBoneIndex(BoneWeight weight)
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
