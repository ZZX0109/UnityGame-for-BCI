// GLM-H13-102 (P0): builds the SAVED bilateral hover-keyboard lab
// scene — the accepted H12-106 FingertipFrameIngress, the accepted
// H12-022 DexterousInputLabBridge, the accepted H13-101 calibrated board
// pose and the task-owned HoverPressFrameGate preflight, wired exactly
// as the runtime composition does (gate -> ingress -> bridge). Editor
// persistence only; idempotent for tests.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;

namespace Neuralife.VirtualHand.EditorTools
{
    public static class HoverPressKeyboardSceneBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HoverPressKeyboardLab.unity";
        public const string RootName = "HoverPressKeyboardLabRoot";

        /// <summary>Builds (or idempotently completes) the lab hierarchy
        /// in the active scene. Returns the gate component.</summary>
        public static HoverPressFrameGate BuildInPlace()
        {
            var root = GameObject.Find(RootName);
            if (root == null)
                root = new GameObject(RootName);

            var bridge = root.GetComponent<DexterousInputLabBridge>()
                         ?? root.AddComponent<DexterousInputLabBridge>();
            var ingress = root.GetComponent<FingertipFrameIngress>()
                          ?? root.AddComponent<FingertipFrameIngress>();
            var gate = root.GetComponent<HoverPressFrameGate>()
                       ?? root.AddComponent<HoverPressFrameGate>();

            // the CALIBRATED board transform (H13-101 supplies the pose;
            // this scene freezes a canonical origin/rotation for the
            // saved lab)
            var boardT = root.transform.Find("CalibratedBoard");
            if (boardT == null)
            {
                boardT = new GameObject("CalibratedBoard").transform;
                boardT.SetParent(root.transform, false);
                boardT.position = new Vector3(0f, 0f, 0.35f);
                boardT.rotation = Quaternion.Euler(15f, 0f, 0f);
            }

            ingress.board = boardT;
            bridge.frameIngress = ingress;
            bridge.board = boardT;
            gate.ingress = ingress;
            gate.board = boardT;

            // visible reference geometry: a board slab + three colored
            // key blocks so the evidence capture shows real content
            if (boardT.Find("KeyVisual") == null)
            {
                var slab = GameObject.CreatePrimitive(
                    PrimitiveType.Cube);
                slab.name = "BoardSlab";
                slab.transform.SetParent(boardT, false);
                slab.transform.localScale = new Vector3(0.3f, 0.004f, 0.12f);
                slab.transform.localPosition = new Vector3(0f, 0f, 0f);
                Object.Destroy(slab.GetComponent<Collider>());

                var keyColors = new[]
                {
                    new Color(0.85f, 0.32f, 0.28f),
                    new Color(0.30f, 0.62f, 0.85f),
                    new Color(0.36f, 0.75f, 0.40f),
                };
                for (int i = 0; i < 3; i++)
                {
                    var key = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    key.name = "KeyVisual" + i;
                    key.transform.SetParent(boardT, false);
                    key.transform.localScale =
                        new Vector3(0.018f, 0.002f, 0.018f);
                    key.transform.localPosition = new Vector3(
                        -0.04f + i * 0.04f, 0.003f, 0f);
                    Object.Destroy(key.GetComponent<Collider>());
                    var mr = key.GetComponent<MeshRenderer>();
                    var unlit = Shader.Find("Unlit/Color")
                                ?? Shader.Find("Universal Render Pipeline/Unlit");
                    var mat = new Material(unlit);
                    mat.color = keyColors[i];
                    mr.sharedMaterial = mat;
                }
            }

            // r2 (review hour1415): the live outcome display — the
            // gate's typed suppression counters + the bridge's text,
            // refreshed by the gate's own Update
            if (root.transform.Find("StatusScreen") == null)
            {
                var statusGo = new GameObject("StatusScreen");
                statusGo.transform.SetParent(root.transform, false);
                statusGo.transform.position = new Vector3(0f, 0.09f, 0.28f);
                statusGo.transform.rotation = Quaternion.Euler(15f, 0f, 0f);
                var mesh = statusGo.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.UpperCenter;
                mesh.color = Color.white;
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                mesh.GetComponent<MeshRenderer>().sharedMaterial =
                    font.material;
            }

            // a capture camera for the evidence screenshot
            if (root.transform.Find("CaptureCamera") == null)
            {
                var camGo = new GameObject("CaptureCamera");
                camGo.transform.SetParent(root.transform, false);
                camGo.transform.position = new Vector3(0f, 0.25f, 0.7f);
                camGo.transform.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 0f, 0.35f) -
                    new Vector3(0f, 0.25f, 0.7f));
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 45f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.03f, 0.05f, 0.08f, 1f);
            }
            return gate;
        }

        /// <summary>Builds a fresh scene with the lab and SAVES it. No
        /// global build-settings mutation — consumers load by path.</summary>
        public static void BuildAndSaveScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildInPlace();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Hover Press Keyboard Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }
}
