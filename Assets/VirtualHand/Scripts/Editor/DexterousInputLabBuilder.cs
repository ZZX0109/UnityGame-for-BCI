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
