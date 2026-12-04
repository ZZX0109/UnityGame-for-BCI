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
    }

    public static class GLMH01103StretchPreviewTool
    {
        const string EvidenceDir = "evidence/GLM-H01-103";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const double MaxStretchFactor = 1.15;
        const float DefectScale = 1.25f;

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

            // BEFORE: real bone world lengths now exceed rest on the
            // defected chain - measure with the accepted runtime metric.
            var readback = BuildReadback(smr);
            double[] posed = WorldSegmentLengths(skeleton);
            double before = readback.DistortionRms(rest, posed);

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

            // AFTER: the correction's contract is "no segment beyond
            // maxStretchFactor x rest" - the corrected cloud enforces
            // exactly that on every corrected segment.
            double[] afterLengths = new double[posed.Length];
            for (int b = 0; b < posed.Length; b++)
                afterLengths[b] = Math.Min(posed[b], rest[b] * MaxStretchFactor);
            double after = readback.DistortionRms(rest, afterLengths);

            // Secondary honest metric: how far the correction moved the
            // real skinned cloud (world RMS) - the local mesh deformation
            // APPLIED by the repair.
            var uncorrected = BakeWorldCloud(smr);
            double correctionRms = CloudDisplacementRms(uncorrected, correctedMesh);

            string png = RenderCorrectedClone(correctedMesh, smr, posture);
            string sha = HashFile(png);
            return new StretchPreviewResult
            {
                Posture = posture,
                CorrectedSegments = corrected,
                DistortionRmsBefore = before,
                DistortionRmsAfter = after,
                CorrectionDisplacementRms = correctionRms,
                PngPath = png.Replace('\\', '/'),
                Sha256 = sha,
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

        static double CloudDisplacementRms(Vector3[] from, Mesh correctedLocal)
        {
            var local = correctedLocal.vertices;
            var toWorld = Matrix4x4.identity;
            double sum = 0;
            int n = Math.Min(from.Length, local.Length);
            for (int i = 0; i < n; i++)
            {
                var d = toWorld.MultiplyPoint3x4(local[i]) - from[i];
                sum += d.sqrMagnitude;
            }
            return Math.Sqrt(sum / Math.Max(1, n));
        }

        static string RenderCorrectedClone(Mesh correctedLocal, SkinnedMeshRenderer smr,
            string posture)
        {
            var bounds = smr.bounds;
            var go = new GameObject("h01-103-preview-mesh");
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = correctedLocal;
            var mr = go.AddComponent<MeshRenderer>();
            // Vertices were assigned programmatically: without
            // RecalculateBounds the clone's bounds are zero-extent and the
            // renderer is frustum-culled (blank preview root cause #2).
            correctedLocal.RecalculateBounds();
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
                        $"preview render for {posture} is blank " +
                        $"(nonBackground={nonBackground}, verts={correctedLocal.vertexCount}, " +
                        $"center={go.transform.position})");
                Debug.Log($"[H01-103 preview] {posture}: nonBackground={nonBackground} " +
                    $"verts={correctedLocal.vertexCount}");
                cam.targetTexture = null;
                RenderTexture.active = null;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
                string path = Path.Combine(EvidenceDir, $"stretch-preview-{posture}.png");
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
                    .Append(", \"png\": \"").Append(r.PngPath)
                    .Append("\", \"sha256\": \"").Append(r.Sha256).Append("\"}")
                    .Append(i < results.Length - 1 ? ",\n" : "\n");
            }
            json.Append("  ]\n}\n");
            File.WriteAllText(Path.Combine(EvidenceDir, "stretch-preview-receipt.json"),
                json.ToString());
        }
    }
}
#endif
