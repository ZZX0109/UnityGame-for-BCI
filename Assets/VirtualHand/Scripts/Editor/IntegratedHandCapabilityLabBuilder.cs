// GLM-H17-114: deterministic Editor builder for the integrated capability
// lab. ONE Host/Router instance backs the whole scene; the existing labs
// (HandJointLab, ContactGraspLab components, VirtualKeyboardLab) are reused,
// never duplicated. Scene saved at Assets/VirtualHand/Scenes/Diagnostics/
// IntegratedHandCapabilityLab.unity.
using System.IO;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    public static class IntegratedHandCapabilityLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/IntegratedHandCapabilityLab.unity";
        public const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        /// <summary>Entry point for -executeMethod in batchmode.</summary>
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);

            GameObject handsAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            if (handsAsset == null)
            {
                Debug.LogError("[IntegratedLab] missing " + HandsPrefabPath);
                return;
            }

            // ONE Host/Router instance: the production prefab carries both.
            var hands = (GameObject)PrefabUtility.InstantiatePrefab(handsAsset, scene);
            hands.name = "IntegratedLab_Hands";
            var host = hands.GetComponent<VirtualHandHost>();
            var router = hands.GetComponent<HandInputRouter>();
            if (host == null || router == null)
            {
                Debug.LogError("[IntegratedLab] the hands prefab must carry " +
                               "Host and Router");
                return;
            }

            // joint pose display (existing lab component, reused)
            var jointLabGo = new GameObject("JointPoseDisplay");
            jointLabGo.AddComponent<HandJointLab>();

            // keyboard text pipeline (existing H12 components, reused):
            // the board carries the canonical geometry, the ingress owns the
            // episode/text buffer, and the orchestrator feeds BOTH from the
            // shared confirmed contact batch (r2: no isolated component).
            var keyboardGo = new GameObject("KeyboardLab");
            var ingress = keyboardGo.AddComponent<KeyboardContactIngress>();
            var board = new GameObject("CanonicalKeyboardBoard");
            board.transform.position = new Vector3(0f, 0.02f, 0f);
            ingress.board = board.transform;
            var boardVisual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            boardVisual.name = "KeyboardBoardSurface";
            boardVisual.transform.SetParent(board.transform, false);
            boardVisual.transform.localScale = new Vector3(0.44f, 0.01f, 0.15f);
            Object.DestroyImmediate(boardVisual.GetComponent<Collider>());

            // the orchestrator: task-owned, wires the three views together
            var labGo = new GameObject("IntegratedHandCapabilityLab");
            var lab = labGo.AddComponent<IntegratedHandCapabilityLab>();
            lab.host = host;
            lab.inputRouter = router;
            lab.keyboardIngress = ingress;
            lab.keyboardBoard = board.transform;

            var statusGo = new GameObject("LabStatus");
            statusGo.transform.position = new Vector3(-0.3f, 0.35f, 0.1f);
            var status = statusGo.AddComponent<TextMesh>();
            status.characterSize = 0.012f;
            status.fontSize = 42;
            status.anchor = TextAnchor.UpperLeft;
            lab.statusText = status;

            var textGo = new GameObject("KeyboardText");
            textGo.transform.position = new Vector3(-0.3f, 0.28f, 0.1f);
            var text = textGo.AddComponent<TextMesh>();
            text.characterSize = 0.012f;
            text.fontSize = 42;
            text.anchor = TextAnchor.UpperLeft;
            lab.keyboardTextDisplay = text;

            // 16 region marker slots (H08-103 hand*8+region convention)
            var markerRoot = new GameObject("RegionEventMarkers");
            var markers = new Transform[16];
            for (int hand = 0; hand < 2; hand++)
            for (int region = 0; region < 8; region++)
            {
                int index = hand * 8 + region;
                var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                marker.name = "RegionMarker_" + (FingerContactHand)hand + "_" + region;
                marker.transform.SetParent(markerRoot.transform, false);
                marker.transform.localScale = Vector3.one * 0.006f;
                Object.DestroyImmediate(marker.GetComponent<Collider>());
                marker.SetActive(false);
                markers[index] = marker.transform;
            }
            lab.regionEventMarkers = markers;

            var cameraGo = new GameObject("LabCamera");
            cameraGo.transform.position = new Vector3(0f, 0.24f, -0.62f);
            cameraGo.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            cameraGo.AddComponent<Camera>();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                Debug.LogError("[IntegratedLab] could not save " + ScenePath);
                return;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[IntegratedLab] built " + ScenePath);
        }
    }
}
