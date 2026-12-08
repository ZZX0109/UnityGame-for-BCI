#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class R24KeyLabelOcclusionPlayModeTests
    {
        private const string EvidenceVariable = "NEURALIFE_R24_LABEL_EVIDENCE";
        private const int Width = 1280;
        private const int Height = 800;

        [UnityTest]
        public IEnumerator KeyLabelsUseHandDepthInBothSceneViews()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("A graphics device is required to compare rendered pixels.");

            EditorSceneManager.LoadSceneInPlayMode(CODEXH12005ScenePlayModeTests.ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return new WaitForSeconds(.2f);

            var lab = Object.FindObjectOfType<IntegratedDexterousInputLabDriver>();
            var pair = Object.FindObjectOfType<ControllerHandPair>();
            Assert.That(lab.SoftwareReplayContactAuthorized, Is.True, lab.SoftwareReplayContactRefusal);
            var labels = lab.keyboardModeVisualRoots
                .SelectMany(root => root.GetComponentsInChildren<TextMesh>())
                .Select(label => label.GetComponent<MeshRenderer>()).Distinct().ToArray();
            var hands = pair.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.That(labels.Length, Is.GreaterThanOrEqualTo(31));
            Assert.That(hands.Length, Is.GreaterThanOrEqualTo(4));
            Assert.That(labels.All(label => label.enabled), Is.True);
            Assert.That(hands.All(hand => hand.enabled), Is.True);

            Transform board = lab.contactRouter.board;
            var failures = new List<string>();
            foreach (bool firstPerson in new[] { true, false })
            {
                lab.SetView(firstPerson);
                yield return null;
                var camera = firstPerson ? lab.firstPersonCamera : lab.externalCamera;
                string view = firstPerson ? "first-person" : "third-person";
                var (covered, visible, leaked) = Measure(camera, labels, hands, board, view);
                Debug.Log($"[R24 key label depth] {view} covered={covered} visible={visible} leaked={leaked}");
                if (covered < 50 || visible < 50 || leaked > 0)
                    failures.Add($"{view}: covered {covered}, visible {visible}, leaked {leaked}");
            }

            Assert.That(failures, Is.Empty,
                "Each view must show exposed glyphs and hide glyphs behind the hands.");
        }

        private static (int covered, int visible, int leaked) Measure(Camera camera, Renderer[] labels,
            SkinnedMeshRenderer[] hands, Transform board, string view)
        {
            var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            float oldAspect = camera.aspect;
            GameObject marker = null;
            Material markerMaterial = null;
            try
            {
                camera.targetTexture = target;
                camera.aspect = Width / (float)Height;
                string directory = Environment.GetEnvironmentVariable(EvidenceVariable);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                    Read(camera, target, image);
                    File.WriteAllBytes(Path.Combine(directory, view + ".png"), image.EncodeToPNG());
                }

                // Keep the pose and camera fixed. Isolate the glyph contribution
                // with and without the real Elena hands in the frame.
                Color32[] scene = Read(camera, target, image);
                SetEnabled(labels, false);
                Color32[] withoutLabels = Read(camera, target, image);
                SetEnabled(hands, false);
                Color32[] onlyKeyboard = Read(camera, target, image);
                SetEnabled(labels, true);
                Color32[] unobstructed = Read(camera, target, image);

                // Change the color of a marker at keycap height. Fully covered
                // pixels stay the same, including when adjacent edge pixels
                // contain a mix of hand and key samples.
                SetEnabled(labels, false);
                marker = CreateDepthMarker(board, out markerMaterial);
                Color32[] markerWithoutHands = Read(camera, target, image);
                SetEnabled(hands, true);
                Color32[] greenMarker = Read(camera, target, image);
                markerMaterial.color = Color.magenta;
                Color32[] magentaMarker = Read(camera, target, image);

                int covered = 0, visible = 0, leaked = 0;
                for (int i = 0; i < scene.Length; i++)
                {
                    if (Difference(unobstructed[i], onlyKeyboard[i]) < 36 ||
                        !ShowsMarker(markerWithoutHands[i])) continue;
                    bool glyphDrawn = Difference(scene[i], withoutLabels[i]) > 8;
                    if (Difference(greenMarker[i], magentaMarker[i]) <= 1)
                    {
                        covered++;
                        if (glyphDrawn) leaked++;
                    }
                    else if (glyphDrawn)
                        visible++;
                }
                return (covered, visible, leaked);
            }
            finally
            {
                SetEnabled(labels, true);
                SetEnabled(hands, true);
                if (marker != null) Object.DestroyImmediate(marker);
                if (markerMaterial != null) Object.DestroyImmediate(markerMaterial);
                camera.targetTexture = oldTarget;
                camera.aspect = oldAspect;
                RenderTexture.active = oldActive;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(image);
            }
        }

        private static GameObject CreateDepthMarker(Transform board, out Material material)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = "R24 keycap depth marker";
            marker.hideFlags = HideFlags.HideAndDontSave;
            Object.DestroyImmediate(marker.GetComponent<Collider>());
            marker.transform.SetParent(board, false);
            // Top face sits 0.03 mm above the cap to keep it distinct from the cap's depth.
            marker.transform.localPosition = new Vector3(.10f, -.00047f, .04f);
            marker.transform.localScale = new Vector3(.8f, .001f, .4f);
            material = new Material(Shader.Find("Unlit/Color")) { color = Color.green };
            var renderer = marker.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return marker;
        }

        private static bool ShowsMarker(Color32 color) => color.g > 240 && color.r < 20 && color.b < 20;

        private static Color32[] Read(Camera camera, RenderTexture target, Texture2D image)
        {
            camera.Render();
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            return image.GetPixels32();
        }

        private static int Difference(Color32 a, Color32 b) =>
            Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));

        private static void SetEnabled(Renderer[] renderers, bool enabled)
        {
            foreach (var renderer in renderers) renderer.enabled = enabled;
        }
    }
}
#endif
