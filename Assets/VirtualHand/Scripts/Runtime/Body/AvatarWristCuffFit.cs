using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>Fits only the proximal palm mesh to the actual forearm section. Source assets and finger lengths are preserved.</summary>
    [DisallowMultipleComponent]
    public sealed class AvatarWristCuffFit : MonoBehaviour
    {
        [Serializable] public struct FitMeasurement
        {
            public string side;
            public float gainWidth, gainDepth, beforeWidth, beforeDepth, targetWidth, targetDepth;
            public int changedVertices;
        }
        public readonly List<FitMeasurement> Measurements = new List<FitMeasurement>();
        sealed class OwnedMesh { public SkinnedMeshRenderer renderer; public Mesh original, fitted; }
        readonly List<OwnedMesh> owned = new List<OwnedMesh>();
        bool applied;

        public int Apply()
        {
            if (applied) return 0;
            applied = true;
            var controller = GetComponentInChildren<FullBodyPoseController>(true);
            SkinnedMeshRenderer body = null;
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr.name == "Body") { body = smr; break; }
            if (!controller || !body) { Debug.LogWarning("[AvatarWristCuffFit] Missing body/controller", this); return 0; }
            int handRoots = 0;
            foreach (Transform root in GetComponentsInChildren<Transform>(true))
            {
                bool left = root.name == "ElenaHand_L";
                if (!left && root.name != "ElenaHand_R") continue;
                handRoots++;
                var wrist = left ? controller.leftWrist : controller.rightWrist;
                var elbow = left ? controller.leftElbow : controller.rightElbow;
                foreach (var hand in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    Fit(root, hand, body, wrist, elbow, left);
            }
            Debug.Log($"[AvatarWristCuffFit] inspected {handRoots} hand roots; fitted {owned.Count} meshes.", this);
            return owned.Count;
        }

        void Fit(Transform root, SkinnedMeshRenderer hand, SkinnedMeshRenderer body,
                 Transform bodyWrist, Transform elbow, bool left)
        {
            Mesh source = hand.sharedMesh;
            if (!source || !source.isReadable || !bodyWrist || !elbow) { Debug.LogWarning($"[AvatarWristCuffFit] {root.name}: missing/read-only mesh or arm bones", this); return; }
            Transform wrist = Find(root, "hand.R_02"), middle = Find(root, "middle_01.R_025"), index = Find(root, "index_01.R_017");
            if (!wrist || !middle || !index) { Debug.LogWarning($"[AvatarWristCuffFit] {root.name}: missing hand landmarks", this); return; }
            Vector3 forward = (middle.position - wrist.position).normalized;
            Vector3 width = Vector3.ProjectOnPlane(index.position - wrist.position, forward).normalized;
            Vector3 depth = Vector3.Cross(forward, width).normalized;
            Vector3 armAxis = (bodyWrist.position - elbow.position).normalized;
            Vector3 bodyWidth = Vector3.ProjectOnPlane(width, armAxis).normalized;
            Vector3 bodyDepth = Vector3.Cross(armAxis, bodyWidth).normalized;
            if (width.sqrMagnitude < .5f || bodyWidth.sqrMagnitude < .5f) return;
            BoneWeight[] weights = source.boneWeights;
            Vector3[] vertices = source.vertices;
            if (weights.Length != vertices.Length || hand.bones.Length != source.bindposes.Length) { Debug.LogWarning($"[AvatarWristCuffFit] {root.name}: weights/vertices {weights.Length}/{vertices.Length}, bones/bindposes {hand.bones.Length}/{source.bindposes.Length}", this); return; }
            var palmBones = new bool[hand.bones.Length];
            for (int i = 0; i < palmBones.Length; i++)
                palmBones[i] = hand.bones[i] && IsPalmSupportBone(hand.bones[i].name);
            var bodyBake = new Mesh();
            try
            {
                body.BakeMesh(bodyBake, true);
                Vector3[] bv = bodyBake.vertices;
                var targetW = new List<float>(); var targetD = new List<float>();
                foreach (int i in new HashSet<int>(bodyBake.triangles))
                {
                    Vector3 delta = body.transform.TransformPoint(bv[i]) - bodyWrist.position;
                    float axial = Vector3.Dot(delta, armAxis);
                    Vector3 radial = Vector3.ProjectOnPlane(delta, armAxis);
                    if (axial < -.028f || axial > -.012f || radial.sqrMagnitude > .05f * .05f) continue;
                    targetW.Add(Mathf.Abs(Vector3.Dot(delta, bodyWidth)));
                    targetD.Add(Mathf.Abs(Vector3.Dot(delta, bodyDepth)));
                }
                if (targetW.Count < 6) { Debug.LogWarning("[AvatarWristCuffFit] Insufficient forearm section samples; skipped.", this); return; }
                float tw = P95(targetW), td = P95(targetD);
                var maps = new Matrix4x4[hand.bones.Length];
                Matrix4x4[] bind = source.bindposes;
                for (int i = 0; i < maps.Length; i++)
                {
                    if (!hand.bones[i]) return;
                    maps[i] = hand.transform.worldToLocalMatrix * hand.bones[i].localToWorldMatrix * bind[i];
                }
                var cuffW = new List<float>(); var cuffD = new List<float>();
                var used = new HashSet<int>(source.triangles);
                foreach (int i in used)
                {
                    if (PalmWeight(weights[i], palmBones) < .7f) continue;
                    Vector3 delta = hand.transform.TransformPoint(Skin(maps, weights[i]).MultiplyPoint3x4(vertices[i])) - wrist.position;
                    float axial = Vector3.Dot(delta, forward);
                    if (axial < -.012f || axial > -.008f || delta.sqrMagnitude > .04f * .04f) continue;
                    cuffW.Add(Mathf.Abs(Vector3.Dot(delta, width)));
                    cuffD.Add(Mathf.Abs(Vector3.Dot(delta, depth)));
                }
                if (cuffW.Count < 6) { Debug.LogWarning("[AvatarWristCuffFit] Insufficient wrist-weighted cuff samples; skipped.", this); return; }
                float cw = P95(cuffW), cd = P95(cuffD);
                Debug.Log($"[AvatarWristCuffFit] {root.name}: samples {cuffW.Count}/{targetW.Count}, cuff {cw:F5}/{cd:F5}, body {tw:F5}/{td:F5}", this);
                if (Mathf.Min(cw, cd, tw, td) < .003f) return;
                float gw = Mathf.Clamp(tw / cw, 1f, 2.5f), gd = Mathf.Clamp(td / cd, 1f, 2.5f);
                Vector3[] fitted = (Vector3[])vertices.Clone();
                int changed = 0;
                foreach (int i in used)
                {
                    float palmWeight = PalmWeight(weights[i], palmBones);
                    if (palmWeight < .25f) continue;
                    Matrix4x4 skin = Skin(maps, weights[i]);
                    Vector3 delta = hand.transform.TransformPoint(skin.MultiplyPoint3x4(vertices[i])) - wrist.position;
                    float axial = Vector3.Dot(delta, forward);
                    Vector3 radial = Vector3.ProjectOnPlane(delta, forward);
                    if (axial < -.03f || axial >= .015f || radial.sqrMagnitude > .05f * .05f) continue;
                    float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.008f, .015f, axial));
                    fade *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.25f, .7f, palmWeight));
                    Vector3 offset = fade * (width * Vector3.Dot(delta, width) * (gw - 1f) + depth * Vector3.Dot(delta, depth) * (gd - 1f));
                    // Ignore sub-micrometre taper noise rather than modifying
                    // bind vertices that have no measurable surface movement.
                    if (offset.sqrMagnitude < 4e-12f || Mathf.Abs(skin.determinant) < 1e-12f) continue;
                    Vector3 bindDelta = skin.inverse.MultiplyVector(hand.transform.InverseTransformVector(offset));
                    if (!Finite(bindDelta)) continue;
                    fitted[i] += bindDelta;
                    changed++;
                }
                if (changed == 0) { Debug.LogWarning($"[AvatarWristCuffFit] {root.name}: no expansion needed or no eligible offsets", this); return; }
                Mesh clone = Instantiate(source);
                clone.name = source.name + " (Instance wrist fit)";
                clone.vertices = fitted;
                clone.RecalculateNormals(); clone.RecalculateBounds();
                hand.sharedMesh = clone;
                owned.Add(new OwnedMesh { renderer = hand, original = source, fitted = clone });
                Measurements.Add(new FitMeasurement { side = left ? "L" : "R", gainWidth = gw, gainDepth = gd,
                    beforeWidth = cw, beforeDepth = cd, targetWidth = tw, targetDepth = td, changedVertices = changed });
                Debug.Log($"[AvatarWristCuffFit] {(left ? "L" : "R")} width {cw:F4}->{tw:F4}m depth {cd:F4}->{td:F4}m gains {gw:F2}/{gd:F2}; changed {changed} vertices.", this);
            }
            finally { if (Application.isPlaying) Destroy(bodyBake); else DestroyImmediate(bodyBake); }
        }

        static Matrix4x4 Skin(Matrix4x4[] maps, BoneWeight w)
        {
            Matrix4x4 result = Matrix4x4.zero;
            for (int n = 0; n < 16; n++)
                result[n] = maps[w.boneIndex0][n] * w.weight0 + maps[w.boneIndex1][n] * w.weight1 +
                            maps[w.boneIndex2][n] * w.weight2 + maps[w.boneIndex3][n] * w.weight3;
            return result;
        }
        static float PalmWeight(BoneWeight w, bool[] palm) => (palm[w.boneIndex0] ? w.weight0 : 0f) +
            (palm[w.boneIndex1] ? w.weight1 : 0f) + (palm[w.boneIndex2] ? w.weight2 : 0f) + (palm[w.boneIndex3] ? w.weight3 : 0f);
        // This model's proximal wrist surface is weighted to the finger-base/palm
        // supports, not only hand.R. The geometry window still excludes fingertips.
        public static bool IsPalmSupportBone(string name) =>
            ElenaNativeRigProfile.MatchesBone(name, "hand.R_02") ||
            ElenaNativeRigProfile.MatchesBone(name, "hand.R.001_011") ||
            name.IndexOf("_base.", StringComparison.Ordinal) >= 0 ||
            ElenaNativeRigProfile.MatchesBone(name, "thumb_01.R_08") ||
            ElenaNativeRigProfile.MatchesBone(name, "thumb_02.R_09");
        static float P95(List<float> v) { v.Sort(); return v[Mathf.Clamp(Mathf.CeilToInt(v.Count * .95f) - 1, 0, v.Count - 1)]; }
        static bool Finite(Vector3 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        static Transform Find(Transform root, string name)
        {
            foreach (var bone in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(bone.name, name)) return bone;
            return null;
        }
        void OnDestroy()
        {
            foreach (var mesh in owned)
            {
                if (mesh.renderer && mesh.renderer.sharedMesh == mesh.fitted) mesh.renderer.sharedMesh = mesh.original;
                if (mesh.fitted) { if (Application.isPlaying) Destroy(mesh.fitted); else DestroyImmediate(mesh.fitted); }
            }
            owned.Clear();
        }
    }
}
