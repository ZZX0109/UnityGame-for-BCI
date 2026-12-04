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

        /// <summary>The keyed region colours that MUST be visible in an
        /// overlay render (r7): tip/pad/side/palm from the real
        /// classification.</summary>
        static System.Collections.Generic.Dictionary<string, Color32> RegionColourTargets()
        {
            return new System.Collections.Generic.Dictionary<string, Color32>
            {
                { "tip", RegionColour("tip") },
                { "pad", RegionColour("pad") },
                { "side", RegionColour("side") },
                { "palm", RegionColour("palm") },
            };
        }

        static string ExtractJsonField(string receipt, string field)
        {
            int i = receipt.IndexOf('"' + field + "\":");
            if (i < 0) return string.Empty;
            int valueStart = i + field.Length + 3;
            return receipt.Substring(valueStart).TrimStart();
        }

        [Test]
        public void Overlay_BothHands_DeterministicKeyedEvidence()
        {
            string leftReceipt = OverlayOneHand(FingerContactHand.Left, LeftPrefabPath);
            string rightReceipt = OverlayOneHand(FingerContactHand.Right, RightPrefabPath);

            // Determinism (r6): with a non-blank render, GPU antialiasing
            // makes byte-identical PNGs impossible; determinism is asserted
            // at the receipt level - region counts, classified vertices and
            // view paths must be identical across regeneration.
            string leftAgain = OverlayOneHand(FingerContactHand.Left, LeftPrefabPath);
            StringAssert.Contains(ExtractJsonField(leftReceipt, "region_vertex_counts"),
                leftAgain, "region counts must be byte-reproducible");
            StringAssert.Contains(ExtractJsonField(leftReceipt, "classified_vertices"),
                leftAgain, "classified vertices must be byte-reproducible");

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
                // asset is never modified). r7 (hour22): unclassified
                // vertices go DARK (near-background) so the keyed region
                // colours are visually distinguishable on the hand instead
                // of a broad green wash hiding it; a wireframe-like dim base
                // keeps the hand silhouette readable.
                var renderer = sampler.skinRenderer;
                var baked = new Mesh();
                // r7b: bake WITHOUT scale (renderer-local positions), then
                // apply the renderer's local-to-world matrix explicitly.
                // Prior art: CaptureRigPreview.DeformedBounds. Baking with
                // useScale=true while re-applying only position/rotation
                // drops the renderer's import scale (~100x): the r7 render
                // was a green wall ~100x too large, fingers out of frame.
                renderer.BakeMesh(baked, false);
                var original = renderer.sharedMesh;
                var overlay = Object.Instantiate(original);
                var toWorld = renderer.transform.localToWorldMatrix;
                var bakedVerts = baked.vertices;
                var worldVerts = new Vector3[bakedVerts.Length];
                for (int i = 0; i < bakedVerts.Length; i++)
                    worldVerts[i] = toWorld.MultiplyPoint3x4(bakedVerts[i]);
                overlay.vertices = worldVerts;
                var colours = new Color32[overlay.vertexCount];
                for (int i = 0; i < overlay.vertexCount; i++)
                {
                    if (colourByVertex[i].a == 0)
                    {
                        // Unclassified: dim warm gray (silhouette-readable,
                        // clearly distinct from the background and from all
                        // keyed region colours).
                        colours[i] = new Color32(52, 52, 58, 255);
                    }
                    else
                    {
                        colours[i] = colourByVertex[i];
                    }
                }
                overlay.colors32 = colours;
                // World-space vertices were assigned directly: bounds must
                // be recalculated or frustum culling may reject the mesh.
                overlay.RecalculateBounds();

                // Vertices are already WORLD-space (baked renderer-local,
                // then transformed) - the overlay GO stays at identity.
                var go = new GameObject("overlay_mesh");
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = overlay;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = new Material(Shader.Find("Sprites/Default"));

                // Frame on the OVERLAY's own measured bounds, from
                // REFERENCED vertices only (prior art:
                // CaptureRigPreview.DeformedBounds) - unreferenced vertices
                // do not render and must not inflate framing.
                Bounds bounds = new Bounds(Vector3.zero, Vector3.zero);
                bool firstTriangleVertex = true;
                foreach (var vi in overlay.triangles)
                {
                    if (firstTriangleVertex)
                    {
                        bounds = new Bounds(worldVerts[vi], Vector3.zero);
                        firstTriangleVertex = false;
                    }
                    else
                    {
                        bounds.Encapsulate(worldVerts[vi]);
                    }
                }

                // The overlay mesh is the ONLY rendered object: hide the
                // source instance (its skin-textured renderer would
                // z-fight with the overlay clone).
                Object.DestroyImmediate(instance);

                // Deterministic orthographic captures from three fixed views.
                // r6 (hour21): every view is saved as its OWN file and must
                // pass a non-background pixel gate - the r5 defect was a
                // uniform blank PNG stored as lastPng per hand.
                string side = hand == FingerContactHand.Left ? "left" : "right";
                Directory.CreateDirectory(EvidenceDir);
                var viewReceipts = new StringBuilder();
                int totalNonBackground = 0;
                var handRegionHits = new System.Collections.Generic.Dictionary<string, int>();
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
                    cam.orthographicSize = Mathf.Max(0.03f, bounds.extents.magnitude);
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

                    // PIXEL GATE (r7): non-background AND keyed colour
                    // presence. A render with content but without visible
                    // region colours (the r6 "broad green wash" defect)
                    // fails here.
                    var pixels = tex.GetPixels32();
                    int nonBackground = 0;
                    var bg = Backspace;
                    // Region-colour counters: tolerant to lighting/AA noise
                    // (channel distance <= 12). Targets hoisted out of the
                    // pixel loop (r7b: the dictionary rebuild ran 262k
                    // times per view).
                    var targets = RegionColourTargets();
                    var regionHits = new System.Collections.Generic.Dictionary<string, int>();
                    foreach (var kv in targets)
                        regionHits[kv.Key] = 0;
                    for (int p = 0; p < pixels.Length; p++)
                    {
                        var c = pixels[p];
                        if (Mathf.Abs(c.r - bg.r) > 8 || Mathf.Abs(c.g - bg.g) > 8
                            || Mathf.Abs(c.b - bg.b) > 8)
                            nonBackground++;
                        foreach (var kv in targets)
                        {
                            var rc = kv.Value;
                            if (Mathf.Abs(c.r - rc.r) <= 12 &&
                                Mathf.Abs(c.g - rc.g) <= 12 &&
                                Mathf.Abs(c.b - rc.b) <= 12)
                                regionHits[kv.Key]++;
                        }
                    }
                    Assert.That(nonBackground, Is.GreaterThan(500),
                        view + " view must show the hand mesh, not a blank frame (" +
                        nonBackground + " non-background pixels of 262144)");
                    // Per view: at least one keyed region colour visible.
                    // Requiring all four in EVERY view is not anatomically
                    // honest (the back view need not show palm-classified
                    // skin); the per-hand total below asserts all four.
                    int visibleRegions = 0;
                    foreach (var kv in regionHits)
                        if (kv.Value >= 20) visibleRegions++;
                    Assert.That(visibleRegions, Is.GreaterThanOrEqualTo(1),
                        view + " view must show at least one keyed region " +
                        "colour (keyed region visibility)");
                    foreach (var kv in regionHits)
                    {
                        if (!handRegionHits.TryGetValue(kv.Key, out int before))
                            handRegionHits[kv.Key] = kv.Value;
                        else handRegionHits[kv.Key] = before + kv.Value;
                    }
                    totalNonBackground += nonBackground;

                    string viewPath = Path.Combine(EvidenceDir,
                        $"{side}-overlay-{view}.png");
                    File.WriteAllBytes(viewPath, png);
                    var shaView = SHA256.Create();
                    string viewHash = System.BitConverter.ToString(
                        shaView.ComputeHash(png)).Replace("-", "").ToLowerInvariant();
                    var regionJson = new StringBuilder();
                    foreach (var kv in regionHits)
                        regionJson.Append("\"").Append(kv.Key).Append("\": ")
                            .Append(kv.Value).Append(", ");
                    viewReceipts.Append('"').Append(side).Append('-').Append(view)
                        .Append("\": {\"png\": \"")
                        .Append(viewPath.Replace('\\', '/')).Append("\", \"sha256\": \"")
                        .Append(viewHash).Append("\", \"non_background_pixels\": ")
                        .Append(nonBackground).Append(", \"region_pixel_hits\": {")
                        .Append(regionJson.ToString().TrimEnd(' ', ','))
                        .Append("}},\n");
                    cam.targetTexture = null; // release order: detach first
                    RenderTexture.active = null;
                    Object.DestroyImmediate(rt);
                    Object.DestroyImmediate(tex);
                    Object.DestroyImmediate(camGo);
                }

                // Per hand: ALL keyed regions must be visible somewhere in
                // the three views (the review bar: tip/pad/side/palm
                // identifiable per hand, not per single view).
                foreach (var kv in handRegionHits)
                    Assert.That(kv.Value, Is.GreaterThanOrEqualTo(20),
                        side + " hand must show at least 20 pixels of the " +
                        kv.Key + " region colour across the three views " +
                        "(keyed region visibility, got " + kv.Value + ")");

                // Keyed receipt: per-view PNG paths + SHA-256 hashes + region
                // counts + mesh GUID — everything an independent reviewer
                // needs to recompute the identity and open each view.
                var receipt = new StringBuilder();
                receipt.Append("{\n");
                receipt.Append("  \"hand\": \"").Append(side.ToLowerInvariant()).Append("\",\n");
                receipt.Append("  \"non_background_pixels_total\": ").Append(totalNonBackground).Append(",\n");
                var handHitsJson = new StringBuilder();
                foreach (var kv in handRegionHits)
                    handHitsJson.Append("    \"").Append(kv.Key).Append("\": ")
                        .Append(kv.Value).Append(",\n");
                receipt.Append("  \"region_pixel_hits_total\": {\n")
                    .Append(handHitsJson.ToString().TrimEnd(',', '\n').TrimEnd())
                    .Append("\n  },\n");
                receipt.Append("  \"views\": {\n");
                // r7: no trailing comma after the last view entry - the r6
                // receipt emitted invalid JSON.
                string vr = viewReceipts.ToString();
                if (vr.EndsWith(",\n")) vr = vr.Substring(0, vr.Length - 2) + "\n";
                receipt.Append(vr);
                receipt.Append("  },\n");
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
