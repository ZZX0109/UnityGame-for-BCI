// GLM-H13-102 (P0): builds the SAVED bilateral hover-keyboard lab
// scene — the accepted H12-106 FingertipFrameIngress, the accepted
// H12-022 DexterousInputLabBridge, the accepted H13-101 calibration lab
// (the board pose / personal-scale owner) and the task-owned
// HoverPressFrameGate preflight + HoverPressRuntimeFeed bilateral live
// frame source, wired exactly as the runtime composition does
// (feed -> gate -> ingress -> bridge). Editor persistence only;
// idempotent for tests.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.SpatialKeyboardCalibration;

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

            // r4 (review v12): the ACCEPTED H13-101 calibration lab owns
            // the board pose / personal scale; its Profile.Revision is
            // the calibration event the gate resets on.
            var lab = root.GetComponent<SpatialKeyboardCalibrationLab>()
                      ?? root.AddComponent<SpatialKeyboardCalibrationLab>();
            lab.bridge = bridge;
            lab.calibratedBoard = boardT;

            ingress.board = boardT;
            bridge.frameIngress = ingress;
            bridge.board = boardT;
            gate.ingress = ingress;
            gate.board = boardT;

            // r4 (review v12): the bilateral probe anchors — five visible
            // tip markers per hand the operator drives over the board.
            var probeLeft = EnsureProbe(root.transform, "ProbeLeft",
                new Color(0.30f, 0.55f, 0.95f),
                boardT.position - boardT.right * 0.06f +
                boardT.up * 0.03f);
            var probeRight = EnsureProbe(root.transform, "ProbeRight",
                new Color(0.95f, 0.55f, 0.20f),
                boardT.position + boardT.right * 0.06f +
                boardT.up * 0.03f);

            // r4 (review v12): the live frame source — queues bilateral
            // MANUAL frames through the gate's QueueRuntimeFrame and
            // forwards the lab's Profile.Revision changes to the gate.
            var feed = root.GetComponent<HoverPressRuntimeFeed>()
                       ?? root.AddComponent<HoverPressRuntimeFeed>();
            feed.gate = gate;
            feed.calibrationLab = lab;
            feed.bridge = bridge;
            feed.probeLeft = probeLeft;
            feed.probeRight = probeRight;

            // r5 (review v15): the spec bilateral HANDS — real Elena
            // prefabs hovering above the board (editor-time
            // instantiation; the saved scene keeps the live rigs and
            // the capture shows hands, not just markers)
            if (root.transform.Find("ElenaHand_L") == null &&
                root.transform.Find("ElenaHand_R") == null)
            {
                var lPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab");
                var rPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
                if (lPrefab != null && rPrefab != null)
                {
                    var l = (GameObject)PrefabUtility.InstantiatePrefab(
                        lPrefab);
                    l.name = "ElenaHand_L";
                    l.transform.SetPositionAndRotation(
                        boardT.position - boardT.right * 0.10f +
                        boardT.up * 0.08f,
                        Quaternion.LookRotation(boardT.forward,
                                                boardT.up));
                    var r = (GameObject)PrefabUtility.InstantiatePrefab(
                        rPrefab);
                    r.name = "ElenaHand_R";
                    r.transform.SetPositionAndRotation(
                        boardT.position + boardT.right * 0.10f +
                        boardT.up * 0.08f,
                        Quaternion.LookRotation(boardT.forward,
                                                boardT.up));
                }
            }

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

            // r2 (review hour1415): the gate's typed suppression counter
            // screen, refreshed by the gate's own Update
            if (root.transform.Find("StatusScreen") == null)
            {
                var statusGo = new GameObject("StatusScreen");
                statusGo.transform.SetParent(root.transform, false);
                statusGo.transform.position = new Vector3(-0.24f, 0.13f, 0.30f);
                statusGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                var mesh = statusGo.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0032f;
                mesh.anchor = TextAnchor.UpperCenter;
                mesh.color = Color.white;
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                mesh.GetComponent<MeshRenderer>().sharedMaterial =
                    font.material;
            }

            // r4 (review v12): the live depth / direction / source /
            // text screen (the feed refreshes it every Update).
            if (root.transform.Find("ProbeStatusScreen") == null)
            {
                var screenGo = new GameObject("ProbeStatusScreen");
                screenGo.transform.SetParent(root.transform, false);
                screenGo.transform.position = new Vector3(0.24f, -0.02f, 0.30f);
                screenGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                var mesh = screenGo.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0032f;
                mesh.anchor = TextAnchor.UpperCenter;
                mesh.color = Color.white;
                Font font2 = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font2;
                mesh.GetComponent<MeshRenderer>().sharedMaterial =
                    font2.material;
                feed.probeStatusScreen = mesh;
            }

            // a capture camera for the evidence screenshot
            if (root.transform.Find("CaptureCamera") == null)
            {
                var camGo = new GameObject("CaptureCamera");
                camGo.transform.SetParent(root.transform, false);
                camGo.transform.position = new Vector3(0f, 0.22f, 0.85f);
                camGo.transform.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 0.05f, 0.35f) -
                    new Vector3(0f, 0.22f, 0.85f));
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 58f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.03f, 0.05f, 0.08f, 1f);
            }
            return gate;
        }

        /// <summary>r4: creates (or completes) a bilateral probe anchor
        /// with five visible unlit tip markers; idempotent.</summary>
        static Transform EnsureProbe(Transform parent, string name,
            Color color, Vector3 worldPos)
        {
            var anchor = parent.Find(name);
            if (anchor == null)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                anchor = go.transform;
                for (int i = 0; i < 5; i++)
                {
                    var tip = GameObject.CreatePrimitive(
                        PrimitiveType.Sphere);
                    tip.name = "Tip" + i;
                    tip.transform.SetParent(anchor, false);
                    tip.transform.localScale =
                        new Vector3(0.006f, 0.006f, 0.006f);
                    tip.transform.localPosition =
                        new Vector3(-0.024f + i * 0.012f, 0f, 0f);
                    Object.Destroy(tip.GetComponent<Collider>());
                    var mr = tip.GetComponent<MeshRenderer>();
                    var unlit = Shader.Find("Unlit/Color")
                                ?? Shader.Find("Universal Render Pipeline/Unlit");
                    var mat = new Material(unlit);
                    mat.color = color;
                    mr.sharedMaterial = mat;
                }
            }
            anchor.position = worldPos;
            anchor.rotation = Quaternion.identity;
            return anchor;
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
