// GLM-H17-145: builds Assets/VirtualHand/Scenes/Diagnostics/
// PoseGuidanceLab.unity — the accepted H17-134 ActualPatternVerifierLab
// wiring plus the task-owned display-only PRESET_REFERENCE ghost layer:
// a visually distinct mirrored Elena hand per side, a guidance status
// screen, and the same capture camera. Deterministic in batchmode.
using System.IO;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Rehabilitation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    public static class PoseGuidanceLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/PoseGuidanceLab.unity";
        public const string RootName = "PoseGuidanceLabRoot";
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
            var lab = root.AddComponent<ActualPatternVerifier>();
            lab.JointLab = jointLab;
            var ghost = root.AddComponent<PoseGuidanceGhost>();
            ghost.JointLab = jointLab;
            ghost.Verifier = lab;
            ghost.GhostSide = HandSide.Right;

            GameObject leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeftPrefab);
            GameObject rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RightPrefab);
            if (leftPrefab == null) { Debug.LogError("[PoseG] missing " + LeftPrefab); return; }
            if (rightPrefab == null) { Debug.LogError("[PoseG] missing " + RightPrefab); return; }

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
                Debug.LogError("[PoseG] a hand prefab carries no HandRigDriver");
                return;
            }

            // r4: display-only ghosts for BOTH hands, offset so the
            // actual hands and the references stay visually distinct
            // (the verifier can arm either side; the ghost mirrors
            // whichever hand it commits)
            if (!ghost.InstantiateGhost(right, new Vector3(0f, 0f, -0.35f),
                    HandSide.Right) ||
                !ghost.InstantiateGhost(left, new Vector3(0f, 0f, 0.35f),
                    HandSide.Left))
            {
                Debug.LogError("[PoseG] ghost instantiation failed: " +
                               ghost.LastRefusal);
                return;
            }

            // guidance status screen (task-owned, distinct from the
            // verifier's own StatusScreen)
            var screen = new GameObject("GuidanceScreen").transform;
            screen.SetParent(root.transform, false);
            screen.localPosition = new Vector3(0f, 0.30f, -0.15f);
            screen.rotation = Quaternion.Euler(0f, 180f, 0f);
            var mesh = screen.gameObject.AddComponent<TextMesh>();
            mesh.fontSize = 44;
            mesh.characterSize = 0.0045f;
            mesh.anchor = TextAnchor.UpperCenter;
            mesh.color = new Color(0.65f, 0.85f, 1f);
            mesh.text = "PRESET_REFERENCE pose guidance\nselect pattern, calibrate, compare";
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            mesh.font = font;
            mesh.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            ghost.StatusLabel = mesh;

            // capture camera (same framing as the accepted lab)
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
            Debug.Log("[PoseG] saved " + ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Pose Guidance Lab")]
        public static void BuildFromMenu() => BuildScene();
    }
}
