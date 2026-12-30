using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Body;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Distributes axial rotation over the exposed forearm skin.</summary>
    [DisallowMultipleComponent]
    public sealed class UpperLimbForearmSkinTwist : MonoBehaviour
    {
        // Four intermediate rotations keep the angular difference between
        // adjacent skin influences small, even at either end of the ROM.
        const int RollIntervals = 4;
        const float ElbowStationaryFraction = 0.10f;
        const float SeamMarginFraction = 0.035f;
        public BilateralUpperLimbController controller;
        [SerializeField] UpperLimbLabCamera labView;
        public SkinnedMeshRenderer proximalSkin;
        public SkinnedMeshRenderer leftForearmSkin;
        public SkinnedMeshRenderer rightForearmSkin;
        [SerializeField] FullBodyPoseController displayBody;

        Mesh originalMesh;
        Mesh displayMesh;
        Transform[] originalBones;
        SkinQuality originalQuality;
        Side left;
        Side right;

        public bool IsBound => displayMesh && proximalSkin && proximalSkin.sharedMesh == displayMesh;

        public void UseDisplayRig(FullBodyPoseController body)
        {
            controller = null;
            displayBody = body;
        }

        void OnEnable()
        {
            var body = controller ? controller.bodyController : displayBody;
            if (!body || !proximalSkin || !proximalSkin.sharedMesh)
                return;
            // The desktop observer may request the clothed skin before roll
            // weights are distributed. Arm-only rigs keep their own mesh.
            if (controller && labView && Application.isPlaying)
                labView.PrepareBody(body, proximalSkin);
            originalMesh = proximalSkin.sharedMesh;
            originalBones = proximalSkin.bones;
            originalQuality = proximalSkin.quality;
            if (!TryDescribe(body.leftElbow, body.leftWrist, leftForearmSkin, out left) ||
                !TryDescribe(body.rightElbow, body.rightWrist, rightForearmSkin, out right))
            {
                Debug.LogWarning("The bare forearm skin is missing a compatible elbow or connection edge.", this);
                return;
            }

            var bones = new List<Transform>(originalBones);
            var bindPoses = new List<Matrix4x4>(originalMesh.bindposes);
            AddHelpers(left, bones, bindPoses);
            AddHelpers(right, bones, bindPoses);
            BoneWeight[] skinWeights = originalMesh.boneWeights;
            Vector3[] points = originalMesh.vertices;
            var influence = new Influence[4];
            for (int i = 0; i < skinWeights.Length; i++)
            {
                BoneWeight weight = skinWeights[i];
                ReadWeights(weight, influence);
                if (Redistribute(points[i], left, influence) | Redistribute(points[i], right, influence))
                    skinWeights[i] = WriteWeights(influence);
            }
            displayMesh = Instantiate(originalMesh);
            displayMesh.name = originalMesh.name + " (distributed forearm roll)";
            displayMesh.bindposes = bindPoses.ToArray();
            displayMesh.boneWeights = skinWeights;
            proximalSkin.bones = bones.ToArray();
            proximalSkin.sharedMesh = displayMesh;
            proximalSkin.quality = SkinQuality.Bone4;
            UpdatePresentation();
        }

        void LateUpdate() => UpdatePresentation();

        void UpdatePresentation()
        {
            if (!IsBound || !controller) return;
            UpdateRoll(left, SeatedHandSide.Left);
            UpdateRoll(right, SeatedHandSide.Right);
        }

        void UpdateRoll(Side skin, SeatedHandSide side)
        {
            if (!controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame) || !frame.isValid ||
                !controller.bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry))
                return;
            float applied = frame.finalOutputAngles.forearmPronationDeg;
            float signed = side == SeatedHandSide.Left ? -applied : applied;
            ApplyRoll(skin, signed, geometry.forearmLongAxisLocal);
        }

        public void ApplyDisplayRoll(SeatedHandSide side, float signedDegrees, Vector3 axisLocal)
        {
            if (!IsBound || !displayBody) return;
            ApplyRoll(side == SeatedHandSide.Left ? left : right, signedDegrees, axisLocal);
        }

        static void ApplyRoll(Side skin, float signedDegrees, Vector3 axisLocal)
        {
            for (int i = 0; i < RollIntervals; i++)
            {
                float fraction = i / (float)RollIntervals;
                skin.helpers[i].localRotation = Quaternion.AngleAxis(
                    signedDegrees * (fraction - 1f), axisLocal);
            }
        }

        bool TryDescribe(Transform elbow, Transform wrist, SkinnedMeshRenderer graft, out Side skin)
        {
            skin = null;
            if (!elbow || !wrist || !graft || !graft.sharedMesh || graft.bones.Length == 0 ||
                graft.bones[0] != elbow)
                return false;
            int elbowIndex = Array.IndexOf(originalBones, elbow);
            int wristIndex = Array.IndexOf(originalBones, wrist);
            Matrix4x4[] basePoses = originalMesh.bindposes;
            Matrix4x4[] graftPoses = graft.sharedMesh.bindposes;
            if (elbowIndex < 0 || wristIndex < 0 || elbowIndex >= basePoses.Length ||
                wristIndex >= basePoses.Length || graftPoses.Length == 0)
                return false;

            Matrix4x4 elbowToMesh = basePoses[elbowIndex].inverse;
            Vector3 origin = elbowToMesh.MultiplyPoint3x4(Vector3.zero);
            Vector3 segment = basePoses[wristIndex].inverse.MultiplyPoint3x4(Vector3.zero) - origin;
            if (segment.sqrMagnitude <= 1e-8f) return false;

            // The graft's first ring preserves the native elbow bind matrix.
            // Keep its matching points on the original fully rotated bone.
            Matrix4x4 graftToMesh = elbowToMesh * graftPoses[0];
            Vector3 axisOverLength = segment / segment.sqrMagnitude;
            Vector2[] tags = graft.sharedMesh.uv3;
            Vector3[] graftVertices = graft.sharedMesh.vertices;
            float rim = float.PositiveInfinity;
            if (tags.Length != graftVertices.Length) return false;
            for (int i = 0; i < tags.Length; i++)
                if (tags[i] == Vector2.right)
                    rim = Mathf.Min(rim, Vector3.Dot(graftToMesh.MultiplyPoint3x4(graftVertices[i]) -
                        origin, axisOverLength));
            float end = rim - SeamMarginFraction;
            if (float.IsInfinity(end) || end <= ElbowStationaryFraction + 0.1f) return false;
            skin = new Side(elbow, elbowIndex, origin, axisOverLength, end);
            return true;
        }

        static void AddHelpers(Side skin, List<Transform> bones, List<Matrix4x4> bindPoses)
        {
            skin.firstIndex = bones.Count;
            for (int i = 0; i < RollIntervals; i++)
            {
                var helper = new GameObject(skin.elbow.name + " skin roll " + i).transform;
                helper.SetParent(skin.elbow, false);
                skin.helpers[i] = helper;
                bones.Add(helper);
                bindPoses.Add(bindPoses[skin.elbowIndex]);
            }
        }

        static bool Redistribute(Vector3 point, Side skin, Influence[] weights)
        {
            float fraction = Vector3.Dot(point - skin.origin, skin.axisOverLength);
            if (fraction >= skin.end) return false;
            int elbowSlot = Array.FindIndex(weights, value => value.weight > 0 && value.bone == skin.elbowIndex);
            if (elbowSlot < 0) return false;

            float u = Mathf.InverseLerp(ElbowStationaryFraction, skin.end, fraction);
            float sample = Mathf.SmoothStep(0f, RollIntervals, u);
            int lower = Mathf.Min(RollIntervals - 1, Mathf.FloorToInt(sample));
            float mix = sample - lower;
            int upperIndex = lower + 1 == RollIntervals ? skin.elbowIndex : skin.firstIndex + lower + 1;
            float original = weights[elbowSlot].weight;
            int spare = Array.FindIndex(weights, value => value.weight <= 0f);
            if (spare < 0 || mix <= 0.0001f || mix >= 0.9999f)
            {
                weights[elbowSlot] = new Influence(
                    mix < 0.5f ? skin.firstIndex + lower : upperIndex, original);
            }
            else
            {
                weights[elbowSlot] = new Influence(skin.firstIndex + lower, original * (1f - mix));
                weights[spare] = new Influence(upperIndex, original * mix);
            }
            return true;
        }

        static void ReadWeights(BoneWeight source, Influence[] values)
        {
            values[0] = new Influence(source.boneIndex0, source.weight0);
            values[1] = new Influence(source.boneIndex1, source.weight1);
            values[2] = new Influence(source.boneIndex2, source.weight2);
            values[3] = new Influence(source.boneIndex3, source.weight3);
        }

        static BoneWeight WriteWeights(Influence[] values)
        {
            Array.Sort(values, (a, b) => b.weight.CompareTo(a.weight));
            return new BoneWeight
            {
                boneIndex0 = values[0].bone, weight0 = values[0].weight,
                boneIndex1 = values[1].bone, weight1 = values[1].weight,
                boneIndex2 = values[2].bone, weight2 = values[2].weight,
                boneIndex3 = values[3].bone, weight3 = values[3].weight
            };
        }

        void OnDisable()
        {
            if (IsBound)
            {
                proximalSkin.sharedMesh = originalMesh;
                proximalSkin.bones = originalBones;
                proximalSkin.quality = originalQuality;
            }
            if (displayMesh) Destroy(displayMesh);
            displayMesh = null;
            DestroyHelpers(left);
            DestroyHelpers(right);
            left = null;
            right = null;
        }

        static void DestroyHelpers(Side skin)
        {
            if (skin == null) return;
            foreach (Transform helper in skin.helpers)
                if (helper) Destroy(helper.gameObject);
        }

        sealed class Side
        {
            internal readonly Transform elbow;
            internal readonly int elbowIndex;
            internal readonly Vector3 origin;
            internal readonly Vector3 axisOverLength;
            internal readonly float end;
            internal readonly Transform[] helpers = new Transform[RollIntervals];
            internal int firstIndex;

            internal Side(Transform bone, int boneIndex, Vector3 at, Vector3 axis, float endFraction)
            {
                elbow = bone;
                elbowIndex = boneIndex;
                origin = at;
                axisOverLength = axis;
                end = endFraction;
            }
        }

        readonly struct Influence
        {
            public readonly int bone;
            public readonly float weight;
            public Influence(int boneIndex, float contribution)
            {
                bone = boneIndex;
                weight = contribution;
            }
        }
    }
}
