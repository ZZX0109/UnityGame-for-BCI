using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>Builds the isolated R15 grasp-geometry experiment from real Elena assets.</summary>
    public static class GraspGeometryLabBuilder
    {
        public const string ExperimentDirectory = "Assets/VirtualHand/Experiments/GraspGeometry";
        public const string ScenePath = ExperimentDirectory + "/GraspGeometryLab.unity";
        public const string TargetPrefabPath = ExperimentDirectory + "/GraspGeometryTarget.prefab";
        public const string DataPath = ExperimentDirectory + "/GraspGeometrySamples.ndjson";
        public const string HandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        [MenuItem("Neuralife/Virtual Hand/Build R15 Grasp Geometry Lab")]
        public static void BuildScene()
        {
            EnsureFolders();
            GameObject targetPrefab = BuildReusableTargetPrefab();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "GraspGeometryLab";

            var root = new GameObject("R15_Astra_GraspGeometryLab");
            AddEnvironment(root.transform);

            GameObject handsAsset = AssetDatabase.LoadAssetAtPath<GameObject>(HandsPrefabPath);
            if (handsAsset == null)
                throw new InvalidOperationException("Missing real Elena hands prefab: " + HandsPrefabPath);
            ElenaSkinContactSampler[] samplers = InstantiateReplayHands(handsAsset, scene, root.transform);

            var targetsRoot = new GameObject("ReusableSurfaceTargets");
            targetsRoot.transform.SetParent(root.transform, false);
            var targets = new[]
            {
                CreateTarget(targetPrefab, targetsRoot.transform, 101, "sphere-left-index",
                    GraspGeometryTarget.SurfaceShape.Sphere),
                CreateTarget(targetPrefab, targetsRoot.transform, 102, "box-left-thumb",
                    GraspGeometryTarget.SurfaceShape.Box),
                CreateTarget(targetPrefab, targetsRoot.transform, 103, "cylinder-right-index",
                    GraspGeometryTarget.SurfaceShape.Cylinder),
                CreateTarget(targetPrefab, targetsRoot.transform, 104, "plane-right-middle",
                    GraspGeometryTarget.SurfaceShape.Plane),
            };

            PlaceOnActualElenaSurface(targets[0], samplers[(int)FingerContactHand.Left],
                FingerContactFinger.Index, Vector3.up);
            PlaceOnActualElenaSurface(targets[1], samplers[(int)FingerContactHand.Left],
                FingerContactFinger.Thumb, Vector3.right);
            PlaceOnActualElenaSurface(targets[2], samplers[(int)FingerContactHand.Right],
                FingerContactFinger.Index, Vector3.forward);
            PlaceOnActualElenaSurface(targets[3], samplers[(int)FingerContactHand.Right],
                FingerContactFinger.Middle, Vector3.up);

            var exporterObject = new GameObject("GeometryDataExport");
            exporterObject.transform.SetParent(root.transform, false);
            var exporter = exporterObject.AddComponent<GraspGeometryExporter>();
            exporter.handSamplers = samplers;
            exporter.targets = targets;
            exporter.maximumSurfaceDistanceM = 0.005f;
            exporter.sourceEpoch = 1;
            exporter.timestampSeconds = 0d;
            exporter.exportRelativePath = DataPath;

            CreateContactVisualization(root.transform, exporter.CaptureRecords());
            AddReadmeMarker(root.transform);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save scene: " + ScenePath);

            string absoluteDataPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", DataPath));
            exporter.Export(absoluteDataPath);
            AssetDatabase.ImportAsset(DataPath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.SaveAssets();
            Debug.Log("[R15-ASTRA-H09-151] Built " + ScenePath + " and " + DataPath);
        }

        internal static ElenaSkinContactSampler[] InstantiateReplayHands(
            GameObject prefab, Scene scene, Transform parent)
        {
            var hands = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            if (hands == null)
                throw new InvalidOperationException("Could not instantiate the Elena hands prefab.");
            hands.name = "ElenaHands_ActualAsset";
            hands.transform.SetParent(parent, true);

            // Keep these overrides on the experiment instance. Live controller
            // and wrist components would otherwise move or hide the replay hands.
            foreach (MonoBehaviour component in hands.GetComponentsInChildren<MonoBehaviour>(true))
            {
                // Host.Awake enables the router even when the host is disabled.
                if (component is VirtualHandHost)
                    UnityEngine.Object.DestroyImmediate(component);
                else if (component is ControllerHandPair || component is HandInputRouter ||
                    component is XRHandsPoseProvider || component is FirstPersonWrist)
                {
                    component.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                }
            }

            HandRigDriver[] drivers = hands.GetComponentsInChildren<HandRigDriver>(true);
            if (drivers.Length != 2)
                throw new InvalidOperationException("Expected two HandRigDriver instances in FirstPersonHands.");
            var samplers = new ElenaSkinContactSampler[2];
            foreach (HandRigDriver driver in drivers)
            {
                FingerContactHand side = driver.IsMirrored ? FingerContactHand.Left : FingerContactHand.Right;
                if (samplers[(int)side] != null)
                    throw new InvalidOperationException("Duplicate Elena hand side: " + side);
                var sampler = driver.GetComponent<ElenaSkinContactSampler>();
                if (sampler == null)
                    sampler = driver.gameObject.AddComponent<ElenaSkinContactSampler>();
                sampler.hand = side;
                sampler.handDriver = driver;
                if (!sampler.TryResolve(out string error))
                    throw new InvalidOperationException("Could not resolve " + side + " Elena skin: " + error);
                samplers[(int)side] = sampler;
            }
            return samplers;
        }

        static GameObject BuildReusableTargetPrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(TargetPrefabPath);
            if (existing != null)
            {
                if (!existing.TryGetComponent<GraspGeometryTarget>(out _))
                    throw new InvalidOperationException("Existing H09 prefab is missing its geometry target.");
                return existing;
            }
            var root = new GameObject("GraspGeometryTarget");
            try
            {
                var target = root.AddComponent<GraspGeometryTarget>();
                target.objectId = 1;
                target.targetId = "configure-in-scene";
                target.shape = GraspGeometryTarget.SurfaceShape.Sphere;
                return PrefabUtility.SaveAsPrefabAsset(root, TargetPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        static GraspGeometryTarget CreateTarget(GameObject prefab, Transform parent, int objectId,
                                               string targetId, GraspGeometryTarget.SurfaceShape shape)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            instance.transform.SetParent(parent, false);
            instance.name = targetId;
            instance.transform.localScale = Vector3.one;
            var target = instance.GetComponent<GraspGeometryTarget>();
            target.objectId = objectId;
            target.targetId = targetId;
            target.shape = shape;
            target.sphereRadiusM = 0.03f;
            target.boxSizeM = new Vector3(0.04f, 0.02f, 0.06f);
            target.cylinderRadiusM = 0.02f;
            target.cylinderHeightM = 0.08f;
            target.planeSizeM = new Vector2(0.10f, 0.10f);
            AddTargetVisual(instance.transform, target);
            return target;
        }

        static void AddTargetVisual(Transform parent, GraspGeometryTarget target)
        {
            PrimitiveType primitive;
            Vector3 size;
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere:
                    primitive = PrimitiveType.Sphere;
                    size = Vector3.one * (target.sphereRadiusM * 2f);
                    break;
                case GraspGeometryTarget.SurfaceShape.Box:
                    primitive = PrimitiveType.Cube;
                    size = target.boxSizeM;
                    break;
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    primitive = PrimitiveType.Cylinder;
                    size = new Vector3(target.cylinderRadiusM * 2f,
                        target.cylinderHeightM * 0.5f, target.cylinderRadiusM * 2f);
                    break;
                default:
                    primitive = PrimitiveType.Cube;
                    size = new Vector3(target.planeSizeM.x, 0.001f, target.planeSizeM.y);
                    break;
            }

            GameObject visual = GameObject.CreatePrimitive(primitive);
            visual.name = "SurfaceVisual_" + target.shape;
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = size;
            target.sceneCollider = visual.GetComponent<Collider>();
        }

        static void PlaceOnActualElenaSurface(GraspGeometryTarget target,
                                              ElenaSkinContactSampler sampler,
                                              FingerContactFinger finger,
                                              Vector3 outward)
        {
            if (!sampler.TryGetTipTransform(finger, out Transform tip, out _))
                throw new InvalidOperationException("Missing Elena tip for " + sampler.hand + "/" + finger);
            outward.Normalize();
            float offset = target.shape == GraspGeometryTarget.SurfaceShape.Sphere
                ? target.sphereRadiusM
                : target.shape == GraspGeometryTarget.SurfaceShape.Box
                    ? target.boxSizeM.x * 0.5f
                    : target.shape == GraspGeometryTarget.SurfaceShape.Cylinder
                        ? target.cylinderRadiusM
                        : 0f;
            target.transform.position = tip.position - outward * offset;
            target.transform.rotation = Quaternion.identity;

            // Align the analytic surface to the closest actual skinned Elena
            // vertex. Two deterministic correction passes avoid treating the
            // bone endpoint itself as the skin contact point.
            for (int pass = 0; pass < 2; pass++)
            {
                if (!sampler.TrySampleClosestSurface(finger, target, out var sample))
                    throw new InvalidOperationException("Could not sample Elena skin: " + sample.InvalidReason);
                target.transform.position += sample.HandSurfaceWorldM - sample.Surface.SurfaceWorldM;
            }
        }

        static void CreateContactVisualization(Transform parent,
                                               IReadOnlyList<GraspGeometryExporter.Record> records)
        {
            var root = new GameObject("ContactPointAndNormalVisualization");
            root.transform.SetParent(parent, false);
            foreach (var record in records.Where(record => record.Validity))
            {
                GameObject point = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                point.name = record.SampleId + "_" + record.Hand + "_" + record.Finger;
                point.transform.SetParent(root.transform, true);
                point.transform.position = record.ContactPosition;
                point.transform.localScale = Vector3.one * 0.004f;
                UnityEngine.Object.DestroyImmediate(point.GetComponent<Collider>());

                GameObject normal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                normal.name = record.SampleId + "_Normal";
                normal.transform.SetParent(root.transform, true);
                const float length = 0.02f;
                normal.transform.position = record.ContactPosition + record.ContactNormal * (length * 0.5f);
                normal.transform.rotation = Quaternion.FromToRotation(Vector3.up, record.ContactNormal);
                normal.transform.localScale = new Vector3(0.001f, length * 0.5f, 0.001f);
                UnityEngine.Object.DestroyImmediate(normal.GetComponent<Collider>());
            }
        }

        static void AddEnvironment(Transform parent)
        {
            var cameraObject = new GameObject("ExperimentCamera");
            cameraObject.transform.SetParent(parent, false);
            cameraObject.transform.position = new Vector3(0f, 0.18f, -0.45f);
            cameraObject.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
            cameraObject.AddComponent<Camera>();

            var lightObject = new GameObject("ExperimentLight");
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
        }

        static void AddReadmeMarker(Transform parent)
        {
            var marker = new GameObject("README_Use_GeometryDataExport_ContextMenu");
            marker.transform.SetParent(parent, false);
        }

        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Experiments"))
                AssetDatabase.CreateFolder("Assets/VirtualHand", "Experiments");
            if (!AssetDatabase.IsValidFolder(ExperimentDirectory))
                AssetDatabase.CreateFolder("Assets/VirtualHand/Experiments", "GraspGeometry");
        }
    }
}
