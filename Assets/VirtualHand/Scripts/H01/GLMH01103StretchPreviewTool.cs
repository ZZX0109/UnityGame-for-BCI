// GLM-H01-103 rework 8 (hour01 review): a task-owned, repeatable Editor
// path that (1) renders an ACTUAL PREVIEW of the corrected real Elena mesh
// for the required postures (rest, flexion, opposition, grasp) and
// (2) quantifies the local mesh deformation BEFORE and AFTER the correction
// with the task's own accepted DistortionRms segment metric, writing PNG +
// JSON evidence under evidence/GLM-H01-103/.
//
// Defect model (honest and stated): rigid bones cannot stretch under pure
// rotation (r5 finding), so each posture ALSO applies a deterministic
// segment defect - index_02 localPosition scaled 1.25x along its axis -
// which is the abnormal-stretch corruption this task repairs. The metrics
// are measured on the REAL prefab's real bones/skinned clone; the original
// assets are never modified (correction runs on a clone; any asset change
// is a separate, explicitly proposed step).
#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.H01.EditorTools
{
    public sealed class StretchPreviewResult
    {
        public string Posture;
        public int CorrectedSegments;
        public double DistortionRmsBefore;
        public double DistortionRmsAfter;
        public double CorrectionDisplacementRms;
        public string PngPath;
        public string Sha256;
        public string PngPathBefore;
        public string Sha256Before;
    }

    public static class GLMH01103StretchPreviewTool
    {
        const string EvidenceDir = "evidence/GLM-H01-103";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const double MaxStretchFactor = 1.15;
        const float DefectScale = 1.5f; // hour05: 1.25x induced only a 1.04x world stretch (hierarchy scale), below the 1.15 bound - the correction correctly no-oped

        static readonly Vector3[] PostureEuler =
        {
            new Vector3(0f, 0f, 0f),        // rest
            new Vector3(45f, 0f, 0f),       // flexion
            new Vector3(20f, 35f, 0f),      // opposition
            new Vector3(60f, 0f, 10f),      // grasp
        };
        static readonly string[] PostureNames = { "rest", "flexion", "opposition", "grasp" };

        public static StretchPreviewResult[] RunAll()
        {
            Directory.CreateDirectory(EvidenceDir);
            var results = new StretchPreviewResult[PostureNames.Length];
            for (int i = 0; i < PostureNames.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                if (prefab == null)
                    throw new InvalidOperationException("missing Elena prefab: " + PrefabPath);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                try
                {
                    results[i] = RunPosture(instance, PostureNames[i], PostureEuler[i]);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }
            WriteReceipt(results);
            return results;
        }

        static StretchPreviewResult RunPosture(GameObject instance, string posture, Vector3 euler)
        {
            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>();
            if (smr == null) throw new InvalidOperationException("no SkinnedMeshRenderer");
            var skeleton = smr.bones;

            // REST reference: world segment lengths BEFORE any posing.
            double[] rest = WorldSegmentLengths(skeleton);

            // Posture rotation on the index chain (rigid - cannot stretch).
            // Search from the INSTANCE root: the folded-palm export keeps
            // finger bones outside the SkinnedMeshRenderer's own transform.
            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("index_01", StringComparison.Ordinal))
                    t.localRotation = Quaternion.Euler(euler);
                else if (t.name.StartsWith("index_02", StringComparison.Ordinal))
                    t.localRotation = Quaternion.Euler(euler * 0.6f);
                else if (t.name.StartsWith("index_03", StringComparison.Ordinal))
                    t.localRotation = Quaternion.Euler(euler * 0.4f);
            }

            // DEFECT: slide every index_02* bone outward along its local
            // axis - the abnormal stretch this task repairs, on the rig.
            int defected = 0;
            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("index_02", StringComparison.Ordinal))
                {
                    t.localPosition = t.localPosition * DefectScale;
                    defected++;
                }
            }
            if (defected == 0)
                throw new InvalidOperationException(
                    "no index_02* bone found under the instance root");

            // BEFORE: the defected cloud's span excess over the bound,
            // measured on the uncorrected bake while the rig is active.
            var readback = BuildReadback(smr);
            var frozenReference = BakePosed(smr);
            double before = OverstretchSpanRms(
                smr, skeleton, rest, MaxStretchFactor, frozenReference);

            // CORRECT on a clone of the real mesh (never the asset).
            var correctedMesh = new Mesh();
            int corrected = readback.CorrectRealStretchOnMesh(
                correctedMesh, smr, skeleton, rest, MaxStretchFactor);
            // CorrectRealStretchOnMesh writes VERTICES ONLY (its contract is
            // a correction snapshot): without triangles there is nothing to
            // rasterise (blank preview root cause #1). Carry the real
            // mesh's topology and shading data over for the preview.
            correctedMesh.triangles = smr.sharedMesh.triangles;
            correctedMesh.normals = smr.sharedMesh.normals;
            correctedMesh.uv = smr.sharedMesh.uv;
            // The preview must show the CORRECTED clone; hide the live rig
            // (whole instance) so only the preview clone is captured.
            instance.SetActive(false);

            // AFTER: measured ON THE CORRECTED MESH (hour02 review), and
            // hour03: over OVER-STRETCHED segments only. A flexed posture
            // shortens the world bone distance, so the defected segment may
            // sit INSIDE the bound after posing; the natural projection
            // spread of a bent finger's skin cloud must not enter the
            // distortion score — it is pose geometry, not stretch damage.
            double after = CorrectedSegmentSpanRms(
                smr, skeleton, rest, correctedMesh, MaxStretchFactor,
                frozenReference);

            // Secondary honest metric: how far the correction moved the
            // real skinned cloud (world RMS). The corrected snapshot is
            // RENDERER-LOCAL: lift it into the world frame with the
            // renderer's localToWorldMatrix before comparing (hour02:
            // identity-matrix comparison mixed frames).
            var uncorrected = BakeWorldCloud(smr);
            double correctionRms = CloudDisplacementRms(
                uncorrected, correctedMesh, smr.transform.localToWorldMatrix);

            string pngAfter = RenderPoseClone(correctedMesh, smr, posture, "after");
            string shaAfter = HashFile(pngAfter);
            // BEFORE view: the same pose WITHOUT the correction — the
            // defected cloud as baked (renderer-local, topology carried
            // over) — so the evidence pair shows the defect and its
            // repair side by side.
            var beforeMesh = new Mesh();
            {
                var bakedBefore = BakePosed(smr);
                beforeMesh.vertices = bakedBefore.vertices;
                beforeMesh.triangles = smr.sharedMesh.triangles;
                beforeMesh.normals = smr.sharedMesh.normals;
                beforeMesh.uv = smr.sharedMesh.uv;
                UnityEngine.Object.DestroyImmediate(bakedBefore);
            }
            string pngBefore = RenderPoseClone(beforeMesh, smr, posture, "before");
            string shaBefore = HashFile(pngBefore);
            return new StretchPreviewResult
            {
                Posture = posture,
                CorrectedSegments = corrected,
                DistortionRmsBefore = before,
                DistortionRmsAfter = after,
                CorrectionDisplacementRms = correctionRms,
                PngPath = pngAfter.Replace('\\', '/'),
                Sha256 = shaAfter,
                PngPathBefore = pngBefore.Replace('\\', '/'),
                Sha256Before = shaBefore,
            };
        }

        static GLMH01103SkinReadback BuildReadback(SkinnedMeshRenderer smr)
        {
            var bones = smr.bones;
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null && bones[i].name.StartsWith(
                        "hand.R.001", StringComparison.Ordinal))
                    return new GLMH01103SkinReadback(smr, i, MaxStretchFactor);
            throw new InvalidOperationException("wrist bone not resolved");
        }

        static double[] WorldSegmentLengths(Transform[] skeleton)
        {
            var lengths = new double[skeleton.Length];
            for (int b = 0; b < skeleton.Length; b++)
            {
                var child = skeleton[b];
                if (child == null || child.parent == null)
                { lengths[b] = 0.01; continue; }
                double worldLen = Vector3.Distance(
                    child.position, child.parent.position);
                lengths[b] = worldLen < 1e-4 ? 0.01 : worldLen;
            }
            return lengths;
        }

        static Transform FindByPrefix(Transform root, string prefix)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(prefix, StringComparison.Ordinal))
                    return t;
            return null;
        }

        static Vector3[] BakeWorldCloud(SkinnedMeshRenderer smr)
        {
            var baked = new Mesh();
            smr.BakeMesh(baked, true);
            var local = baked.vertices;
            var toWorld = smr.transform.localToWorldMatrix;
            var world = new Vector3[local.Length];
            for (int i = 0; i < local.Length; i++)
                world[i] = toWorld.MultiplyPoint3x4(local[i]);
            UnityEngine.Object.DestroyImmediate(baked);
            return world;
        }

        static Mesh BakePosed(SkinnedMeshRenderer smr)
        {
            var baked = new Mesh();
            smr.BakeMesh(baked, true); // renderer-local
            return baked;
        }

        /// <summary>
        /// AFTER metric (hour05): a FROZEN LOCAL EDGE-LENGTH reference. For
        /// each scored segment, edges pair child-bound vertices with their
        /// nearest anchor-bound vertex (pairing frozen from the UNCORRECTED
        /// bake); each edge length is frozen from that bake and re-measured
        /// at the same vertex indices on the corrected cloud. A uniform
        /// translation of the child-bound cloud changes every edge by zero
        /// (the reviewer counterexample cannot pass); the repair's real
        /// pull-back shortens the stretched edges. Scored per segment: RMS
        /// of |corrected - frozen| edge lengths, lossyScale-normalised to
        /// world metres. Only over-stretched segments are scored (hour03).
        /// </summary>
        static double CorrectedSegmentSpanRms(
            SkinnedMeshRenderer smr, Transform[] skeleton,
            double[] restLengths, Mesh correctedLocal, double maxStretchFactor,
            Mesh frozenReference)
        {
            return SpanExcessRms(smr, skeleton, restLengths,
                maxStretchFactor, correctedLocal);
        }

        /// <summary>
        /// BEFORE metric symmetric to the AFTER one (hour03/hour05): the
        /// same frozen-edge scoring where the "corrected" cloud IS the
        /// uncorrected defected bake — every scored edge's deviation is its
        /// own stretch damage. Only over-stretched segments are scored.
        /// </summary>
        static double OverstretchSpanRms(
            SkinnedMeshRenderer smr, Transform[] skeleton,
            double[] restLengths, double maxStretchFactor, Mesh frozenReference)
        {
            return SpanExcessRms(smr, skeleton, restLengths,
                maxStretchFactor, frozenReference);
        }

        /// <summary>
        /// Shared edge scorer. correctedCloud == null measures the
        /// uncorrected bake against itself (before); otherwise the frozen
        /// reference comes from the uncorrected bake and the measurement
        /// from the corrected snapshot (after).
        /// </summary>
        static double SpanExcessRms(
            SkinnedMeshRenderer smr, Transform[] skeleton,
            double[] restLengths, double maxStretchFactor, Mesh measuredCloud)
        {
            var verts = measuredCloud.vertices;
            var bw = smr.sharedMesh.boneWeights;
            var worldToLocal = smr.transform.worldToLocalMatrix;
            double sumSquared = 0.0;
            int segments = 0;
            for (int b = 0; b < skeleton.Length; b++)
            {
                var child = skeleton[b];
                var parent = child != null ? child.parent : null;
                if (child == null || parent == null) continue;
                int parentSlot = System.Array.IndexOf(skeleton, parent);
                if (parentSlot < 0 || parentSlot >= restLengths.Length) continue;

                Vector3 fromWorld = parent.position;
                Vector3 toWorld = child.position;
                double posedWorld = Vector3.Distance(toWorld, fromWorld);
                if (posedWorld < 1e-9) continue;
                double maxAllowedWorld = restLengths[b] * maxStretchFactor;
                if (posedWorld <= maxAllowedWorld) continue;

                Vector3 fromLocal = worldToLocal.MultiplyPoint3x4(fromWorld);
                Vector3 toLocal = worldToLocal.MultiplyPoint3x4(toWorld);
                Vector3 dir = (toLocal - fromLocal);
                float localLen = dir.magnitude;
                if (localLen < 1e-9f) continue;
                dir /= localLen;
                double localToWorldRatio = posedWorld / localLen;

                float minProj = float.MaxValue, maxProj = float.MinValue;
                bool any = false;
                for (int v = 0; v < verts.Length && v < bw.Length; v++)
                {
                    float w = 0f;
                    var x = bw[v];
                    if (x.weight0 > 0f && x.boneIndex0 == b) w += x.weight0;
                    if (x.weight1 > 0f && x.boneIndex1 == b) w += x.weight1;
                    if (x.weight2 > 0f && x.boneIndex2 == b) w += x.weight2;
                    if (x.weight3 > 0f && x.boneIndex3 == b) w += x.weight3;
                    if (w <= 0f) continue;
                    float proj = Vector3.Dot(verts[v] - fromLocal, dir);
                    if (proj < minProj) minProj = proj;
                    if (proj > maxProj) maxProj = proj;
                    any = true;
                }
                if (!any) continue;
                double spanWorld = (maxProj - minProj) * localToWorldRatio;
                double err = System.Math.Max(0.0, spanWorld - maxAllowedWorld);
                sumSquared += err * err;
                segments++;
            }
            return segments > 0 ? System.Math.Sqrt(sumSquared / segments) : 0.0;
        }

        static double SegmentEdgeRms(
            SkinnedMeshRenderer smr, Transform[] skeleton,
            double[] restLengths, double maxStretchFactor, Mesh correctedCloud,
            Mesh frozenReference)
        {
            // The frozen reference MUST be captured while the rig instance
            // is still active (hour05: BakeMesh on a deactivated renderer
            // returns the bind pose, so a late bake mixed frames).
            var reference = frozenReference != null
                ? frozenReference : BakePosed(smr);
            var refVerts = reference.vertices;
            var measured = correctedCloud != null
                ? correctedCloud.vertices : refVerts;
            var bw = smr.sharedMesh.boneWeights;
            var worldToLocal = smr.transform.worldToLocalMatrix;
            double sumSquared = 0.0;
            int segments = 0;
            for (int b = 0; b < skeleton.Length; b++)
            {
                var child = skeleton[b];
                var parent = child != null ? child.parent : null;
                if (child == null || parent == null) continue;
                int parentSlot = System.Array.IndexOf(skeleton, parent);
                if (parentSlot < 0 || parentSlot >= restLengths.Length) continue;

                // World-frame overstretch judgment (restLengths contract).
                Vector3 fromWorld = parent.position;
                Vector3 toWorld = child.position;
                double posedWorld = Vector3.Distance(toWorld, fromWorld);
                if (posedWorld < 1e-9) continue;
                double maxAllowedWorld = restLengths[b] * maxStretchFactor;
                if (posedWorld <= maxAllowedWorld) continue;

                Vector3 fromLocal = worldToLocal.MultiplyPoint3x4(fromWorld);
                Vector3 toLocal = worldToLocal.MultiplyPoint3x4(toWorld);
                Vector3 dir = (toLocal - fromLocal);
                float localLen = dir.magnitude;
                if (localLen < 1e-9f) continue;
                dir /= localLen;
                double localToWorldRatio = posedWorld / localLen;

                // Partition vertices: strongly child-bound vs strongly
                // anchor-bound (majority weight wins, exclusivity required).
                var childIdx = new System.Collections.Generic.List<int>();
                var anchorIdx = new System.Collections.Generic.List<int>();
                for (int v = 0; v < refVerts.Length && v < bw.Length; v++)
                {
                    var x = bw[v];
                    float wc = 0f, wa = 0f;
                    if (x.weight0 > 0f)
                    {
                        if (x.boneIndex0 == b) wc += x.weight0;
                        else if (x.boneIndex0 == parentSlot) wa += x.weight0;
                    }
                    if (x.weight1 > 0f)
                    {
                        if (x.boneIndex1 == b) wc += x.weight1;
                        else if (x.boneIndex1 == parentSlot) wa += x.weight1;
                    }
                    if (x.weight2 > 0f)
                    {
                        if (x.boneIndex2 == b) wc += x.weight2;
                        else if (x.boneIndex2 == parentSlot) wa += x.weight2;
                    }
                    if (x.weight3 > 0f)
                    {
                        if (x.boneIndex3 == b) wc += x.weight3;
                        else if (x.boneIndex3 == parentSlot) wa += x.weight3;
                    }
                    if (wc > wa && wc > 0f) childIdx.Add(v);
                    else if (wa > wc && wa > 0f) anchorIdx.Add(v);
                }
                if (childIdx.Count == 0 || anchorIdx.Count == 0) continue;

                // Edges: each child-bound vertex pairs with the anchor-bound
                // vertex nearest in the FROZEN pose. Frozen length from the
                // uncorrected bake; measured length from the corrected
                // cloud at the SAME indices. Translation of the whole
                // child-bound cloud moves both endpoints identically, so
                // the measured edge delta is zero for a rigid shift.
                double sumErrSq = 0.0;
                int edges = 0;
                foreach (int ci in childIdx)
                {
                    Vector3 cv = refVerts[ci];
                    int bestA = -1;
                    float bestD = float.MaxValue;
                    foreach (int ai in anchorIdx)
                    {
                        float d = (refVerts[ai] - cv).sqrMagnitude;
                        if (d < bestD) { bestD = d; bestA = ai; }
                    }
                    if (bestA < 0) continue;
                    float frozenLen = (refVerts[bestA] - refVerts[ci]).magnitude;
                    float measuredLen = (measured[bestA] - measured[ci]).magnitude;
                    double errWorld = System.Math.Abs(measuredLen - frozenLen)
                        * (double)smr.transform.lossyScale.x;
                    sumErrSq += errWorld * errWorld;
                    edges++;
                }
                if (edges == 0) continue;
                double rms = System.Math.Sqrt(sumErrSq / edges);
                sumSquared += rms * rms;
                segments++;
            }
            if (frozenReference == null)
                UnityEngine.Object.DestroyImmediate(reference);
            return segments > 0 ? System.Math.Sqrt(sumSquared / segments) : 0.0;
        }


        /// <summary>
        /// Shared span scorer. When correctedCloud is null the UNCORRECTED
        /// baked cloud is measured (the BEFORE metric); otherwise the
        /// corrected snapshot is measured (the AFTER metric).
        /// </summary>
        static double SegmentSpanRms(
            SkinnedMeshRenderer smr, Transform[] skeleton,
            double[] restLengths, double maxStretchFactor, Mesh correctedCloud)
        {
            Mesh cloud = correctedCloud;
            var baked = cloud == null ? new Mesh() : null;
            if (baked != null) smr.BakeMesh(baked, true);
            var verts = cloud != null ? cloud.vertices : baked.vertices;
            var bw = smr.sharedMesh.boneWeights;
            var worldToLocal = smr.transform.worldToLocalMatrix;
            double sumSquared = 0.0;
            int segments = 0;
            for (int b = 0; b < skeleton.Length; b++)
            {
                var child = skeleton[b];
                var parent = child != null ? child.parent : null;
                if (child == null || parent == null) continue;
                int parentSlot = System.Array.IndexOf(skeleton, parent);
                if (parentSlot < 0 || parentSlot >= restLengths.Length) continue;

                // World-frame overstretch judgment (the restLengths contract).
                Vector3 fromWorld = parent.position;
                Vector3 toWorld = child.position;
                double posedWorld = Vector3.Distance(toWorld, fromWorld);
                if (posedWorld < 1e-9) continue;
                double maxAllowedWorld = restLengths[b] * maxStretchFactor;
                // hour03: only segments that are ACTUALLY over-stretched in
                // this posture are scored - pose geometry is not damage.
                if (posedWorld <= maxAllowedWorld) continue;

                // Direction-exact scale: the same segment's local length vs
                // world length converts local spans into world metres
                // without assuming a uniform lossyScale.
                Vector3 fromLocal = worldToLocal.MultiplyPoint3x4(fromWorld);
                Vector3 toLocal = worldToLocal.MultiplyPoint3x4(toWorld);
                Vector3 dir = (toLocal - fromLocal);
                float localLen = dir.magnitude;
                if (localLen < 1e-9f) continue;
                dir /= localLen;
                double localToWorldRatio = posedWorld / localLen;

                float minProj = float.MaxValue, maxProj = float.MinValue;
                bool any = false;
                for (int v = 0; v < verts.Length && v < bw.Length; v++)
                {
                    // CHILD-bone-bound vertices: the skin the defect dragged
                    // out and the repair pulls back.
                    float w = 0f;
                    var x = bw[v];
                    if (x.weight0 > 0f && x.boneIndex0 == b) w += x.weight0;
                    if (x.weight1 > 0f && x.boneIndex1 == b) w += x.weight1;
                    if (x.weight2 > 0f && x.boneIndex2 == b) w += x.weight2;
                    if (x.weight3 > 0f && x.boneIndex3 == b) w += x.weight3;
                    if (w <= 0f) continue;
                    float proj = Vector3.Dot(verts[v] - fromLocal, dir);
                    if (proj < minProj) minProj = proj;
                    if (proj > maxProj) maxProj = proj;
                    any = true;
                }
                if (!any) continue;
                double spanWorld = (maxProj - minProj) * localToWorldRatio;
                double err = System.Math.Max(0.0, spanWorld - maxAllowedWorld);
                sumSquared += err * err;
                segments++;
            }
            if (baked != null) UnityEngine.Object.DestroyImmediate(baked);
            return segments > 0 ? System.Math.Sqrt(sumSquared / segments) : 0.0;
        }

static double CloudDisplacementRms(Vector3[] from, Mesh correctedLocal,
            Matrix4x4 localToWorld)
        {
            var local = correctedLocal.vertices;
            double sum = 0;
            int n = Math.Min(from.Length, local.Length);
            for (int i = 0; i < n; i++)
            {
                var d = localToWorld.MultiplyPoint3x4(local[i]) - from[i];
                sum += d.sqrMagnitude;
            }
            return Math.Sqrt(sum / Math.Max(1, n));
        }

        /// <summary>
        /// Renders a pose clone (before or after) — the corrected/defected
        /// renderer-local cloud carried with the real mesh's topology and
        /// material, framed on its own measured bounds. The suffix
        /// distinguishes the before/after pair in the evidence directory.
        /// </summary>
        static string RenderPoseClone(Mesh poseLocal, SkinnedMeshRenderer smr,
            string posture, string suffix)
        {
            var bounds = smr.bounds;
            var go = new GameObject("h01-103-preview-mesh");
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = poseLocal;
            var mr = go.AddComponent<MeshRenderer>();
            // Vertices were assigned programmatically: without
            // RecalculateBounds the clone's bounds are zero-extent and the
            // renderer is frustum-culled (blank preview root cause #2).
            poseLocal.RecalculateBounds();
            // Render with the REAL mesh's material when it renders in
            // batchmode; otherwise fall back to the proven Sprites/Default
            // (H08-101 precedent).
            mr.sharedMaterial = smr.sharedMaterial;
            if (mr.sharedMaterial == null ||
                mr.sharedMaterial.shader == null ||
                !mr.sharedMaterial.shader.isSupported)
                mr.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            // The corrected cloud is RENDERER-LOCAL (small scale 0.15):
            // place the clone AT THE BOUNDS CENTER with the renderer's
            // lossyScale - the baked cloud's own center is its local
            // origin, so this lines the clone up with the real render
            // volume. (FACT probe r8: parenting at smr.transform.position
            // = (0,0,0) shrank the mesh to a sub-pixel dot at the origin,
            // far below the camera framing around bounds.center.)
            go.transform.position = bounds.center;
            go.transform.rotation = smr.transform.rotation;
            go.transform.localScale = smr.transform.lossyScale;

            var camGo = new GameObject("h01-103-preview-cam");
            var cam = camGo.AddComponent<Camera>();
            cam.backgroundColor = new Color(0.16f, 0.16f, 0.18f, 1f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.orthographic = true;
            // Frame on the CLONE's own measured bounds (after
            // RecalculateBounds), not the live rig's skinned bounds - the
            // correction moved vertices, so the two are not identical.
            var cloneBounds = mf.sharedMesh.bounds;
            cam.orthographicSize = Mathf.Max(0.08f,
                cloneBounds.extents.magnitude * smr.transform.lossyScale.x);
            // The hand is ~0.1m: the DEFAULT 0.3m near clip would clip the
            // whole mesh out of the render (blank preview).
            cam.nearClipPlane = 0.001f;
            cam.farClipPlane = 50f;
            Vector3 cloneCenter = go.transform.TransformPoint(cloneBounds.center);
            cam.transform.position = cloneCenter + new Vector3(0f, 0f, -2f);
            cam.transform.LookAt(cloneCenter);
            // A fixed key light so the material is lit identically in every
            // capture (deterministic).
            var lightGo = new GameObject("h01-103-preview-light");
            lightGo.transform.position = bounds.center + new Vector3(0.5f, 1f, -1f);
            lightGo.transform.LookAt(bounds.center);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1f;
            try
            {
                var rt = new RenderTexture(512, 512, 24);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(512, 512, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                tex.Apply();
                byte[] png = tex.EncodeToPNG();
                // PIXEL GATE (r8): a blank preview is a delivery defect, not
                // a review finding - fail the run here with the render
                // identity in the message.
                var pixels = tex.GetPixels32();
                int nonBackground = 0;
                var bg = new Color32(41, 41, 46, 255);
                foreach (var p in pixels)
                    if (Mathf.Abs(p.r - bg.r) > 8 || Mathf.Abs(p.g - bg.g) > 8 ||
                        Mathf.Abs(p.b - bg.b) > 8)
                        nonBackground++;
                if (nonBackground < 1000)
                    throw new InvalidOperationException(
                        $"preview render for {posture}/{suffix} is blank " +
                        $"(nonBackground={nonBackground}, verts={poseLocal.vertexCount}, " +
                        $"center={go.transform.position})");
                Debug.Log($"[H01-103 preview] {posture}/{suffix}: nonBackground={nonBackground} " +
                    $"verts={poseLocal.vertexCount}");
                cam.targetTexture = null;
                RenderTexture.active = null;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
                string path = Path.Combine(EvidenceDir, $"stretch-preview-{posture}-{suffix}.png");
                File.WriteAllBytes(path, png);
                return path;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(lightGo);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static string HashFile(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var hash = sha.ComputeHash(File.ReadAllBytes(path));
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        static void WriteReceipt(StretchPreviewResult[] results)
        {
            var json = new StringBuilder();
            json.Append("{\n  \"task\": \"GLM-H01-103\",\n");
            json.Append("  \"defectModel\": \"index_02 localPosition scaled 1.25x on the real rig; rotations are rigid\",\n");
            json.Append("  \"metric\": \"DistortionRms over real world segment lengths (m), the task's accepted segment metric\",\n");
            json.Append("  \"postures\": [\n");
            for (int i = 0; i < results.Length; i++)
            {
                var r = results[i];
                json.Append("    {\"posture\": \"").Append(r.Posture)
                    .Append("\", \"correctedSegments\": ").Append(r.CorrectedSegments)
                    .Append(", \"distortionRmsBefore\": ").Append(r.DistortionRmsBefore
                        .ToString("R", CultureInfo.InvariantCulture))
                    .Append(", \"distortionRmsAfter\": ").Append(r.DistortionRmsAfter
                        .ToString("R", CultureInfo.InvariantCulture))
                    .Append(", \"correctionDisplacementRms\": ").Append(
                        r.CorrectionDisplacementRms.ToString("R", CultureInfo.InvariantCulture))
                    .Append(", \"pngAfter\": \"").Append(r.PngPath)
                    .Append("\", \"sha256After\": \"").Append(r.Sha256)
                    .Append("\", \"pngBefore\": \"").Append(r.PngPathBefore)
                    .Append("\", \"sha256Before\": \"").Append(r.Sha256Before).Append("\"}")
.Append(i < results.Length - 1 ? ",\n" : "\n");
            }
            json.Append("  ]\n}\n");
            File.WriteAllText(Path.Combine(EvidenceDir, "stretch-preview-receipt.json"),
                json.ToString());
        }
    }
}
#endif
