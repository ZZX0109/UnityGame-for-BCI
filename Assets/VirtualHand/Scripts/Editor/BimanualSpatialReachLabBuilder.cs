// GLM-H17-137 r1: builds and saves the BimanualSpatialReachLab scene —
// both Elena hands with per-side samplers, the accepted HandJointLab as
// the authorized drive seam, TWO operator-movable target markers, the
// live status screen and the capture camera. -executeMethod entry.
using System.IO;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class BimanualSpatialReachLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/BimanualSpatialReachLab.unity";
        public const string RootName = "BimanualSpatialReachLabRoot";

        const string LeftPrefab =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        const string RightPrefab =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        /// <summary>Entry point for -executeMethod in batchmode.</summary>
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject(RootName);
            var lab = root.AddComponent<BimanualSpatialReachLab>();
            var jointLab = root.AddComponent<HandJointLab>();

            // r8 (review v22): the saved scene carries its own PRODUCTION
            // authorized-input chain - VirtualHandHost + HandInputRouter
            // live in the scene, the router's EnsureDrivers claims the
            // real Elena drivers below the root, and the lab reads the
            // router's snapshots. Tests consume the scene's own chain
            // instead of building a fixture twin.
            var host = root.AddComponent<VirtualHandHost>();
            var router = root.AddComponent<HandInputRouter>();
            host.inputRouter = router;
            lab.inputRouter = router;
            lab.operatorHost = host; // r9: the scene's own grant issuer

            var left = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(LeftPrefab), scene);
            left.name = "ElenaHand_L";
            // r8 (review v22): FULLY unpack so the drivers become NATIVE
            // scene components - a nested prefab instance is saved as
            // stripped stubs whose serialized references dangle after
            // reload, which left the router with no drivers to claim.
            PrefabUtility.UnpackPrefabInstance(left,
                PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            // r8: parent BOTH hands under the lab root so the router's
            // EnsureDrivers child scan (and the whole chain) sees them
            left.transform.SetParent(root.transform, true);
            left.transform.SetPositionAndRotation(
                new Vector3(-0.25f, 0.06f, 0f), Quaternion.identity);
            var right = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(RightPrefab), scene);
            right.name = "ElenaHand_R";
            PrefabUtility.UnpackPrefabInstance(right,
                PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            right.transform.SetParent(root.transform, true);
            right.transform.SetPositionAndRotation(
                new Vector3(0.25f, 0.06f, 0f), Quaternion.identity);

            jointLab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            jointLab.rightDriver =
                right.GetComponentInChildren<HandRigDriver>();

            var leftSamplerGo = new GameObject("LeftSampler");
            leftSamplerGo.transform.SetParent(root.transform, false);
            var leftSampler =
                leftSamplerGo.AddComponent<ElenaSkinContactSampler>();
            leftSampler.hand = FingerContactHand.Left;
            leftSampler.handDriver = jointLab.leftDriver;

            var rightSamplerGo = new GameObject("RightSampler");
            rightSamplerGo.transform.SetParent(root.transform, false);
            var rightSampler =
                rightSamplerGo.AddComponent<ElenaSkinContactSampler>();
            rightSampler.hand = FingerContactHand.Right;
            rightSampler.handDriver = jointLab.rightDriver;

            lab.leftSampler = leftSampler;
            lab.rightSampler = rightSampler;
            lab.leftDriver = jointLab.leftDriver;
            lab.rightDriver = jointLab.rightDriver;

            lab.leftTarget = MakeTarget("LeftTarget",
                new Vector3(-0.28f, 0.14f, 0.04f),
                new Color(0.3f, 0.6f, 1f)).transform;
            lab.rightTarget = MakeTarget("RightTarget",
                new Vector3(0.28f, 0.14f, 0.04f),
                new Color(1f, 0.55f, 0.1f)).transform;

            var screen = new GameObject("StatusScreen").transform;
            screen.SetParent(root.transform, false);
            screen.localPosition = new Vector3(0f, 0.26f, -0.15f);
            screen.rotation = Quaternion.Euler(0f, 180f, 0f);
            var mesh = screen.gameObject.AddComponent<TextMesh>();
            mesh.fontSize = 48;
            mesh.characterSize = 0.0045f;
            mesh.anchor = TextAnchor.UpperCenter;
            mesh.color = Color.white;
            mesh.text = "BimanualSpatialReachLab\nM mode, C configure, H evaluate";
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            mesh.font = font;
            mesh.GetComponent<MeshRenderer>().sharedMaterial = font.material;

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 42f;
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 20f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.045f, 0.07f, 1f);
            cameraGo.transform.position = new Vector3(0f, 0.28f, 1.2f);
            cameraGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.1f, 0f) - cameraGo.transform.position);
            cameraGo.AddComponent<AudioListener>();

            var lightGo = new GameObject("Key Light");
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;

            EditorSceneManager.MarkSceneDirty(scene);
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[Bispat135] saved " + ScenePath);
        }

        static GameObject MakeTarget(string name, Vector3 position,
            Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.position = position;
            go.transform.localScale = new Vector3(0.02f, 0.02f, 0.02f);
            go.GetComponent<Renderer>().material.color = color;
            return go;
        }

        [MenuItem("Neuralife/VirtualHand/Build Bimanual Spatial Reach Lab")]
        public static void BuildFromMenu() => BuildScene();
    }
}
