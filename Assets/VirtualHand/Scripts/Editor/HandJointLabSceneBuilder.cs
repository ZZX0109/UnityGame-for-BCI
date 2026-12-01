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
            GameObject right = (GameObject)PrefabUtility.InstantiatePrefab(rightPrefab, scene);
            right.name = "ElenaHand_R";
            right.transform.SetPositionAndRotation(new Vector3(0f, 0f, -0.3f), Quaternion.identity);

            lab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            lab.rightDriver = right.GetComponentInChildren<HandRigDriver>();
            if (lab.leftDriver == null || lab.rightDriver == null)
            {
                Debug.LogError("[HandJointLabSceneBuilder] a hand prefab carries no HandRigDriver");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[HandJointLabSceneBuilder] wrote {ScenePath} with both hand drivers wired.");
        }
    }
}
