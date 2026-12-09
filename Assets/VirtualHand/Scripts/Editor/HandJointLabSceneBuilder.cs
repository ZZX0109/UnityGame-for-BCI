using System.IO;
using Neuralife.VirtualHand.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Builds Assets/VirtualHand/Scenes/Diagnostics/HandJointLab.unity: one lab
    /// component wired to left/right Elena hand prefab instances, each carrying
    /// its accepted HandRigDriver and native profile. Deterministic: the same
    /// builder run yields the same scene contents.
    /// </summary>
    public static class HandJointLabSceneBuilder
    {
        public const string ScenePath = "Assets/VirtualHand/Scenes/Diagnostics/HandJointLab.unity";
        private const string LeftPrefab = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        private const string RightPrefab = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        /// <summary>Entry point for -executeMethod in batchmode; saves the scene file.</summary>
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var labGo = new GameObject("HandJointLab");
            var lab = labGo.AddComponent<HandJointLab>();

            GameObject leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeftPrefab);
            GameObject rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RightPrefab);
            if (leftPrefab == null) { Debug.LogError($"[HandJointLabSceneBuilder] missing {LeftPrefab}"); return; }
            if (rightPrefab == null) { Debug.LogError($"[HandJointLabSceneBuilder] missing {RightPrefab}"); return; }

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
                Debug.LogError("[HandJointLabSceneBuilder] a hand prefab carries no HandRigDriver");
                return;
            }
            FirstPersonForearmSkinBuilder.Attach(lab.leftDriver, true);
            FirstPersonForearmSkinBuilder.Attach(lab.rightDriver, false);

            var focus = new GameObject("JointLabCameraFocus");
            focus.transform.position = new Vector3(0f, 0.08f, 0f);

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 42f;
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 20f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.045f, 0.07f, 1f);
            var orbit = cameraGo.AddComponent<HandJointLabOrbitCamera>();
            orbit.target = focus.transform;
            orbit.distance = 0.75f;
            orbit.pitch = 32f;

            var keyLightGo = new GameObject("Key Light");
            var keyLight = keyLightGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.15f;
            keyLight.color = new Color(0.92f, 0.96f, 1f);
            keyLightGo.transform.rotation = Quaternion.Euler(48f, -32f, 0f);

            var fillLightGo = new GameObject("Fill Light");
            var fillLight = fillLightGo.AddComponent<Light>();
            fillLight.type = LightType.Point;
            fillLight.range = 3f;
            fillLight.intensity = 0.65f;
            fillLight.color = new Color(0.45f, 0.65f, 1f);
            fillLightGo.transform.position = new Vector3(0f, 0.55f, -0.2f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.24f, 0.27f, 0.34f);

            var display = labGo.AddComponent<HandJointLabDisplay>();
            display.lab = lab;
            display.orbitCamera = orbit;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[HandJointLabSceneBuilder] wrote {ScenePath} with both hand drivers, camera, lighting and controls wired.");
        }
    }
}
