using System;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Manipulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>Builds the R18 production-chain contact/grasp experiment.</summary>
    public static class ContactGraspLabBuilder
    {
        public const string Directory = "Assets/VirtualHand/Experiments/ContactGrasp";
        public const string ScenePath = Directory + "/ContactGraspLab.unity";
        public const string TracePath = Directory + "/ContactGraspTrace.ndjson";
        public const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        public const string TargetPrefabPath =
            "Assets/VirtualHand/Experiments/GraspGeometry/GraspGeometryTarget.prefab";

        [MenuItem("Neuralife/Virtual Hand/Build R18 Contact Grasp Lab")]
        public static void BuildScene()
        {
            EnsureFolders();
            GameObject handsAsset = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            GameObject targetAsset = AssetDatabase.LoadAssetAtPath<GameObject>(TargetPrefabPath);
            if (handsAsset == null)
                throw new InvalidOperationException("Missing FirstPersonHands prefab: " + HandsPrefabPath);
            if (targetAsset == null || targetAsset.GetComponent<GraspGeometryTarget>() == null)
                throw new InvalidOperationException("Missing reusable H09 target prefab: " + TargetPrefabPath);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scene.name = "ContactGraspLab";
            var root = new GameObject("R18_Astra_ContactGraspLab");
            AddEnvironment(root.transform);

            var hands = (GameObject)PrefabUtility.InstantiatePrefab(handsAsset, scene);
            hands.name = "FirstPersonHands_ProductionPrefab";
            hands.transform.SetParent(root.transform, false);
            var host = hands.GetComponent<VirtualHandHost>();
            var router = hands.GetComponent<HandInputRouter>();
            var provider = hands.GetComponent<XRHandsPoseProvider>();
            var pair = hands.GetComponent<ControllerHandPair>();
            if (host == null || router == null || provider == null || pair == null)
                throw new InvalidOperationException(
                    "FirstPersonHands must retain Host, Router, Provider and ControllerHandPair.");

            var samplers = new ElenaSkinContactSampler[2];
            foreach (HandRigDriver handDriver in hands.GetComponentsInChildren<HandRigDriver>(true))
            {
                FingerContactHand hand = handDriver.IsMirrored
                    ? FingerContactHand.Left : FingerContactHand.Right;
                var sampler = handDriver.GetComponent<ElenaSkinContactSampler>();
                if (sampler == null)
                    sampler = handDriver.gameObject.AddComponent<ElenaSkinContactSampler>();
                sampler.hand = hand;
                sampler.handDriver = handDriver;
                if (!sampler.TryResolve(out string reason))
                    throw new InvalidOperationException(hand + " Elena sampler: " + reason);
                samplers[(int)hand] = sampler;
            }
            if (samplers.Any(value => value == null))
                throw new InvalidOperationException("Both real Elena hands are required.");

            var targetRoot = new GameObject("ReusableContactTargets");
            targetRoot.transform.SetParent(root.transform, false);
            var targets = new[]
            {
                CreateTarget(targetAsset, targetRoot.transform, 101, "object-101-sphere",
                    GraspGeometryTarget.SurfaceShape.Sphere, new Color(0.2f, 0.7f, 1f, 0.55f)),
                CreateTarget(targetAsset, targetRoot.transform, 202, "object-202-cube",
                    GraspGeometryTarget.SurfaceShape.Box, new Color(1f, 0.65f, 0.2f, 0.55f)),
                CreateTarget(targetAsset, targetRoot.transform, 303, "object-303-cylinder",
                    GraspGeometryTarget.SurfaceShape.Cylinder, new Color(0.5f, 1f, 0.45f, 0.55f)),
            };

            var driverObject = new GameObject("ContactGraspProductionChainDriver");
            driverObject.transform.SetParent(root.transform, false);
            var driver = driverObject.AddComponent<ContactGraspLabDriver>();
            driver.host = host;
            driver.inputRouter = router;
            driver.trackedProvider = provider;
            driver.handSamplers = samplers;
            driver.targets = targets;
            driver.autoRun = true;
            driver.exportRelativePath = TracePath;
            var palmRecorder = driverObject.AddComponent<PalmManipulationRecorder>();
            palmRecorder.captureMode = PalmManipulationCaptureMode.AcceptedRuntimeObservation;
            palmRecorder.handSamplers = samplers;
            palmRecorder.objects = targets;
            palmRecorder.timestampToleranceS = 0d;
            palmRecorder.playOnStart = false;
            palmRecorder.exportRelativePath =
                Directory + "/PalmAcceptedRuntimeObservations.ndjson";
            driver.palmRuntimeRecorder = palmRecorder;

            CreateVisuals(root.transform, driver);
            AddContractMarkers(root.transform);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[R18] Built " + ScenePath);
        }

        public static void BuildSceneFromCommandLine() => BuildScene();

        static GraspGeometryTarget CreateTarget(GameObject prefab, Transform parent,
                                                int objectId, string targetId,
                                                GraspGeometryTarget.SurfaceShape shape,
                                                Color color)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab,
                parent.gameObject.scene);
            instance.name = targetId;
            instance.transform.SetParent(parent, false);
            instance.transform.position = new Vector3(0f, -3f - objectId * 0.001f, 0f);
            instance.transform.rotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            var target = instance.GetComponent<GraspGeometryTarget>();
            target.objectId = objectId;
            target.targetId = targetId;
            target.shape = shape;
            target.sphereRadiusM = 0.04f;
            target.boxSizeM = new Vector3(0.07f, 0.05f, 0.07f);
            target.cylinderRadiusM = 0.035f;
            target.cylinderHeightM = 0.09f;

            PrimitiveType primitive = shape == GraspGeometryTarget.SurfaceShape.Sphere
                ? PrimitiveType.Sphere : shape == GraspGeometryTarget.SurfaceShape.Box
                    ? PrimitiveType.Cube : PrimitiveType.Cylinder;
            GameObject visual = GameObject.CreatePrimitive(primitive);
            visual.name = "Visual_" + shape;
            visual.transform.SetParent(instance.transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = shape == GraspGeometryTarget.SurfaceShape.Sphere
                ? Vector3.one * target.sphereRadiusM * 2f
                : shape == GraspGeometryTarget.SurfaceShape.Box ? target.boxSizeM
                : new Vector3(target.cylinderRadiusM * 2f,
                    target.cylinderHeightM * 0.5f, target.cylinderRadiusM * 2f);
            target.sceneCollider = visual.GetComponent<Collider>();
            var renderer = visual.GetComponent<Renderer>();
            if (renderer != null)
            {
                var material = new Material(Shader.Find("Standard"))
                {
                    name = targetId + "_LabMaterial",
                    color = color,
                };
                renderer.sharedMaterial = material;
            }
            return target;
        }

        static void CreateVisuals(Transform parent, ContactGraspLabDriver driver)
        {
            var root = new GameObject("FiveFingerContactVisualization");
            root.transform.SetParent(parent, false);
            var points = new Transform[10];
            var normals = new LineRenderer[10];
            Material lineMaterial = AssetDatabase.GetBuiltinExtraResource<Material>(
                "Default-Line.mat");
            for (int hand = 0; hand < 2; hand++)
            for (int finger = 0; finger < 5; finger++)
            {
                int index = hand * 5 + finger;
                GameObject point = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                point.name = ((FingerContactHand)hand) + "_" +
                             ((FingerContactFinger)finger) + "_Contact";
                point.transform.SetParent(root.transform, false);
                point.transform.localScale = Vector3.one * 0.004f;
                UnityEngine.Object.DestroyImmediate(point.GetComponent<Collider>());
                points[index] = point.transform;

                var normalObject = new GameObject(point.name + "_Normal");
                normalObject.transform.SetParent(root.transform, false);
                var line = normalObject.AddComponent<LineRenderer>();
                line.positionCount = 2;
                line.startWidth = line.endWidth = 0.0015f;
                line.sharedMaterial = lineMaterial;
                normals[index] = line;
            }
            driver.contactPointMarkers = points;
            driver.contactNormalLines = normals;

            var textObject = new GameObject("ContactGraspStatus");
            textObject.transform.SetParent(parent, false);
            textObject.transform.position = new Vector3(-0.3f, 0.35f, 0.1f);
            var text = textObject.AddComponent<TextMesh>();
            text.characterSize = 0.012f;
            text.fontSize = 42;
            text.anchor = TextAnchor.UpperLeft;
            text.text = "R18 ContactGrasp starting";
            driver.statusText = text;
        }

        static void AddEnvironment(Transform parent)
        {
            var cameraObject = new GameObject("ExperimentCamera");
            cameraObject.transform.SetParent(parent, false);
            cameraObject.transform.position = new Vector3(0f, 0.24f, -0.62f);
            cameraObject.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            cameraObject.AddComponent<Camera>();

            var lightObject = new GameObject("ExperimentLight");
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.rotation = Quaternion.Euler(45f, -35f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
        }

        static void AddContractMarkers(Transform parent)
        {
            foreach (string name in new[]
            {
                "CONTRACT_ProductionHostIsAuthority",
                "CONTRACT_SourceType_REPLAY_NotDevice",
                "CONTRACT_NoRigidbodyJointOrPhysicsOwnership",
                "CONTRACT_BimanualGraspCoordinatorIsSoleOwner",
            })
            {
                var marker = new GameObject(name);
                marker.transform.SetParent(parent, false);
            }
        }

        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Experiments"))
                AssetDatabase.CreateFolder("Assets/VirtualHand", "Experiments");
            if (!AssetDatabase.IsValidFolder(Directory))
                AssetDatabase.CreateFolder("Assets/VirtualHand/Experiments", "ContactGrasp");
            if (!AssetDatabase.IsValidFolder(Directory + "/Editor"))
                AssetDatabase.CreateFolder(Directory, "Editor");
        }
    }
}
