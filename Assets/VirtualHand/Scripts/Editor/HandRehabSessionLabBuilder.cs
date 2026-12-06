// Task-owned GLM-H17-121 r1: builds and saves the bilateral rehab session
// scene (HandRehabSessionLab.unity): two real Elena prefabs driven by the
// diagnostic HandJointLab (the accepted single control writer), the session
// controller, and a capture camera. Entry point for -executeMethod in
// batchmode.
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class HandRehabSessionLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandRehabSessionLab.unity";
        const string LeftPrefab = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        const string RightPrefab = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        /// <summary>Entry point for -executeMethod in batchmode; saves the scene file.</summary>
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeftPrefab);
            GameObject rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RightPrefab);
            if (leftPrefab == null) { Debug.LogError($"[RehabSessionLabBuilder] missing {LeftPrefab}"); return; }
            if (rightPrefab == null) { Debug.LogError($"[RehabSessionLabBuilder] missing {RightPrefab}"); return; }

            var labGo = new GameObject("HandJointLab");
            var lab = labGo.AddComponent<Diagnostics.HandJointLab>();

            GameObject left = (GameObject)PrefabUtility.InstantiatePrefab(leftPrefab, scene);
            left.name = "ElenaHand_L";
            left.transform.SetPositionAndRotation(new Vector3(-0.25f, 0.06f, 0f), Quaternion.identity);
            GameObject right = (GameObject)PrefabUtility.InstantiatePrefab(rightPrefab, scene);
            right.name = "ElenaHand_R";
            right.transform.SetPositionAndRotation(new Vector3(0.25f, 0.06f, 0f), Quaternion.identity);

            lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();
            if (lab.leftDriver == null || lab.rightDriver == null)
            {
                Debug.LogError("[RehabSessionLabBuilder] a hand prefab carries no HandRigDriver");
                return;
            }

            var controllerGo = new GameObject("RehabSessionController");
            var controller = controllerGo.AddComponent<HandRehabSessionLabController>();
            controller.lab = lab;

            var focus = new GameObject("SessionCameraFocus");
            focus.transform.position = new Vector3(0f, 0.08f, 0f);

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 42f;
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 20f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.045f, 0.07f, 1f);
            cameraGo.transform.SetPositionAndRotation(
                new Vector3(0f, 0.35f, -1.1f),
                Quaternion.LookRotation(new Vector3(0f, 0.08f, 0f) - cameraGo.transform.position));
            cameraGo.AddComponent<AudioListener>();

            var lightGo = new GameObject("Key Light");
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[RehabSessionLabBuilder] saved " + ScenePath);
        }
    }
}
