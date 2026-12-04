using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-101 rework 5 (hour review): deterministic VISUAL overlay
    /// evidence for the region classification. The real Elena prefabs are
    /// instanced, every vertex is coloured by its classified region
    /// (tip/pad/side/distal/middle/proximal/palm), and an orthographic
    /// snapshot is captured from three fixed cameras. The PNG bytes are
    /// hashed (SHA-256) into a keyed receipt so the evidence is
    /// byte-reproducible; the receipt also records the per-region vertex
    /// counts that the colours encode. No algorithm change — the overlay
    /// only visualises the SAME real-skin-weight classification that the
    /// sidecar JSON already carries.
    /// </summary>
    public class ElenaSkinContactOverlayTests
    {
        const string LeftPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        const string RightPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const string EvidenceDir = "evidence/GLM-H08-101";

        static readonly Color32 Backspace = new Color32(40, 40, 40, 255); // background

        static Color32 RegionColour(string region)
        {
            switch (region)
            {
                case "tip": return new Color32(255, 64, 64, 255);     // red
                case "pad": return new Color32(64, 160, 255, 255);    // blue
                case "side": return new Color32(255, 220, 64, 255);   // yellow
                case "distal_phalanx": return new Color32(160, 64, 255, 255); // purple
                case "middle_phalanx": return new Color32(64, 255, 160, 255); // teal
                case "proximal_phalanx": return new Color32(255, 140, 0, 255);// orange
                case "palm": return new Color32(90, 255, 90, 255);    // green
                default: return new Color32(128, 128, 128, 255);      // unclassified
            }
        }

        [Test]
        public void Overlay_BothHands_DeterministicKeyedEvidence()
        {
            string leftReceipt = OverlayOneHand(FingerContactHand.Left, LeftPrefabPath);
            string rightReceipt = OverlayOneHand(FingerContactHand.Right, RightPrefabPath);

            // Determinism: re-generating the LEFT overlay must reproduce the
            // same SHA-256 keyed receipt (byte-identical PNGs).
            string leftAgain = OverlayOneHand(FingerContactHand.Left, LeftPrefabPath);
            Assert.AreEqual(leftReceipt, leftAgain,
                "the overlay evidence must be byte-reproducible");

            StringAssert.Contains("\"sha256\"", leftReceipt);
            StringAssert.Contains("\"png\"", leftReceipt);
            StringAssert.Contains("tip", leftReceipt);
        }

        /// <summary>
        /// Instances the real prefab, colours the mesh vertices by region,
        /// captures one orthographic snapshot per fixed camera and writes
        /// the PNG + keyed receipt. Returns the receipt text.
        /// </summary>
        static string OverlayOneHand(FingerContactHand hand, string prefabPath)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.IsNotNull(prefab, "missing Elena prefab: " + prefabPath);
            var instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                var sampler = instance.GetComponentInChildren<ElenaSkinContactSampler>(true)
                    ?? instance.AddComponent<ElenaSkinContactSampler>();
                if (sampler.skinRenderer == null)
                    sampler.skinRenderer = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);

                Assert.IsTrue(sampler.TryResolve(out var rr), "resolve failed: " + rr);
                Assert.IsTrue(sampler.TryBuildRegionCandidates(
                    out var perFinger, out var palm, out var candidates,
                    out var meshGuid, out var reason),
                    "region build failed: " + reason);

                // Vertex-index → region colour from the REAL classification
                // (sized by the MESH vertex count — a candidate index is a
                // mesh vertex index, not a candidate index).
                int meshVertexCount = sampler.skinRenderer.sharedMesh.vertexCount;
                var colourByVertex = new Color32[meshVertexCount];
                var regionCount = new StringBuilder();
                for (int i = 0; i < candidates.Count; i++)
                {
                    colourByVertex[candidates[i].VertexIndex] = RegionColour(candidates[i].Region);
                }
                var byRegion = new System.Collections.Generic.SortedDictionary<string, int>();
                foreach (var c in candidates)
                {
                    if (!byRegion.TryGetValue(c.Region, out int n)) byRegion[c.Region] = 1;
                    else byRegion[c.Region] = n + 1;
                }
                foreach (var kv in byRegion)
                    regionCount.Append(kv.Key).Append(':').Append(kv.Value).Append(';');

                // Bake the skinned pose and paint a CLONE mesh (the original
                // asset is never modified).
                var renderer = sampler.skinRenderer;
                var baked = new Mesh();
                renderer.BakeMesh(baked, true);
                var original = renderer.sharedMesh;
                var overlay = Object.Instantiate(original);
                overlay.vertices = baked.vertices;
                var colours = new Color32[overlay.vertexCount];
                for (int i = 0; i < overlay.vertexCount; i++)
                    colours[i] = colourByVertex[i].a == 0 ? Backspace : colourByVertex[i];
                overlay.colors32 = colours;

                var go = new GameObject("overlay_mesh");
                go.transform.position = renderer.transform.position;
                go.transform.rotation = renderer.transform.rotation;
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = overlay;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = new Material(Shader.Find("Sprites/Default"));

                // Deterministic orthographic captures from three fixed views.
                string side = hand == FingerContactHand.Left ? "left" : "right";
                string pngPath = Path.Combine(EvidenceDir, side + "-overlay.png");
                byte[] lastPng = null;
                var bounds = renderer.bounds;
                foreach (var view in new[] { "palm", "back", "thumb" })
                {
                    Vector3 dir = view == "palm" ? Vector3.back
                        : view == "back" ? Vector3.forward
                        : Vector3.right + Vector3.back * 0.5f;
                    var camGo = new GameObject("overlay_cam_" + view);
                    var cam = camGo.AddComponent<Camera>();
                    cam.backgroundColor = Backspace;
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.orthographic = true;
                    cam.orthographicSize = Mathf.Max(0.12f, bounds.extents.magnitude);
                    cam.transform.position = bounds.center + dir.normalized * 2f;
                    cam.transform.LookAt(bounds.center);

                    var rt = new RenderTexture(512, 512, 24);
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(512, 512, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                    tex.Apply();
                    byte[] png = tex.EncodeToPNG();
                    lastPng = png;
                    cam.targetTexture = null; // release order: detach first
                    RenderTexture.active = null;
                    Object.DestroyImmediate(rt);
                    Object.DestroyImmediate(tex);
                    Object.DestroyImmediate(camGo);
                }

                Directory.CreateDirectory(EvidenceDir);
                File.WriteAllBytes(pngPath, lastPng);

                // Keyed receipt: SHA-256 over the PNG bytes + region counts
                // + mesh GUID — everything an independent reviewer needs to
                // recompute the identity.
                var sha = SHA256.Create();
                string pngHash = System.BitConverter.ToString(sha.ComputeHash(lastPng))
                    .Replace("-", "").ToLowerInvariant();
                var receipt = new StringBuilder();
                receipt.Append("{\n");
                receipt.Append("  \"hand\": \"").Append(side.ToLowerInvariant()).Append("\",\n");
                receipt.Append("  \"png\": \"").Append(pngPath.Replace('\\', '/')).Append("\",\n");
                receipt.Append("  \"sha256\": \"").Append(pngHash).Append("\",\n");
                receipt.Append("  \"mesh_guid\": \"").Append(meshGuid).Append("\",\n");
                receipt.Append("  \"region_vertex_counts\": \"").Append(regionCount).Append("\",\n");
                receipt.Append("  \"classified_vertices\": ").Append(candidates.Count).Append("\n");
                receipt.Append("}\n");
                string receiptText = receipt.ToString();
                File.WriteAllText(
                    Path.Combine(EvidenceDir, side + "-overlay-receipt.json"),
                    receiptText);

                Object.DestroyImmediate(go);
                Object.DestroyImmediate(overlay);
                Object.DestroyImmediate(baked);
                return receiptText;
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
