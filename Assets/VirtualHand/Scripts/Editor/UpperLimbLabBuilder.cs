#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>Creates the self-contained desktop lab from the existing full-body and Elena hand assets.</summary>
    public static class UpperLimbLabBuilder
    {
        const string PrefabPath = "Assets/VirtualHand/Prefabs/FirstPersonFullBody.prefab";
        const string ReplayPath = "Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbReplayDemo.jsonl.txt";
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string MaterialFolder = "Assets/VirtualHand/Experiments/UpperLimbCore/Materials";

        [MenuItem("VirtualHand/Upper Limb/Build Upper Limb Lab")]
        public static void Build()
        {
            EnsureFolder(MaterialFolder);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            TextAsset replay = AssetDatabase.LoadAssetAtPath<TextAsset>(ReplayPath);
            if (!prefab)
                throw new InvalidOperationException("Full-body source prefab was not found: " + PrefabPath);
            if (!replay)
                throw new InvalidOperationException("Upper-limb replay asset was not found: " + ReplayPath);

            Scene currentScene = EditorSceneManager.GetActiveScene();
            NewSceneMode mode = string.IsNullOrEmpty(currentScene.path)
                ? NewSceneMode.Single : NewSceneMode.Additive;
            if (mode == NewSceneMode.Single && currentScene.isDirty &&
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, mode);
            EditorSceneManager.SetActiveScene(scene);
            GameObject sceneRoot = new GameObject("NeuralifeUpperLimbLab");
            GameObject coordinateRoot = new GameObject("LabTrackingOrigin");
            coordinateRoot.transform.SetParent(sceneRoot.transform, false);

            GameObject avatar = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            avatar.name = "FirstPersonFullBody_UpperLimbLab";
            avatar.transform.SetParent(sceneRoot.transform, false);
            avatar.transform.localPosition = Vector3.zero;
            avatar.transform.localRotation = Quaternion.identity;
            avatar.transform.localScale = Vector3.one;

            FullBodyPoseController poseController = avatar.GetComponent<FullBodyPoseController>();
            if (!poseController || !poseController.bodySpace ||
                !poseController.leftUpperArm || !poseController.rightUpperArm ||
                !poseController.leftElbow || !poseController.rightElbow ||
                !poseController.leftWrist || !poseController.rightWrist)
                throw new InvalidOperationException("The full-body prefab is missing the existing bilateral arm rig mapping.");

            HandInputRouter router = avatar.GetComponent<HandInputRouter>();
            if (!router) router = avatar.AddComponent<HandInputRouter>();
            VirtualHandHost host = avatar.GetComponent<VirtualHandHost>();
            if (!host) host = avatar.AddComponent<VirtualHandHost>();
            host.inputRouter = router;
            host.IsEnabled = true;

            BilateralUpperLimbController armController = avatar.AddComponent<BilateralUpperLimbController>();
            armController.bodyController = poseController;
            armController.handHost = host;
            armController.trackingOrigin = coordinateRoot.transform;
            armController.bodySpace = poseController.bodySpace;
            armController.romProfile = UpperLimbRomProfile.LabDefault;
            armController.ikOptions = UpperLimbIkOptions.Default;
            armController.maximumJointSpeedDegPerSecond = 180f;
            armController.sourceId = "Neuralife.UpperLimbCore.Lab";
            armController.inputProvenance = UpperLimbInputProvenance.Simulated;
            armController.applyNaturalSeatedPoseOnStart = true;
            UpperLimbPhysicalGraspPort physicalGraspPort =
                avatar.AddComponent<UpperLimbPhysicalGraspPort>();
            UpperLimbReplayPlayer replayPlayer = avatar.AddComponent<UpperLimbReplayPlayer>();
            replayPlayer.controller = armController;
            replayPlayer.framesJsonl = replay;
            replayPlayer.loop = false;
            replayPlayer.playOnStart = false;

            UpperLimbTraceRecorder recorder = avatar.AddComponent<UpperLimbTraceRecorder>();
            recorder.controller = armController;

            GameObject leftMarker = CreateMarker("LeftWristTarget", new Color(0.12f, 0.78f, 0.95f), 0.055f);
            leftMarker.transform.SetParent(sceneRoot.transform, true);
            GameObject rightMarker = CreateMarker("RightWristTarget", new Color(1f, 0.58f, 0.16f), 0.055f);
            rightMarker.transform.SetParent(sceneRoot.transform, true);
            UpperLimbLabDiagnostics diagnostics = avatar.AddComponent<UpperLimbLabDiagnostics>();
            diagnostics.bodyController = poseController;
            diagnostics.controller = armController;
            diagnostics.leftTargetMarker = leftMarker.transform;
            diagnostics.rightTargetMarker = rightMarker.transform;
            diagnostics.ShowDiagnostics = true;

            CreateFloor(sceneRoot.transform);
            CreateLighting(sceneRoot.transform, avatar.transform.position);
            Camera camera = CreateCamera(sceneRoot.transform, avatar.transform);
            UpperLimbLabCamera cameraControl = camera.gameObject.AddComponent<UpperLimbLabCamera>();
            cameraControl.controlledCamera = camera;
            cameraControl.orbitTarget = avatar.transform;
            cameraControl.firstPersonAnchor = CreateFirstPersonAnchor(avatar.transform);
            cameraControl.pitchDegrees = 10f;
            cameraControl.yawDegrees = 180f;
            cameraControl.distanceMeters = 3.4f;
            cameraControl.startInFirstPerson = false;

            UpperLimbLabEvidenceCapture evidenceCapture = sceneRoot.AddComponent<UpperLimbLabEvidenceCapture>();
            evidenceCapture.captureOnCommandLine = true;

            GameObject panelRoot = new GameObject("UpperLimbLabControlPanel");
            panelRoot.transform.SetParent(sceneRoot.transform, false);
            UpperLimbLabPanel panel = panelRoot.AddComponent<UpperLimbLabPanel>();
            panel.controller = armController;
            panel.replayPlayer = replayPlayer;
            panel.diagnostics = diagnostics;
            panel.cameraController = cameraControl;
            panel.physicalGraspPort = physicalGraspPort;

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save the UpperLimbLab scene.");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string[] handDrivers = avatar.GetComponentsInChildren<HandRigDriver>(true)
                .Select(driver => driver.name + " mirrored=" + driver.IsMirrored)
                .ToArray();
            Debug.Log("[UpperLimbLabBuilder] Built " + ScenePath +
                      " | hand drivers=" + string.Join(", ", handDrivers) +
                      " | single skeleton writer=FullBodyPoseController" +
                      " | hand controls route=VirtualHandHost/HandInputRouter" +
                      " | physical grasp=read-only port; executor intentionally unbound until sandbox gate closes" +
                      " | replay=software-simulated provenance.");
        }

        [MenuItem("VirtualHand/Upper Limb/Build Windows Lab Player")]
        public static void BuildWindowsPlayer()
        {
            Build();
            string outputDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "UpperLimbLabBuild-r1"));
            Directory.CreateDirectory(outputDirectory);
            string outputPath = Path.Combine(outputDirectory, "NeuralifeUpperLimbLab.exe");
            BuildPlayerOptions options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = outputPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException(
                    "UpperLimbLab Windows build finished with " + report.summary.result + ".");
            Debug.Log("[UpperLimbLabBuilder] Built Windows player: " + outputPath +
                      " | size=" + report.summary.totalSize + " bytes");
        }

        static GameObject CreateMarker(string name, Color color, float diameter)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = name;
            marker.transform.localScale = Vector3.one * diameter;
            Collider collider = marker.GetComponent<Collider>();
            if (collider) UnityEngine.Object.DestroyImmediate(collider);
            Renderer renderer = marker.GetComponent<Renderer>();
            renderer.sharedMaterial = GetMaterial(
                "Assets/VirtualHand/Experiments/UpperLimbCore/Materials/" + name + ".mat",
                color, new Color(color.r, color.g, color.b, 1f));
            return marker;
        }

        static void CreateFloor(Transform parent)
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "LabFloor";
            floor.transform.SetParent(parent, false);
            floor.transform.localPosition = new Vector3(0f, -0.025f, 0f);
            floor.transform.localScale = new Vector3(0.45f, 1f, 0.45f);
            floor.GetComponent<Renderer>().sharedMaterial = GetMaterial(
                "Assets/VirtualHand/Experiments/UpperLimbCore/Materials/LabFloor.mat",
                new Color(0.78f, 0.81f, 0.84f), new Color(0.78f, 0.81f, 0.84f));
        }

        static void CreateLighting(Transform parent, Vector3 avatarPosition)
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.36f, 0.39f, 0.44f);
            RenderSettings.ambientIntensity = 1f;

            GameObject lightRoot = new GameObject("LabKeyLight");
            lightRoot.transform.SetParent(parent, false);
            lightRoot.transform.rotation = Quaternion.Euler(32f, -20f, 0f);
            Light light = lightRoot.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.35f;
            light.color = new Color(0.96f, 0.97f, 1f);

            GameObject fillRoot = new GameObject("LabFrontFillLight");
            fillRoot.transform.SetParent(parent, false);
            fillRoot.transform.position = avatarPosition + new Vector3(-0.8f, 1.55f, 1.9f);
            Light fill = fillRoot.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.intensity = 3.4f;
            fill.range = 5.2f;
            fill.shadows = LightShadows.None;
            fill.color = new Color(0.86f, 0.92f, 1f);
        }

        static Camera CreateCamera(Transform parent, Transform avatar)
        {
            GameObject cameraRoot = new GameObject("UpperLimbLabCamera");
            cameraRoot.transform.SetParent(parent, false);
            Camera camera = cameraRoot.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 50f;
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 50f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.10f, 0.13f);
            cameraRoot.AddComponent<AudioListener>();
            cameraRoot.transform.position = avatar.position + new Vector3(0f, 1.2f, -3.5f);
            cameraRoot.transform.rotation = Quaternion.LookRotation(avatar.position + Vector3.up - cameraRoot.transform.position);
            return camera;
        }

        static Transform CreateFirstPersonAnchor(Transform avatar)
        {
            Transform head = FindTransform(avatar, "head", "head_01", "Head");
            if (!head) return null;
            GameObject anchor = new GameObject("UpperLimbLabFirstPersonAnchor");
            anchor.transform.SetParent(head, false);
            anchor.transform.localPosition = new Vector3(0f, -0.08f, 0.06f);
            anchor.transform.localRotation = Quaternion.identity;
            return anchor.transform;
        }

        static Transform FindTransform(Transform root, params string[] names)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (names.Any(name => string.Equals(candidate.name, name, StringComparison.OrdinalIgnoreCase)))
                    return candidate;
            return null;
        }

        static Material GetMaterial(string path, Color baseColor, Color color)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material) return material;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (!shader) throw new InvalidOperationException("A supported material shader could not be found.");
            material = new Material(shader);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", baseColor);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            string name = Path.GetFileName(folder);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
#endif
