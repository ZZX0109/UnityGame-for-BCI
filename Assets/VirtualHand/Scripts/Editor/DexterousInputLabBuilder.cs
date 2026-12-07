// Task-owned GLM-H12-020 r1: builds and saves the interactive
// DexterousInputLab.unity scene — the ACCEPTED H12-022 lab hierarchy
// (BuildLabScene: keyboard board, ingress, bridge, visible keys, text
// screen) plus this task's DexterousInputLabDriver and a capture camera.
// Entry point for -executeMethod in batchmode.
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.DexterousInputLab
{
    public static class DexterousInputLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/DexterousInputLab.unity";

        /// <summary>Entry point for -executeMethod in batchmode.</summary>
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // the ACCEPTED H12-022 hierarchy: board + ingress + bridge +
            // visible keys + text screen, all in one root
            var root = DexterousInputLabBridge.BuildLabScene();
            if (root == null)
            {
                Debug.LogError("[DexterousInputLabBuilder] BuildLabScene returned null");
                return;
            }

            // this task's interactive driver, bound to the existing consumer
            var driver = root.AddComponent<DexterousInputLabDriver>();
            var bridge = root.GetComponent<DexterousInputLabBridge>();
            driver.BindExistingConsumer(bridge);

            // r14 (review hour0445): the shared bridge stays at its accepted
            // H12-022 content - this task's scene customizations live in the
            // task-owned builder. Replace the bridge-built FULL-SIZE hands
            // with board-scale lab hands under RENAMED roots (LabHand_*):
            // the bridge's baseline display follower finds "Hand_L"/"Hand_R"
            // and would write world poses onto a scaled bone chain (the torn
            // r13 capture), so the renamed roots keep it inert; this task's
            // own driver does the parent-local display retarget instead.
            foreach (var staleName in new[] { "Hand_L", "Hand_R" })
            {
                var stale = root.transform.Find(staleName);
                if (stale != null) Object.DestroyImmediate(stale.gameObject);
            }
            foreach (var (handName, x) in new[] { ("LabHand_L", -0.085f),
                                                 ("LabHand_R", 0.085f) })
            {
                if (root.transform.Find(handName) != null) continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_" +
                    (handName.EndsWith("_L") ? "L" : "R") + ".prefab");
                if (prefab == null) break; // baseline without prefabs still plays
                // plain Instantiate + direct transform writes (the r13
                // finding: PrefabUtility scale overrides silently never
                // serialized onto the Elena prefab — the giant-hands bug)
                var hand = Object.Instantiate(prefab);
                hand.name = handName;
                hand.transform.SetParent(root.transform, false);
                hand.transform.localScale = new Vector3(0.06f, 0.06f, 0.06f);
                // flanking the key field: fingertips hover the OUTER key
                // columns, palm and forearm run off-board so no mesh hides
                // the keyboard or the text screens
                hand.transform.localPosition = new Vector3(x, 0.005f, 0.03f);
                hand.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            }

            // the operable-controls placard is COMMITTED scene content (the
            // review reads it from the saved scene, not a test-side add)
            var controls = root.transform.Find("OperableControls");
            if (controls == null)
            {
                controls = new GameObject("OperableControls").transform;
                controls.SetParent(root.transform, false);
                controls.localPosition = new Vector3(0f, 0.02f, 0.14f);
                controls.rotation = Quaternion.Euler(0f, 180f, 0f);
                var cm = controls.gameObject.AddComponent<TextMesh>();
                cm.fontSize = 48;
                cm.characterSize = 0.0032f;
                cm.anchor = TextAnchor.MiddleCenter;
                cm.color = new Color(0.85f, 0.93f, 1f);
                Font font2 = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                cm.font = font2;
                cm.GetComponent<MeshRenderer>().sharedMaterial = font2.material;
            }
            controls.GetComponent<TextMesh>().text =
                "OPERABLE CONTROLS (GUI handlers)\n" +
                "side: Left/Right   tip: Thumb..Pinky\n" +
                "key field + PRESS   Begin trial\n" +
                "Backspace / Shift / Hold-repeat\n" +
                "source: MANUAL (software-only lab)";

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 45f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.045f, 0.07f, 1f);
            cameraGo.transform.SetPositionAndRotation(
                new Vector3(0f, 0.9f, -1.4f),
                Quaternion.LookRotation(new Vector3(0f, 0.3f, 0f) - cameraGo.transform.position));
            cameraGo.AddComponent<AudioListener>();

            var lightGo = new GameObject("Key Light");
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[DexterousInputLabBuilder] saved " + ScenePath);
        }
    }
}
