using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-140: builds the saved GradedJointTargetLab.unity — both
    /// Elena hands on the accepted HandJointLab, the graded per-joint
    /// target observer, a directional light and a readable provenance
    /// label. Batchmode entry point (fully-qualified in -executeMethod).
    /// </summary>
    public static class GradedJointTargetLabBuilder
    {
        public const string RootName = "GradedJointTargetLabRoot";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/GradedJointTargetLab.unity";

        [MenuItem("Neuralife/Build GradedJointTargetLab")]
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
            left.name = "ElenaHand_L";
            left.transform.SetParent(root.transform, false);
            var right = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab"),
                new Vector3(0.35f, 0.06f, 0f), Quaternion.identity);
            right.name = "ElenaHand_R";
            right.transform.SetParent(root.transform, false);
            lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();

            var graded = root.AddComponent<GradedJointTargetLab>();
            graded.lab = lab;
            lab.Bind();

            var lightGo = new GameObject("SceneLight");
            lightGo.transform.SetParent(root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var labelGo = new GameObject("ProvenanceLabel");
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.position = new Vector3(0f, -0.42f, 0f);
            labelGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            var label = labelGo.AddComponent<TextMesh>();
            label.fontSize = 48;
            label.characterSize = 0.012f;
            label.anchor = TextAnchor.LowerCenter;
            label.color = Color.white;
            label.font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            label.GetComponent<MeshRenderer>().sharedMaterial =
                label.font.material;
            label.text = "GRADED JOINT TARGET - per-joint MCP/PIP/DIP " +
                "error on actual bones\nMANUAL software - virtual-hand " +
                "simulation, no patient measurement";

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[H17-140] built " + ScenePath);
        }
    }
}
