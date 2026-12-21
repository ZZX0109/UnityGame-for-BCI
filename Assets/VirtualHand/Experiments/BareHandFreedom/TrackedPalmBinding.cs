using System;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    // The Elena mesh and XR use different pivots. Move the centres of rotation and
    // scale their skin in the bind frame together, never stretch a posed chain.
    internal sealed class TrackedPalmBinding
    {
        // Centres of the finger cross sections in the ElenaPalms bind mesh, mm.
        // +X towards thumb, +Y dorsal, +Z towards middle finger. Mirrored once.
        static readonly Vector3[] Landmarks =
        {
            new Vector3(29,-19,34), new Vector3(53,-24,79), new Vector3(64,-26,98), new Vector3(77,-31,124),
            new Vector3(24,-5,109), new Vector3(27,-3,151), new Vector3(29,-2,177), new Vector3(30,-3,205),
            new Vector3(-3,-4,109), new Vector3(-6,-6,155), new Vector3(-7,-9,179), new Vector3(-9,-11,215),
            new Vector3(-24,-5,102), new Vector3(-33,-7,147), new Vector3(-38,-10,170), new Vector3(-43,-13,199),
            new Vector3(-44,-8,88), new Vector3(-60,-6,120), new Vector3(-67,-6,136), new Vector3(-77,-9,155)
        };
        const int SampleCount = 12;
        readonly Transform[] joints = new Transform[BareHandJointFrame.JointCount];
        readonly Matrix4x4[] toBone = new Matrix4x4[26];
        readonly int[] boneIndices = new int[26];
        readonly Matrix4x4[] rest = new Matrix4x4[15];
        readonly float[] lengths = new float[15];
        readonly Vector3[] offsets = new Vector3[26];
        readonly Mesh display;
        readonly Mesh graft;
        readonly int[] shared;
        readonly Matrix4x4[] graftBinds;
        readonly Matrix4x4 graftToPalm;
        readonly Matrix4x4[] binds;
        readonly Matrix4x4 meshToPalm;
        readonly Matrix4x4 thumbBase;
        readonly Transform thenar;
        readonly Pose restThenar;
        Vector3 saddle,thumbAxis;
        readonly int thumbBaseIndex;
        readonly float sign;
        int samples;
        float width, length;
        double previousTime = double.NaN;
        internal int Samples => samples;
        internal float ContactWidth { get; private set; }

        readonly WristCalibration.Side profile;
        internal TrackedPalmBinding(Transform[] hierarchy, SkinnedMeshRenderer renderer,
                                    SkinnedMeshRenderer forearm, bool left,WristCalibration.Side profile=null)
        {
            this.profile=profile;
            sign = left ? 1f : -1f;
            var bones = renderer.bones;
            // Only the temporary mesh created by UpperLimbWristSkinBend may be edited.
            display = renderer.sharedMesh;
            graft = forearm.sharedMesh;
            if (!display.name.EndsWith(" (wrist bend skin)", StringComparison.Ordinal) ||
                !graft.name.EndsWith(" (wrist bend skin)", StringComparison.Ordinal))
                throw new InvalidOperationException("Expected a runtime wrist skin.");
            binds = display.bindposes;
            for (int i = 0; i < joints.Length; i++)
            {
                joints[i] = BareHandSkin.FindBone(hierarchy, XRHandJointIDUtility.FromIndex(i));
                boneIndices[i] = Array.IndexOf(bones, joints[i]);
            }
            var wrist = joints[0];
            graftBinds = graft.bindposes;
            var forearmBones = forearm.bones;
            shared = Array.ConvertAll(forearmBones, t => Array.IndexOf(bones, t));
            graftToPalm = binds[boneIndices[0]].inverse * graftBinds[Array.IndexOf(forearmBones, wrist)];
            BareHandSkin.TryPalmRotation(joints[12].position - wrist.position,
                joints[22].position - joints[7].position, left, out Quaternion palm);
            var reflection = Matrix4x4.Scale(new Vector3(sign, 1, 1));
            var world = Matrix4x4.TRS(wrist.position, palm, Vector3.one) * reflection;
            meshToPalm = world.inverse * wrist.localToWorldMatrix * binds[boneIndices[0]];
            thumbBaseIndex = Array.FindIndex(bones, t => t && t.name == "thumb_base.R_03");
            thenar=bones[thumbBaseIndex];
            restThenar=new Pose(thenar.localPosition,thenar.localRotation);
            thumbBase = thenar.worldToLocalMatrix * world;
            for (int f = 0; f < 5; f++)
            {
                int j = 2 + f * 5;
                if (f > 0)
                {
                    Transform metacarpal = joints[j - 1];
                    toBone[j - 1] = metacarpal.worldToLocalMatrix *
                        Matrix4x4.Translate(metacarpal.position - wrist.position) * world;
                }
                for (int k = 0; k < 3; k++, j++)
                {
                    var t = joints[j];
                    Quaternion basis = Quaternion.LookRotation(joints[j+1].position - t.position, palm * Vector3.up);
                    toBone[j] = t.worldToLocalMatrix * Matrix4x4.TRS(t.position, basis, Vector3.one) * reflection;
                    int i = 4*f + k;
                    Vector3 dorsal = f == 0 ? new Vector3(0.86f, 0.42f, -0.45f) : Vector3.up;
                    rest[3*f+k] = Matrix4x4.TRS(Landmarks[i] * 0.001f,
                        Quaternion.LookRotation(Landmarks[i+1] - Landmarks[i], dorsal), Vector3.one).inverse;
                }
            }
        }

        internal void Calibrate(Pose[] raw, Quaternion palm, double timestamp)
        {
            if (samples >= SampleCount || previousTime == timestamp) return;
            float w = Vector3.Distance(raw[7].position, raw[22].position);
            float l = Vector3.Distance(raw[12].position, raw[0].position);
            if (!(w>=.035f && w<=.115f && l>=.045f && l<=.14f)) return;
            for (int i = 0; i < 15; i++)
            {
                int j = 2 + 5 * (i / 3) + i % 3;
                float size = Vector3.Distance(raw[j+1].position, raw[j].position);
                if (!(size>=.008f && size<=.075f)) return;
            }

            previousTime = timestamp;
            float alpha = 1f / ++samples;
            ContactWidth += (w-ContactWidth)*alpha;
            if(profile!=null) w=profile.palmWidth.Metres(w);
            width += (w - width) * alpha;
            length += (l - length) * alpha;
            Quaternion inverse = Quaternion.Inverse(palm);
            // Base weights reach past the MCP pivot into the web. Account for
            // that overlap so the web doesn't fold into the proximal phalanx.
            var scale = Matrix4x4.Scale(new Vector3(width / 0.071f, width / 0.078f, length / 0.116f));
            var helper=thumbBase*scale;
            saddle=helper.MultiplyPoint3x4(Landmarks[0]*.001f);
            thumbAxis=helper.MultiplyVector(Landmarks[1]-Landmarks[0]);
            binds[thumbBaseIndex] = helper * meshToPalm;
            for (int f = 0; f < 5; f++)
            {
                int j = 2 + 5*f;
                if (f > 0)
                {
                    Vector3 origin = inverse * (raw[j-1].position - raw[0].position);
                    origin.x *= sign;
                    offsets[j-1] = Vector3.Lerp(offsets[j-1], origin, alpha);
                    binds[boneIndices[j-1]] = toBone[j-1] * Matrix4x4.Translate(-offsets[j-1]) * scale * meshToPalm;
                }
                float ratio=1;
                if(profile!=null && profile.fingers[f].origin!=WristCalibration.Origin.Missing)
                {
                    float chain=0;
                    for(int k=0;k<3;k++) chain+=Vector3.Distance(raw[j+k+1].position,raw[j+k].position);
                    ratio=profile.fingers[f].Metres(0)/chain;
                }
                for (int k = 0; k < 3; k++, j++)
                {
                    int i = 3*f + k;
                    float size = Vector3.Distance(raw[j+1].position, raw[j].position);
                    lengths[i] += (size*ratio - lengths[i]) * alpha;
                    float axial = lengths[i] / (0.001f * Vector3.Distance(Landmarks[4*f+k], Landmarks[4*f+k+1]));
                    float radial = width / 0.077f;
                    binds[boneIndices[j]] = toBone[j] * Matrix4x4.Scale(new Vector3(radial, radial, axial))
                        * rest[i] * meshToPalm;
                }
            }
            display.bindposes = binds;
            // The two copies of the wrist rim must have identical skin matrices,
            // including the small metacarpal influences on the forearm side.
            for (int i = 0; i < shared.Length; i++)
                if (shared[i] == thumbBaseIndex || shared[i] == boneIndices[6] ||
                    shared[i] == boneIndices[11] || shared[i] == boneIndices[16] || shared[i] == boneIndices[21])
                    graftBinds[i] = binds[shared[i]] * graftToPalm;
            graft.bindposes = graftBinds;
        }

        internal void PlacePalm(Pose[] poses, Transform space)
        {
            Vector3 wrist = joints[0].position;
            joints[1].position = wrist + space.TransformVector(poses[1].position - poses[0].position);
            // The helper carries the thenar web, not a fourth thumb joint. Anchor its
            // bind landmark at the tracked CMC and share only part of the swing.
            thenar.SetLocalPositionAndRotation(restThenar.position,restThenar.rotation);
            var axis=space.TransformVector(poses[3].position-poses[2].position);
            var swing=Quaternion.FromToRotation(thenar.TransformVector(thumbAxis),axis);
            thenar.rotation=Quaternion.Slerp(Quaternion.identity,swing,.35f)*thenar.rotation;
            var cmc=wrist+space.TransformVector(poses[2].position-poses[0].position);
            thenar.position+=cmc-thenar.TransformPoint(saddle);
            for (int j = 6; j <= 21; j += 5)
                joints[j].position = wrist + space.TransformVector(poses[j].position - poses[0].position);
        }

        internal void Place(int index, Pose[] poses, Transform space)
        {
            joints[index].position = joints[0].position + space.TransformVector(poses[index].position - poses[0].position);
        }
    }
}
