// GLM-H17-135 r1: builds and saves the SpatialFingertipTargetLab scene —
// both Elena hands with per-side ElenaSkinContactSamplers, the movable
// target marker, the live status screen and the capture camera.
// Entry point for -executeMethod in batchmode.
using System.IO;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public static class SpatialFingertipTargetLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/SpatialFingertipTargetLab.unity";
        public const string RootName = "SpatialFingertipTargetLabRoot";
        public const string LeftSamplerName = "LeftSampler";
        public const string RightSamplerName = "RightSampler";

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
            var lab = root.AddComponent<SpatialFingertipTargetLab>();

            // r6 (review 2026-12-08-1247): the approved authorized input
            // ingress lives on the lab root — router + host + two minimal
            // child rigs created BEFORE the router component (router
            // Awake runs EnsureDrivers immediately; without dummies it
            // would claim the Elena rig drivers and dead-end
            // HandJointLab writes)
            var ingressGo = new GameObject("AuthorizedIngressDrivers");
            ingressGo.transform.SetParent(root.transform, false);
            ingressGo.AddComponent<HandRigDriver>().SetMirrored(true);
            ingressGo.AddComponent<HandRigDriver>();
            var authRouter = root.AddComponent<HandInputRouter>();
            var authHost = root.AddComponent<VirtualHandHost>();
            authHost.inputRouter = authRouter;
            lab.authorizedInputRouter = authRouter;

            // r2: the accepted HandJointLab is the authorized manual
            // drive seam the operator layer and tests flex the fingers
            // through (left/right drivers wired below)
            var jointLab = root.AddComponent<HandJointLab>();

            var left = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(LeftPrefab), scene);
            left.name = "ElenaHand_L";
            left.transform.SetPositionAndRotation(
                new Vector3(-0.25f, 0.06f, 0f), Quaternion.identity);
            var right = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(RightPrefab), scene);
            right.name = "ElenaHand_R";
            right.transform.SetPositionAndRotation(
                new Vector3(0.25f, 0.06f, 0f), Quaternion.identity);

            jointLab.leftDriver = left.GetComponentInChildren<HandRigDriver>();
            jointLab.rightDriver =
                right.GetComponentInChildren<HandRigDriver>();

            var leftSamplerGo = new GameObject(LeftSamplerName);
            leftSamplerGo.transform.SetParent(root.transform, false);
            var leftSampler = leftSamplerGo.AddComponent<ElenaSkinContactSampler>();
            leftSampler.hand = FingerContactHand.Left;
            leftSampler.handDriver = left.GetComponentInChildren<HandRigDriver>();

            var rightSamplerGo = new GameObject(RightSamplerName);
            rightSamplerGo.transform.SetParent(root.transform, false);
            var rightSampler = rightSamplerGo.AddComponent<ElenaSkinContactSampler>();
            rightSampler.hand = FingerContactHand.Right;
            rightSampler.handDriver = right.GetComponentInChildren<HandRigDriver>();

            if (leftSampler.handDriver == null ||
                rightSampler.handDriver == null)
            {
                Debug.LogError("[PatV135] a hand prefab carries no HandRigDriver");
                return;
            }

            // the operator-movable target: a small bright sphere at the
            // workspace centre, reachable by both index tips
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "TargetMarker";
            marker.transform.SetParent(root.transform, false);
            marker.transform.position = new Vector3(0f, 0.12f, 0.05f);
            marker.transform.localScale = new Vector3(
                0.02f, 0.02f, 0.02f);
            marker.GetComponent<Renderer>().material.color =
                new Color(1f, 0.55f, 0.1f);
            lab.targetMarker = marker.transform;

            lab.leftSampler = leftSampler;
            lab.rightSampler = rightSampler;

            // live status screen (world-space TextMesh, camera-facing)
            var screen = new GameObject("StatusScreen").transform;
            screen.SetParent(root.transform, false);
            screen.localPosition = new Vector3(0f, 0.24f, -0.15f);
            screen.rotation = Quaternion.Euler(0f, 180f, 0f);
            var mesh = screen.gameObject.AddComponent<TextMesh>();
            mesh.fontSize = 48;
            mesh.characterSize = 0.0045f;
            mesh.anchor = TextAnchor.UpperCenter;
            mesh.color = Color.white;
            mesh.text = "SpatialFingertipTargetLab\nselect side/finger, move target, reach";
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
            cameraGo.transform.position = new Vector3(0f, 0.25f, 1.15f);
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
            Debug.Log("[PatV135] saved " + ScenePath);
        }

        [MenuItem("Neuralife/VirtualHand/Build Spatial Fingertip Target Lab")]
        public static void BuildFromMenu() => BuildScene();
    }
}
