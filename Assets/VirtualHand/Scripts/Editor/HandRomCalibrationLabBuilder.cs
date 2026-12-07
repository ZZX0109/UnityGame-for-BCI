using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-127: builds the saved HandRomCalibrationLab.unity — both
    /// Elena hands on the accepted HandJointLab, the side-isolated ROM
    /// calibration evaluator, a directional light for the evidence
    /// capture, and a readable provenance label. Batchmode entry point.
    /// </summary>
    public static class HandRomCalibrationLabBuilder
    {
        public const string RootName = "HandRomCalibrationLabRoot";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandRomCalibrationLab.unity";

        [MenuItem("Neuralife/Build HandRomCalibrationLab")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject(RootName);

            var labGo = new GameObject("HandJointLab");
            labGo.transform.SetParent(root.transform, false);
            var lab = labGo.AddComponent<HandJointLab>();

            var left = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"),
                new Vector3(-0.35f, 0.06f, 0f), Quaternion.identity);
            left.name = "Hand_L";
            left.transform.SetParent(root.transform, false);
            var right = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab"),
                new Vector3(0.35f, 0.06f, 0f), Quaternion.identity);
            right.name = "Hand_R";
            right.transform.SetParent(root.transform, false);
            lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();

            var calib = root.AddComponent<HandRomCalibrationLab>();
            calib.lab = lab;
            lab.Bind();

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // provenance label (always truthful: software ranges only)
            var labelGo = new GameObject("ProvenanceLabel");
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.position = new Vector3(0f, 0.55f, 0f);
            labelGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var label = labelGo.AddComponent<TextMesh>();
            label.fontSize = 48;
            label.characterSize = 0.012f;
            label.anchor = TextAnchor.UpperCenter;
            label.color = Color.white;
            label.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            label.GetComponent<MeshRenderer>().sharedMaterial =
                label.font.material;
            label.text = "ROM CALIBRATION — software output ranges,\n" +
                "NOT measured patient joint range";

            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(
                Application.dataPath, "..",
                "Assets/VirtualHand/Scenes/Diagnostics"
                    .Replace('/', System.IO.Path.DirectorySeparatorChar)));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-127] built " + ScenePath);
        }
    }
}
