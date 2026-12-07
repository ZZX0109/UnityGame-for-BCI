// GLM-H17-132: builds Assets/VirtualHand/Scenes/Diagnostics/
// FingerSplayGeometryLab.unity — the saved bilateral task scene wiring the
// FingerSplayGeometryLab to the accepted HandJointLab + bilateral Elena
// hand prefabs, with a live status TextMesh and a capture camera.
// Deterministic: the same builder run yields the same scene contents.
using System.IO;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    public static class FingerSplayGeometryLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/FingerSplayGeometryLab.unity";
        public const string RootName = "FingerSplayGeometryLabRoot";
        private const string LeftPrefab =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        private const string RightPrefab =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        /// <summary>Entry point for -executeMethod in batchmode.</summary>
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject(RootName);
            var jointLab = root.AddComponent<HandJointLab>();
            var lab = root.AddComponent<FingerSplayGeometryLab>();
            lab.JointLab = jointLab;

            GameObject leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeftPrefab);
            GameObject rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RightPrefab);
            if (leftPrefab == null) { Debug.LogError("[Splay] missing " + LeftPrefab); return; }
            if (rightPrefab == null) { Debug.LogError("[Splay] missing " + RightPrefab); return; }

            GameObject left = (GameObject)PrefabUtility.InstantiatePrefab(leftPrefab, scene);
            left.name = "ElenaHand_L";
            left.transform.SetPositionAndRotation(
                new Vector3(-0.25f, 0.06f, 0f), Quaternion.identity);
            GameObject right = (GameObject)PrefabUtility.InstantiatePrefab(rightPrefab, scene);
            right.name = "ElenaHand_R";
            right.transform.SetPositionAndRotation(
                new Vector3(0.25f, 0.06f, 0f), Quaternion.identity);

            jointLab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            jointLab.rightDriver = right.GetComponentInChildren<HandRigDriver>();
            if (jointLab.leftDriver == null || jointLab.rightDriver == null)
            {
                Debug.LogError("[Splay] a hand prefab carries no HandRigDriver");
                return;
            }

            // live status screen (world-space TextMesh, +Z-facing camera)
            var screen = new GameObject("StatusScreen").transform;
            screen.SetParent(root.transform, false);
            screen.localPosition = new Vector3(0f, 0.22f, -0.15f);
            screen.rotation = Quaternion.Euler(0f, 180f, 0f);
            var mesh = screen.gameObject.AddComponent<TextMesh>();
            mesh.fontSize = 48;
            mesh.characterSize = 0.0045f;
            mesh.anchor = TextAnchor.UpperCenter;
            mesh.color = Color.white;
            mesh.text = "FingerSplayGeometryLab\nselect side + pair, spread";
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            mesh.font = font;
            mesh.GetComponent<MeshRenderer>().sharedMaterial = font.material;

            // r2 (review hour0545): wire the screen into the lab so the
            // live operator status is ON the committed scene
            var labRef = root.GetComponent<FingerSplayGeometryLab>();
            if (labRef != null) labRef.StatusScreen = mesh;

            // capture camera
            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 42f;
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 20f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.045f, 0.07f, 1f);
            cameraGo.transform.position = new Vector3(0f, 0.2f, 1.1f);
            cameraGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.08f, 0f) - cameraGo.transform.position);

            EditorSceneManager.MarkSceneDirty(scene);
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[Splay] saved " + ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Finger Splay Geometry Lab")]
        public static void BuildFromMenu() => BuildScene();
    }
}
