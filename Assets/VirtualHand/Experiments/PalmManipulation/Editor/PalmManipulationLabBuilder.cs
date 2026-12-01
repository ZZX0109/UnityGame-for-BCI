using System;
using System.IO;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Manipulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// Builds the two isolated R17 palm-manipulation experiments from the real
    /// Elena hands and the reusable H09 analytic geometry target prefab.
    /// </summary>
    public static class PalmManipulationLabBuilder
    {
        public const string ExperimentDirectory =
            "Assets/VirtualHand/Experiments/PalmManipulation";
        public const string TranslationScenePath =
            ExperimentDirectory + "/PalmTranslationLab.unity";
        public const string RotationScenePath =
            ExperimentDirectory + "/PalmRotationLab.unity";
        public const string TranslationDataPath =
            ExperimentDirectory + "/PalmTranslationSamples.ndjson";
        public const string RotationDataPath =
            ExperimentDirectory + "/PalmRotationSamples.ndjson";
        public const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        public const string GeometryTargetPrefabPath =
            "Assets/VirtualHand/Experiments/GraspGeometry/GraspGeometryTarget.prefab";

        [MenuItem("Neuralife/Virtual Hand/Build R17 Palm Manipulation Labs")]
        public static void BuildLabs()
        {
            EnsureFolders();
            GameObject handsPrefab = LoadRequiredPrefab(HandsPrefabPath, "Elena hands");
            GameObject targetPrefab = LoadRequiredPrefab(GeometryTargetPrefabPath,
                "H09 grasp geometry target");

            BuildLab(PalmManipulationExperiment.Translation, TranslationScenePath,
                TranslationDataPath, handsPrefab, targetPrefab);
            BuildLab(PalmManipulationExperiment.Rotation, RotationScenePath,
                RotationDataPath, handsPrefab, targetPrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[R17-ASTRA-H10] Built palm translation/rotation labs and deterministic NDJSON.");
        }

        static void BuildLab(PalmManipulationExperiment experiment, string scenePath,
            string dataPath, GameObject handsPrefab, GameObject targetPrefab)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scene.name = experiment == PalmManipulationExperiment.Translation
                ? "PalmTranslationLab"
                : "PalmRotationLab";

            var root = new GameObject(experiment == PalmManipulationExperiment.Translation
                ? "R17_Astra_PalmTranslationLab"
                : "R17_Astra_PalmRotationLab");
            AddEnvironment(root.transform);

            ElenaSkinContactSampler[] samplers = InstantiateActualElenaHands(
                handsPrefab, scene, root.transform);
            GraspGeometryTarget[] targets = InstantiateTargets(experiment,
                targetPrefab, scene, root.transform, samplers);

            var recorderObject = new GameObject("PalmManipulationRecorder_REPLAY");
            recorderObject.transform.SetParent(root.transform, false);
            PalmManipulationRecorder recorder =
                recorderObject.AddComponent<PalmManipulationRecorder>();
            recorder.experiment = experiment;
            recorder.handSamplers = samplers;
            recorder.objects = targets;
            recorder.samplesPerTrajectory = 11;
            recorder.sampleIntervalS = 0.1d;
            recorder.sourceEpoch = 1;
            recorder.timestampToleranceS = 1e-6d;
            recorder.previewTrajectoryIndex = 0;
            recorder.playOnStart = true;
            recorder.exportRelativePath = dataPath;
            AddVisualization(root.transform, recorder);
            AddReadmeMarkers(root.transform, experiment, dataPath);

            // Capture once before saving so invalid hand/palm/target wiring fails the build.
            recorder.RefreshVisualization();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, scenePath))
                throw new InvalidOperationException("Could not save scene: " + scenePath);

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string absoluteDataPath = Path.GetFullPath(Path.Combine(projectRoot, dataPath));
            recorder.Export(absoluteDataPath);
            AssetDatabase.ImportAsset(dataPath, ImportAssetOptions.ForceSynchronousImport);
        }

        static ElenaSkinContactSampler[] InstantiateActualElenaHands(GameObject handsPrefab,
            Scene scene, Transform parent)
        {
            var hands = (GameObject)PrefabUtility.InstantiatePrefab(handsPrefab, scene);
            if (hands == null)
                throw new InvalidOperationException("Could not instantiate: " + HandsPrefabPath);
            hands.name = "ElenaHands_ActualAsset";
            hands.transform.SetParent(parent, true);

            HandRigDriver[] drivers = hands.GetComponentsInChildren<HandRigDriver>(true);
            if (drivers.Length != 2)
                throw new InvalidOperationException(
                    "Expected exactly two HandRigDriver instances in FirstPersonHands.");

            var samplers = new ElenaSkinContactSampler[2];
            foreach (HandRigDriver driver in drivers)
            {
                FingerContactHand hand = driver.IsMirrored
                    ? FingerContactHand.Left
                    : FingerContactHand.Right;
                int index = (int)hand;
                if (samplers[index] != null)
                    throw new InvalidOperationException("Duplicate Elena hand side: " + hand);

                ElenaSkinContactSampler sampler =
                    driver.GetComponent<ElenaSkinContactSampler>();
                if (sampler == null)
                    sampler = driver.gameObject.AddComponent<ElenaSkinContactSampler>();
                sampler.hand = hand;
                sampler.handDriver = driver;
                if (!sampler.TryResolve(out string reason) || sampler.PalmReference == null)
                    throw new InvalidOperationException(
                        "Could not resolve actual Elena " + hand + " palm: " + reason);
                samplers[index] = sampler;
            }

            if (samplers[0] == null || samplers[1] == null)
                throw new InvalidOperationException("Both actual Elena hands are required.");
            return samplers;
        }

        static GraspGeometryTarget[] InstantiateTargets(PalmManipulationExperiment experiment,
            GameObject targetPrefab, Scene scene, Transform parent,
            ElenaSkinContactSampler[] samplers)
        {
            var targetsRoot = new GameObject("ReusableH09GeometryTargets");
            targetsRoot.transform.SetParent(parent, false);

            Vector3 leftPalm = samplers[(int)FingerContactHand.Left].PalmReference.position;
            Vector3 rightPalm = samplers[(int)FingerContactHand.Right].PalmReference.position;
            Vector3 midpoint = (leftPalm + rightPalm) * 0.5f;

            if (experiment == PalmManipulationExperiment.Translation)
            {
                return new[]
                {
                    CreateTarget(targetPrefab, scene, targetsRoot.transform, 201,
                        "palm-sphere", GraspGeometryTarget.SurfaceShape.Sphere,
                        midpoint + new Vector3(-0.055f, 0.10f, 0.08f), false),
                    CreateTarget(targetPrefab, scene, targetsRoot.transform, 202,
                        "palm-cube", GraspGeometryTarget.SurfaceShape.Box,
                        midpoint + new Vector3(0f, 0.10f, 0.08f), false),
                    CreateTarget(targetPrefab, scene, targetsRoot.transform, 203,
                        "palm-cylinder", GraspGeometryTarget.SurfaceShape.Cylinder,
                        midpoint + new Vector3(0.055f, 0.10f, 0.08f), false),
                };
            }

            return new[]
            {
                CreateTarget(targetPrefab, scene, targetsRoot.transform, 201,
                    "palm-sphere", GraspGeometryTarget.SurfaceShape.Sphere,
                    midpoint + new Vector3(-0.035f, 0.10f, 0.08f), false),
                CreateTarget(targetPrefab, scene, targetsRoot.transform, 203,
                    "palm-cylinder-marked", GraspGeometryTarget.SurfaceShape.Cylinder,
                    midpoint + new Vector3(0.035f, 0.10f, 0.08f), true),
            };
        }

        static GraspGeometryTarget CreateTarget(GameObject prefab, Scene scene,
            Transform parent, int objectId, string targetId,
            GraspGeometryTarget.SurfaceShape shape, Vector3 worldPosition,
            bool addOrientationMarker)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            if (instance == null)
                throw new InvalidOperationException(
                    "Could not instantiate H09 target prefab: " + GeometryTargetPrefabPath);
            instance.name = targetId;
            instance.transform.SetParent(parent, true);
            instance.transform.SetPositionAndRotation(worldPosition, Quaternion.identity);
            instance.transform.localScale = Vector3.one;

            GraspGeometryTarget target = instance.GetComponent<GraspGeometryTarget>();
            if (target == null)
                throw new InvalidOperationException("H09 target prefab is missing GraspGeometryTarget.");
            target.objectId = objectId;
            target.targetId = targetId;
            target.shape = shape;
            target.sphereRadiusM = 0.025f;
            target.boxSizeM = new Vector3(0.045f, 0.03f, 0.055f);
            target.cylinderRadiusM = 0.02f;
            target.cylinderHeightM = 0.07f;
            AddTargetVisual(target, addOrientationMarker);

            if (!target.TryValidate(out string reason))
                throw new InvalidOperationException(targetId + " invalid: " + reason);
            return target;
        }

        static void AddTargetVisual(GraspGeometryTarget target, bool addOrientationMarker)
        {
            PrimitiveType primitive;
            Vector3 localScale;
            switch (target.shape)
            {
                case GraspGeometryTarget.SurfaceShape.Sphere:
                    primitive = PrimitiveType.Sphere;
                    localScale = Vector3.one * (target.sphereRadiusM * 2f);
                    break;
                case GraspGeometryTarget.SurfaceShape.Box:
                    primitive = PrimitiveType.Cube;
                    localScale = target.boxSizeM;
                    break;
                case GraspGeometryTarget.SurfaceShape.Cylinder:
                    primitive = PrimitiveType.Cylinder;
                    localScale = new Vector3(target.cylinderRadiusM * 2f,
                        target.cylinderHeightM * 0.5f, target.cylinderRadiusM * 2f);
                    break;
                default:
                    throw new InvalidOperationException(
                        "Palm manipulation supports sphere, cube and cylinder only.");
            }

            GameObject visual = GameObject.CreatePrimitive(primitive);
            visual.name = "SurfaceVisual_" + target.shape;
            visual.transform.SetParent(target.transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = localScale;
            target.sceneCollider = visual.GetComponent<Collider>();

            Renderer renderer = visual.GetComponent<Renderer>();
            if (renderer != null)
                renderer.sharedMaterial = BuiltinMaterial();

            if (!addOrientationMarker)
                return;

            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = "OrientationMarker";
            marker.transform.SetParent(target.transform, false);
            marker.transform.localPosition = new Vector3(target.cylinderRadiusM + 0.0015f,
                target.cylinderHeightM * 0.22f, 0f);
            marker.transform.localRotation = Quaternion.identity;
            marker.transform.localScale = new Vector3(0.004f, 0.018f, 0.007f);
            UnityEngine.Object.DestroyImmediate(marker.GetComponent<Collider>());
            Renderer markerRenderer = marker.GetComponent<Renderer>();
            if (markerRenderer != null)
                markerRenderer.sharedMaterial = BuiltinMaterial();
        }

        static void AddVisualization(Transform parent, PalmManipulationRecorder recorder)
        {
            var root = new GameObject("PalmFrameAndTrajectoryVisualization");
            root.transform.SetParent(parent, false);

            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "PalmReferenceMarker";
            marker.transform.SetParent(root.transform, false);
            marker.transform.localScale = Vector3.one * 0.009f;
            UnityEngine.Object.DestroyImmediate(marker.GetComponent<Collider>());
            recorder.palmReferenceMarker = marker.transform;

            recorder.worldTrajectoryLine = CreateLine(root.transform,
                "WorldObjectTrajectory", new Color(1f, 0.75f, 0.1f, 1f), 0.0025f);
            recorder.palmRelativeTrajectoryLine = CreateLine(root.transform,
                "PalmRelativeTrajectory", new Color(0.2f, 1f, 0.8f, 1f), 0.0025f);
            recorder.currentRelativeDisplacementLine = CreateLine(root.transform,
                "CurrentRelativeDisplacement", Color.white, 0.003f);
            recorder.palmAxisX = CreateLine(root.transform, "PalmAxisX", Color.red, 0.002f);
            recorder.palmAxisY = CreateLine(root.transform, "PalmAxisY", Color.green, 0.002f);
            recorder.palmAxisZ = CreateLine(root.transform, "PalmAxisZ", Color.blue, 0.002f);
        }

        static LineRenderer CreateLine(Transform parent, string name, Color color, float width)
        {
            var lineObject = new GameObject(name);
            lineObject.transform.SetParent(parent, false);
            LineRenderer line = lineObject.AddComponent<LineRenderer>();
            line.sharedMaterial = BuiltinLineMaterial();
            line.useWorldSpace = true;
            line.loop = false;
            line.widthMultiplier = width;
            line.startColor = color;
            line.endColor = color;
            line.numCapVertices = 4;
            line.numCornerVertices = 2;
            line.positionCount = 0;
            return line;
        }

        static void AddEnvironment(Transform parent)
        {
            var cameraObject = new GameObject("ExperimentCamera");
            cameraObject.transform.SetParent(parent, false);
            cameraObject.transform.position = new Vector3(0f, 0.24f, -0.52f);
            cameraObject.transform.rotation = Quaternion.Euler(16f, 0f, 0f);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.07f, 0.08f, 0.11f, 1f);

            var lightObject = new GameObject("ExperimentLight");
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
        }

        static void AddReadmeMarkers(Transform parent,
            PalmManipulationExperiment experiment, string dataPath)
        {
            var marker = new GameObject("README_ContextMenu_Export_Deterministic_NDJSON");
            marker.transform.SetParent(parent, false);
            var source = new GameObject("SOURCE_REPLAY_Not_Device_Measurement");
            source.transform.SetParent(marker.transform, false);
            var units = new GameObject("UNITS_Metres_Quaternion_XYZW");
            units.transform.SetParent(marker.transform, false);
            var output = new GameObject("OUTPUT_" + Path.GetFileName(dataPath));
            output.transform.SetParent(marker.transform, false);
            var scope = new GameObject(experiment == PalmManipulationExperiment.Translation
                ? "SCOPE_PalmRelativeTranslation_NoPhysics"
                : "SCOPE_PalmRelativeRotation_NoPhysics");
            scope.transform.SetParent(marker.transform, false);
        }

        static GameObject LoadRequiredPrefab(string path, string description)
        {
            GameObject value = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (value == null)
                throw new InvalidOperationException("Missing " + description + ": " + path);
            return value;
        }

        static Material BuiltinLineMaterial()
        {
            Material value = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Line.mat");
            return value != null ? value : BuiltinMaterial();
        }

        static Material BuiltinMaterial()
        {
            Material value = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
            if (value == null)
                throw new InvalidOperationException("Unity built-in material is unavailable.");
            return value;
        }

        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Experiments"))
                AssetDatabase.CreateFolder("Assets/VirtualHand", "Experiments");
            if (!AssetDatabase.IsValidFolder(ExperimentDirectory))
                AssetDatabase.CreateFolder("Assets/VirtualHand/Experiments", "PalmManipulation");
        }
    }
}
