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
        /// <summary>
        /// Editor-only authored content shared by the diagnostic and physical
        /// labs. Runtime authority remains inside the instantiated Host.
        /// </summary>
        public sealed class SceneContents
        {
            public GameObject Root;
            public GameObject Hands;
            public VirtualHandHost Host;
            public HandInputRouter Router;
            public XRHandsPoseProvider Provider;
            public ElenaSkinContactSampler[] Samplers;
            public GraspGeometryTarget[] Targets;
            public ContactGraspLabDriver Driver;
            public PalmAcceptedObservationRecorder PalmRecorder;
        }

        public const string Directory = "Assets/VirtualHand/Experiments/ContactGrasp";
        public const string ScenePath = Directory + "/ContactGraspLab.unity";
        public const string TracePath = Directory + "/ContactGraspTrace.ndjson";
        public const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        public const string TargetPrefabPath =
            "Assets/VirtualHand/Experiments/GraspGeometry/GraspGeometryTarget.prefab";
        static readonly GraspGeometryTargetAuthoring.Dimensions TargetDimensions =
            new GraspGeometryTargetAuthoring.Dimensions(
                0.04f, new Vector3(0.07f, 0.05f, 0.07f),
                0.035f, 0.09f, new Vector2(0.10f, 0.10f));

        [MenuItem("Neuralife/Virtual Hand/Build R18 Contact Grasp Lab")]
        public static void BuildScene()
        {
            EnsureFolders();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scene.name = "ContactGraspLab";
            CreateSceneContents(scene, "R18_Astra_ContactGraspLab", TracePath,
                Directory + "/PalmAcceptedRuntimeObservations.ndjson",
                previewOnlyMarkers: true);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[R18] Built " + ScenePath);
        }

        /// <summary>
        /// Builds the single Host/Router/Elena/geometry pipeline without
        /// saving a scene. R19 adds only physics execution and its environment
        /// to this returned graph instead of copying the contact pipeline.
        /// </summary>
        public static SceneContents CreateSceneContents(
            Scene scene, string rootName, string tracePath, string palmTracePath,
            bool previewOnlyMarkers)
        {
            GameObject handsAsset = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            GameObject targetAsset =
                GraspGeometryTargetAuthoring.LoadRequiredTargetPrefab(TargetPrefabPath);
            if (handsAsset == null)
                throw new InvalidOperationException("Missing FirstPersonHands prefab: " + HandsPrefabPath);

            var root = new GameObject(rootName);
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
            driver.exportRelativePath = tracePath;
            var palmRecorder = driverObject.AddComponent<PalmAcceptedObservationRecorder>();
            palmRecorder.handSamplers = samplers;
            palmRecorder.objects = targets;
            palmRecorder.timestampToleranceS = 0d;
            palmRecorder.exportRelativePath = palmTracePath;
            driver.palmRuntimeRecorder = palmRecorder;

            CreateVisuals(root.transform, driver);
            if (previewOnlyMarkers)
                AddContractMarkers(root.transform);
            CreateRegionOverlay(root.transform, driver);

            return new SceneContents
            {
                Root = root,
                Hands = hands,
                Host = host,
                Router = router,
                Provider = provider,
                Samplers = samplers,
                Targets = targets,
                Driver = driver,
                PalmRecorder = palmRecorder,
            };
        }

        public static void BuildSceneFromCommandLine() => BuildScene();

        static GraspGeometryTarget CreateTarget(GameObject prefab, Transform parent,
                                                int objectId, string targetId,
                                                GraspGeometryTarget.SurfaceShape shape,
                                                Color color)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
                throw new InvalidOperationException("Unity Standard shader is unavailable.");
            var material = new Material(shader)
            {
                name = targetId + "_LabMaterial",
                color = color,
            };
            GraspGeometryTarget target = GraspGeometryTargetAuthoring.InstantiateTarget(
                prefab, parent, objectId, targetId, shape, TargetDimensions,
                material, "Visual_");
            target.transform.SetPositionAndRotation(
                new Vector3(0f, -3f - objectId * 0.001f, 0f), Quaternion.identity);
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

        /// <summary>
        /// H08-103 r3 (review): the committed scene must carry a VISIBLE
        /// region overlay — 16 event markers (2 hands x 8 region slots, the
        /// driver's hand*8+region convention) bound to the driver's
        /// regionEventMarkers array. Markers start dark; a confirmed region
        /// event lights its slot at runtime.
        /// </summary>
        static void CreateRegionOverlay(Transform parent,
                                        ContactGraspLabDriver driver)
        {
            var overlayRoot = new GameObject("RegionEventMarkers");
            overlayRoot.transform.SetParent(parent, false);
            var markers = new Transform[16];
            for (int hand = 0; hand < 2; hand++)
            for (int region = 0; region < 8; region++)
            {
                int index = hand * 8 + region;
                GameObject marker = GameObject.CreatePrimitive(
                    PrimitiveType.Sphere);
                marker.name = "RegionMarker_" +
                              ((FingerContactHand)hand) + "_" + region;
                marker.transform.SetParent(overlayRoot.transform, false);
                marker.transform.localScale = Vector3.one * 0.006f;
                UnityEngine.Object.DestroyImmediate(marker.GetComponent<Collider>());
                marker.SetActive(false); // lit ONLY on a confirmed event
                markers[index] = marker.transform;
            }
            driver.regionEventMarkers = markers;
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
