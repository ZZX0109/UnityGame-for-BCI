using System;
using System.IO;
using Neuralife.VirtualHand.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Creates an isolated anatomical control scene by copying the existing
    /// R20 DemoHub presentation, removing its mode-switch controller, and
    /// instantiating the existing single Host/Router/Elena prefab chain.
    /// </summary>
    public static class AnatomicalHandResponseLabSceneBuilder
    {
        public const string SourceScenePath = "Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity";
        public const string ScenePath = "Assets/VirtualHand/Experiments/AnatomicalHandControl/AnatomicalHandLab.unity";
        const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string DemoControllerObjectName = "NeuralifeDemoController";
        const string DemoControllerTypeName = "NeuralifeDemoController";

        [MenuItem("Neuralife/Virtual Hand/Build Anatomical Hand Lab")]
        public static void BuildScene()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScenePath) == null)
                throw new FileNotFoundException("The R20 DemoHub source scene is missing.", SourceScenePath);
            GameObject handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            if (handsPrefab == null)
                throw new FileNotFoundException("The existing FirstPersonHands prefab is missing.", HandsPrefabPath);

            Scene scene = EditorSceneManager.OpenScene(SourceScenePath, OpenSceneMode.Single);
            GameObject demoObject = GameObject.Find(DemoControllerObjectName);
            if (demoObject == null)
                throw new InvalidDataException("The source DemoHub has no NeuralifeDemoController object.");

            MonoBehaviour demoController = null;
            var behaviours = demoObject.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
                if (behaviours[i] != null && behaviours[i].GetType().Name == DemoControllerTypeName)
                    demoController = behaviours[i];
            if (demoController == null)
                throw new InvalidDataException("The source object is missing its existing R20 DemoController.");
            UnityEngine.Object.DestroyImmediate(demoController);
            demoObject.name = "AnatomicalHandLab";

            if (demoObject.GetComponent<AnatomicalHandResponseLab>() == null)
                demoObject.AddComponent<AnatomicalHandResponseLab>();

            GameObject hands = PrefabUtility.InstantiatePrefab(handsPrefab, scene) as GameObject;
            if (hands == null)
                throw new InvalidOperationException("Unity could not instantiate the existing FirstPersonHands prefab.");
            hands.name = "FirstPersonHands_AnatomicalLab";
            ConfigureLabCamera(hands.transform);

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new IOException("Unity could not save " + ScenePath);

            AssetDatabase.Refresh();
            Debug.Log("[AnatomicalHandResponseLab] Built " + ScenePath +
                      " with one existing FirstPersonHands Host/Router/Elena single-writer chain and direct authorized MANUAL controls.");
        }

        static void ConfigureLabCamera(Transform target)
        {
            GameObject cameraObject = GameObject.FindGameObjectWithTag("MainCamera");
            Camera camera = cameraObject != null ? cameraObject.GetComponent<Camera>() : null;
            if (camera == null)
                throw new InvalidDataException("The source DemoHub scene has no Main Camera.");

            HandJointLabOrbitCamera orbit = camera.GetComponent<HandJointLabOrbitCamera>();
            if (orbit == null)
                orbit = camera.gameObject.AddComponent<HandJointLabOrbitCamera>();
            orbit.target = target;
            orbit.distance = 0.85f;
            orbit.yaw = 0f;
            orbit.pitch = 32f;
            orbit.autoOrbit = false;

            Quaternion rotation = Quaternion.Euler(orbit.pitch, orbit.yaw, 0f);
            camera.transform.position = target.position + rotation * new Vector3(0f, 0f, -orbit.distance);
            camera.transform.LookAt(target.position, Vector3.up);
            camera.fieldOfView = 50f;
        }
    }
}
