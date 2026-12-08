// GLM-H13-101: builds the SAVED SpatialKeyboardCalibrationLab scene — the
// accepted H12-020 desktop Dexterous Input Lab content (bridge/board/hands)
// plus the task-owned calibration lab, readable status display and capture
// camera. Editor-only persistence; the runtime BuildInPlace is idempotent.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;

namespace Neuralife.VirtualHand.Experiments.SpatialKeyboardCalibration
{
    public static class SpatialKeyboardCalibrationLabBuilder
    {
        public const string ScenePath = SpatialKeyboardCalibrationLab.ScenePath;

        /// <summary>Builds (or idempotently completes) the calibration
        /// hierarchy in the active scene. Returns the lab component.</summary>
        public static SpatialKeyboardCalibrationLab BuildInPlace()
        {
            var root = GameObject.Find(SpatialKeyboardCalibrationLab.RootName);
            if (root == null)
                root = new GameObject(SpatialKeyboardCalibrationLab.RootName);
            var lab = root.GetComponent<SpatialKeyboardCalibrationLab>()
                      ?? root.AddComponent<SpatialKeyboardCalibrationLab>();

            // reuse the accepted H12-020 bridge/board when the scene has
            // one; otherwise create a minimal task-owned pair
            var bridge = GameObject.FindObjectOfType<DexterousInputLabBridge>();
            Transform boardT;
            if (bridge == null)
            {
                var bridgeGo = new GameObject("DexterousInputLabBridge");
                bridge = bridgeGo.AddComponent<DexterousInputLabBridge>();
                var boardGo = new GameObject("CalibratedKeyboardBoard");
                boardGo.transform.position = Vector3.zero;
                boardGo.transform.rotation = Quaternion.identity;
                boardGo.transform.localScale = Vector3.one;
                bridge.board = boardGo.transform;
                lab.calibratedBoard = boardGo.transform;
                boardT = boardGo.transform;
            }
            else
            {
                boardT = bridge.board;
                lab.calibratedBoard = boardT;
            }
            if (lab.bridge == null) lab.bridge = bridge;

            // visible keyboard surface: a dark board slab plus the three
            // frozen-row guide strips, parented to the calibrated board
            // so the calibration pose moves the whole visual
            if (boardT.Find("BoardVisual") == null)
            {
                var visual = new GameObject("BoardVisual");
                visual.transform.SetParent(boardT, false);
                var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                slab.name = "Slab";
                Object.Destroy(slab.GetComponent<Collider>());
                slab.transform.SetParent(visual.transform, false);
                slab.transform.localScale = new Vector3(0.19f, 0.004f, 0.07f);
                slab.transform.localPosition = new Vector3(0.095f, -0.002f,
                    0.035f);
                var slabRenderer = slab.GetComponent<MeshRenderer>();
                slabRenderer.sharedMaterial = new Material(Shader.Find(
                    "Standard"));
                slabRenderer.sharedMaterial.color =
                    new Color(0.12f, 0.13f, 0.16f);

                // row guide strips at the three frozen row bands
                string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
                for (int r = 0; r < 3; r++)
                {
                    var strip = GameObject.CreatePrimitive(
                        PrimitiveType.Cube);
                    strip.name = "Row" + r;
                    Object.Destroy(strip.GetComponent<Collider>());
                    strip.transform.SetParent(visual.transform, false);
                    strip.transform.localScale = new Vector3(
                        0.17f, 0.001f, 0.012f);
                    strip.transform.localPosition = new Vector3(
                        0.095f, 0.0008f, (r * 19000f + 8500f) / 1e6f);
                    strip.GetComponent<MeshRenderer>().sharedMaterial =
                        new Material(Shader.Find("Standard"));
                    strip.GetComponent<MeshRenderer>().sharedMaterial
                        .color = new Color(0.25f, 0.3f, 0.45f);
                }

                // a world-space label with the calibration provenance
                var labelGo = new GameObject("ProvenanceLabel");
                labelGo.transform.SetParent(visual.transform, false);
                labelGo.transform.localPosition = new Vector3(0f, 0.01f,
                    -0.015f);
                var label = labelGo.AddComponent<TextMesh>();
                label.fontSize = 40;
                label.characterSize = 0.0035f;
                label.anchor = TextAnchor.LowerLeft;
                label.color = new Color(0.7f, 0.85f, 1f);
                label.text = "SPATIAL KEYBOARD CALIBRATION - MANUAL " +
                             "software - virtual-hand simulation";
                var lfont = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                label.font = lfont;
                label.GetComponent<MeshRenderer>().sharedMaterial =
                    lfont.material;
            }

            // readable display (world-space TextMesh)
            var display = root.transform.Find(
                SpatialKeyboardCalibrationLab.DisplayRootName);
            if (display == null)
            {
                display = new GameObject(
                    SpatialKeyboardCalibrationLab.DisplayRootName).transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(-0.32f, 0.42f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0042f;
                mesh.anchor = TextAnchor.UpperLeft;
                mesh.color = Color.white;
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                mesh.GetComponent<MeshRenderer>().sharedMaterial =
                    font.material;
            }

            // capture camera
            var cameraGo = root.transform.Find(
                SpatialKeyboardCalibrationLab.CaptureCameraName);
            if (cameraGo == null)
            {
                cameraGo = new GameObject(
                    SpatialKeyboardCalibrationLab.CaptureCameraName)
                    .transform;
                cameraGo.SetParent(root.transform, false);
                cameraGo.position = new Vector3(0f, 0.55f, 0.95f);
                cameraGo.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 0.15f, 0f) - cameraGo.position);
                var camera = cameraGo.gameObject.AddComponent<Camera>();
                camera.fieldOfView = 44f;
                camera.nearClipPlane = 0.02f;
                camera.farClipPlane = 20f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor =
                    new Color(0.035f, 0.045f, 0.07f, 1f);
            }
            return lab;
        }

        /// <summary>Builds the accepted H12-020 content into a fresh scene,
        /// adds the calibration lab and SAVES the scene asset.</summary>
        public static void BuildAndSaveScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildInPlace();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Spatial Keyboard Calibration Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }
}
