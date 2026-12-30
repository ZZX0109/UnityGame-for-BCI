using System;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Deforms the exposed forearm and base of the palm across a shared wrist bend.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SkinnedMeshRenderer))]
    public sealed class UpperLimbWristSkinBend : MonoBehaviour
    {
        const int BendIntervals = 32;
        const float BendHalfLength = 0.034f;
        const string NativePalmName = "hand.R_02";

        [SerializeField] Transform wrist;

        SkinBinding graft;
        SkinBinding palm;
        Transform[] bendBones;
        Matrix4x4 forearmBind;
        Matrix4x4 palmBind;
        Vector3 bindWrist;
        Vector3 bindAxis;

        public bool IsBound => graft != null && graft.IsBound && palm != null && palm.IsBound;

        public void Configure(Transform wristJoint) => wrist = wristJoint;

        void OnEnable()
        {
            var graftRenderer = GetComponent<SkinnedMeshRenderer>();
            var hand = wrist ? wrist.GetComponentInChildren<HandRigDriver>(true) : null;
            var palmRenderer = hand ? hand.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            graft = SkinBinding.Read(graftRenderer);
            palm = SkinBinding.Read(palmRenderer);
            if (graft == null || palm == null || graft.PalmIndex == 0 ||
                !wrist.IsChildOf(graft.Bones[0]) || palm.Bones[palm.PalmIndex] != graft.Bones[graft.PalmIndex])
                return;

            forearmBind = graft.Binds[0];
            palmBind = graft.Binds[graft.PalmIndex];
            var fromForearm = forearmBind.inverse;
            bindWrist = fromForearm.MultiplyPoint3x4(graft.Bones[0].InverseTransformPoint(wrist.position));
            bindAxis = (bindWrist - fromForearm.MultiplyPoint3x4(Vector3.zero)).normalized;
            if (bindAxis.sqrMagnitude < 0.99f) return;

            // Both surfaces sample the same transforms in the graft mesh's bind coordinates.
            Matrix4x4 palmToGraft = palmBind.inverse * palm.Binds[palm.PalmIndex];
            bendBones = new Transform[BendIntervals - 1];
            for (int i = 0; i < bendBones.Length; i++)
            {
                var bone = new GameObject("Wrist skin bend " + (i + 1)).transform;
                bone.SetParent(transform, false);
                bendBones[i] = bone;
            }

            BindSurface(graft, Matrix4x4.identity, true);
            BindSurface(palm, palmToGraft, false);
            UpdateBendBones();
        }

        void BindSurface(SkinBinding surface, Matrix4x4 toGraft, bool isGraft)
        {
            int firstHelper = surface.Bones.Length;
            int forearmIndex = isGraft ? 0 : firstHelper + bendBones.Length;
            int boneCount = firstHelper + bendBones.Length + (isGraft ? 0 : 1);
            var bones = new Transform[boneCount];
            var binds = new Matrix4x4[boneCount];
            Array.Copy(surface.Bones, bones, firstHelper);
            Array.Copy(surface.Binds, binds, firstHelper);
            for (int i = 0; i < bendBones.Length; i++)
            {
                bones[firstHelper + i] = bendBones[i];
                binds[firstHelper + i] = toGraft;
            }
            if (!isGraft)
            {
                bones[forearmIndex] = graft.Bones[0];
                binds[forearmIndex] = forearmBind * toGraft;
            }

            var weights = surface.Original.boneWeights;
            var points = surface.Original.vertices;
            var influences = new Influence[4];
            for (int i = 0; i < weights.Length; i++)
            {
                Vector3 point = toGraft.MultiplyPoint3x4(points[i]);
                float distance = Vector3.Dot(point - bindWrist, bindAxis);
                float blend = Mathf.InverseLerp(-BendHalfLength, BendHalfLength, distance);
                float section = BendIntervals * blend;
                int sample = Mathf.FloorToInt(section);
                if (!isGraft && sample == BendIntervals) continue;
                int Index(int n) => n == 0 ? forearmIndex :
                    n >= BendIntervals ? surface.PalmIndex : firstHelper + n - 1;
                // Continuous weights on both copies of the rim, instead of snapping
                // nearby vertices to opposite sides of a 2.1 mm step during flexion.
                int index = Index(sample);
                var w = MoveWristInfluence(weights[i], isGraft, surface.PalmIndex, index, influences);
                float fraction = section - sample;
                if (fraction > 0 && w.weight3 == 0)
                {
                    float part = 0;
                    if (w.boneIndex0 == index) { part = w.weight0 * fraction; w.weight0 -= part; }
                    else if (w.boneIndex1 == index) { part = w.weight1 * fraction; w.weight1 -= part; }
                    else if (w.boneIndex2 == index) { part = w.weight2 * fraction; w.weight2 -= part; }
                    if (part > 0)
                    {
                        w.boneIndex3 = Index(sample + 1);
                        w.weight3 = part;
                        w = Sorted(w, influences);
                    }
                }
                else if (fraction >= .5f)
                    w = MoveWristInfluence(weights[i], isGraft, surface.PalmIndex, Index(sample+1), influences);
                weights[i] = w;
            }
            surface.Attach(bones, binds, weights);
        }

        // XR can solve again after LateUpdate when resolving display contacts.
        int trackedFrame = -1;
        public void RefreshTrackedBend()
        {
            if (!IsBound) return;
            UpdateBendBones();
            trackedFrame = Time.frameCount;
        }

        internal void RefreshInitialBend()
        {
            if (IsBound && trackedFrame != Time.frameCount) UpdateBendBones();
        }

        void LateUpdate() => RefreshInitialBend();

        void UpdateBendBones()
        {
            Matrix4x4 toSkin = transform.worldToLocalMatrix;
            Matrix4x4 forearm = toSkin * graft.Bones[0].localToWorldMatrix * forearmBind;
            Matrix4x4 hand = toSkin * palm.Bones[palm.PalmIndex].localToWorldMatrix * palmBind;
            Vector3 first = forearm.MultiplyPoint3x4(bindWrist - bindAxis * BendHalfLength);
            Vector3 last = hand.MultiplyPoint3x4(bindWrist + bindAxis * BendHalfLength);
            // Keep the centreline monotonic on tight bends; long handles cause a
            // reversal at the inner wrist when the hand folds onto the forearm.
            float handle = Mathf.Min(2f * BendHalfLength / 3f,
                (last-first).magnitude * .36f / Mathf.Max(.00001f,forearm.MultiplyVector(bindAxis).magnitude));
            Vector3 firstHandle = first + forearm.MultiplyVector(bindAxis) * handle;
            Vector3 lastHandle = last - hand.MultiplyVector(bindAxis) * handle;
            Quaternion forearmRotation = forearm.rotation;
            Quaternion handRotation = hand.rotation;
            Vector3 forearmScale = forearm.lossyScale;
            Vector3 handScale = hand.lossyScale;
            for (int i = 0; i < bendBones.Length; i++)
            {
                float t = (i + 1f) / BendIntervals;
                // Adjacent sections follow a rounded centerline that meets both bones tangentially.
                Vector3 firstEdge = Vector3.Lerp(first, firstHandle, t);
                Vector3 middleEdge = Vector3.Lerp(firstHandle, lastHandle, t);
                Vector3 lastEdge = Vector3.Lerp(lastHandle, last, t);
                Vector3 a = Vector3.Lerp(firstEdge, middleEdge, t);
                Vector3 b = Vector3.Lerp(middleEdge, lastEdge, t);
                Vector3 center = Vector3.Lerp(a, b, t);
                Quaternion roll = Quaternion.Slerp(forearmRotation, handRotation, t);
                Quaternion rotation = Quaternion.FromToRotation(roll * bindAxis, b - a) * roll;
                Vector3 scale = Vector3.Lerp(forearmScale, handScale, t);
                Vector3 bindCenter = bindWrist + bindAxis * Mathf.Lerp(-BendHalfLength, BendHalfLength, t);
                Transform bone = bendBones[i];
                bone.localScale = scale;
                bone.SetLocalPositionAndRotation(center - rotation * Vector3.Scale(bindCenter, scale), rotation);
            }
        }

        static BoneWeight Sorted(BoneWeight w, Influence[] influences)
        {
            influences[0] = new Influence(w.boneIndex0, w.weight0);
            influences[1] = new Influence(w.boneIndex1, w.weight1);
            influences[2] = new Influence(w.boneIndex2, w.weight2);
            influences[3] = new Influence(w.boneIndex3, w.weight3);
            return Pack(influences);
        }

        static BoneWeight MoveWristInfluence(BoneWeight original, bool graft, int palmIndex, int bendIndex,
            Influence[] influences)
        {
            influences[0] = new Influence(original.boneIndex0, original.weight0);
            influences[1] = new Influence(original.boneIndex1, original.weight1);
            influences[2] = new Influence(original.boneIndex2, original.weight2);
            influences[3] = new Influence(original.boneIndex3, original.weight3);
            int first = -1;
            for (int i = 0; i < influences.Length; i++)
            {
                var influence = influences[i];
                if (influence.Weight <= 0 || (influence.Index != palmIndex && !(graft && influence.Index == 0)))
                    continue;
                if (first < 0)
                {
                    influences[i] = new Influence(bendIndex, influence.Weight);
                    first = i;
                }
                else
                {
                    influences[first] = new Influence(bendIndex, influences[first].Weight + influence.Weight);
                    influences[i] = default;
                }
            }
            if (first < 0) return original;
            return Pack(influences);
        }

        static BoneWeight Pack(Influence[] influences)
        {
            Array.Sort(influences, (a, b) => b.Weight.CompareTo(a.Weight));
            return new BoneWeight
            {
                boneIndex0 = influences[0].Index, weight0 = influences[0].Weight,
                boneIndex1 = influences[1].Index, weight1 = influences[1].Weight,
                boneIndex2 = influences[2].Index, weight2 = influences[2].Weight,
                boneIndex3 = influences[3].Index, weight3 = influences[3].Weight
            };
        }

        void OnDisable()
        {
            graft?.Restore();
            palm?.Restore();
            if (bendBones != null)
                foreach (Transform bone in bendBones)
                    if (bone) Destroy(bone.gameObject);
            bendBones = null;
            graft = null;
            palm = null;
        }

        sealed class SkinBinding
        {
            readonly SkinnedMeshRenderer renderer;
            Mesh display;

            public readonly Mesh Original;
            public readonly Transform[] Bones;
            public readonly Matrix4x4[] Binds;
            public readonly int PalmIndex;
            public bool IsBound => display && renderer && renderer.sharedMesh == display;

            SkinBinding(SkinnedMeshRenderer renderer, Mesh mesh, Transform[] bones, Matrix4x4[] binds, int palmIndex)
            {
                this.renderer = renderer;
                Original = mesh;
                Bones = bones;
                Binds = binds;
                PalmIndex = palmIndex;
            }

            public static SkinBinding Read(SkinnedMeshRenderer renderer)
            {
                if (!renderer || !renderer.sharedMesh) return null;
                var mesh = renderer.sharedMesh;
                var bones = renderer.bones;
                var binds = mesh.bindposes;
                int palmIndex = Array.FindIndex(bones, bone => bone && bone.name == NativePalmName);
                return palmIndex >= 0 && bones.Length == binds.Length && bones[0] ?
                    new SkinBinding(renderer, mesh, bones, binds, palmIndex) : null;
            }

            public void Attach(Transform[] bones, Matrix4x4[] binds, BoneWeight[] weights)
            {
                display = Instantiate(Original);
                display.name = Original.name + " (wrist bend skin)";
                display.bindposes = binds;
                display.boneWeights = weights;
                renderer.bones = bones;
                renderer.sharedMesh = display;
            }

            public void Restore()
            {
                if (IsBound)
                {
                    renderer.sharedMesh = Original;
                    renderer.bones = Bones;
                }
                if (display) Destroy(display);
            }
        }

        readonly struct Influence
        {
            public readonly int Index;
            public readonly float Weight;

            public Influence(int index, float weight)
            {
                Index = index;
                Weight = weight;
            }
        }
    }
}
