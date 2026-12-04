#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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
            Scene existingLabScene = default;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene loadedScene = SceneManager.GetSceneAt(index);
                if (string.Equals(loadedScene.path, ScenePath, StringComparison.OrdinalIgnoreCase))
                {
                    existingLabScene = loadedScene;
                    break;
                }
            }

            bool replaceActiveLabScene = existingLabScene.IsValid() &&
                                         existingLabScene == currentScene;
            if (existingLabScene.IsValid() && !replaceActiveLabScene)
            {
                if (existingLabScene.isDirty &&
                    !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    return;
                if (!EditorSceneManager.CloseScene(existingLabScene, true))
                    throw new InvalidOperationException("Could not close the already loaded UpperLimbLab scene.");
            }

            NewSceneMode mode = replaceActiveLabScene || string.IsNullOrEmpty(currentScene.path)
                ? NewSceneMode.Single : NewSceneMode.Additive;
            bool isGeneratedScratchScene = string.IsNullOrEmpty(currentScene.path) &&
                currentScene.GetRootGameObjects().Any(root => root.name == "NeuralifeUpperLimbLab" &&
                    root.GetComponentInChildren<UpperLimbLabPanel>(true));
            if (mode == NewSceneMode.Single && currentScene.isDirty && !isGeneratedScratchScene &&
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

            poseController.ApplyPose(FullBodyPoseController.PoseNaturalSeated);
            Transform trunkUpper = FindUniqueBone(avatar.transform, "spine_03");
            if (!trunkUpper)
                throw new InvalidOperationException("The bound avatar is missing the spine_03 trunk collision landmark.");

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
            armController.trunkCollisionLower = poseController.bodySpace;
            armController.trunkCollisionUpper = trunkUpper;
            GameObject leftTouchGoal = CreateMarker("LeftSpatialTouchGoal", new Color(0.20f, 0.92f, 0.55f), 0.075f);
            leftTouchGoal.transform.SetParent(sceneRoot.transform, true);
            GameObject rightTouchGoal = CreateMarker("RightSpatialTouchGoal", new Color(0.82f, 0.38f, 0.96f), 0.075f);
            rightTouchGoal.transform.SetParent(sceneRoot.transform, true);
            armController.leftSpatialTarget = leftTouchGoal.transform;
            armController.rightSpatialTarget = rightTouchGoal.transform;
            armController.romProfile = UpperLimbRomProfile.LabDefault;
            armController.ikOptions = UpperLimbIkOptions.Default;
            armController.maximumJointSpeedDegPerSecond = 180f;
            armController.sourceId = "Neuralife.UpperLimbCore.Lab";
            armController.inputProvenance = UpperLimbInputProvenance.Simulated;
            armController.applyNaturalSeatedPoseOnStart = true;
            armController.RefreshSpatialTargets();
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
            panel.traceRecorder = recorder;
            panel.diagnostics = diagnostics;
            panel.cameraController = cameraControl;
            panel.physicalGraspPort = physicalGraspPort;

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save the UpperLimbLab scene.");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            WriteRigMap(avatar, poseController, armController);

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

        static void WriteRigMap(
            GameObject avatar, FullBodyPoseController poseController,
            BilateralUpperLimbController armController)
        {
            var artifact = new RigMapArtifact
            {
                schemaVersion = "neuralife.upper-limb-rig-map/1.0.0",
                generatedAtUtc = DateTime.UtcNow.ToString("o"),
                prefabAssetPath = PrefabPath,
                bodyFrame = "pelvis/bodySpace translation+rotation only; +Y up, +X wearer-right, +Z forward; positions metres; imported scale ignored",
                skeletonWriter = "FullBodyPoseController",
                bodySpaceWorldPositionM = poseController.bodySpace.position,
                bodySpaceWorldRotation = poseController.bodySpace.rotation,
                bodySpaceLossyScale = poseController.bodySpace.lossyScale,
                trunkCollisionProxy = new RigCollisionProxyMap
                {
                    model = UpperLimbCollisionEvaluator.ModelId,
                    lowerLandmarkPath = TransformPath(avatar.transform, armController.trunkCollisionLower),
                    upperLandmarkPath = TransformPath(avatar.transform, armController.trunkCollisionUpper),
                    upperArmRadiusM = armController.upperArmCollisionRadiusM,
                    forearmRadiusM = armController.forearmCollisionRadiusM,
                    trunkRadiusM = armController.trunkCollisionRadiusM,
                    usePhysicsAuthority = false
                },
                upperLimbDofMap = new[]
                {
                    "upper-arm: shoulder flexion/abduction/axial rotation",
                    "elbow/forearm: elbow flexion and forearm pronation/supination",
                    "wrist: wrist flexion/extension and radial/ulnar deviation",
                    "hand root: follows wrist; 20 normalized finger controls route through VirtualHandHost/HandInputRouter"
                }
            };

            Transform[] allBones = avatar.GetComponentsInChildren<Transform>(true);
            foreach (Transform bone in allBones)
            {
                string name = bone.name.ToLowerInvariant();
                if (name.Contains("clav"))
                    artifact.clavicleBonePaths.Add(TransformPath(avatar.transform, bone));
                if (name.Contains("scap"))
                    artifact.scapulaBonePaths.Add(TransformPath(avatar.transform, bone));
            }
            artifact.hasIndependentClavicleOrScapulaBones =
                artifact.clavicleBonePaths.Count > 0 || artifact.scapulaBonePaths.Count > 0;

            AddArmMap(artifact, avatar, poseController, SeatedHandSide.Left);
            AddArmMap(artifact, avatar, poseController, SeatedHandSide.Right);

            string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "upper-limb-rig-map.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(artifact, true));
        }

        static void AddArmMap(RigMapArtifact artifact, GameObject avatar,
                              FullBodyPoseController poseController, SeatedHandSide side)
        {
            bool left = side == SeatedHandSide.Left;
            Transform upper = left ? poseController.leftUpperArm : poseController.rightUpperArm;
            Transform elbow = left ? poseController.leftElbow : poseController.rightElbow;
            Transform wrist = left ? poseController.leftWrist : poseController.rightWrist;
            Transform space = poseController.bodySpace ? poseController.bodySpace : poseController.transform;
            var entry = new RigArmMap
            {
                side = side.ToString(),
                geometryCaptured = poseController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry),
                clavicleBonePath = upper.parent && upper.parent.name.ToLowerInvariant().Contains("clav")
                    ? TransformPath(avatar.transform, upper.parent) : string.Empty,
                shoulderPositionBodyM = UpperLimbCoordinateFrames.WorldToBodyPosition(space, upper.position),
                upperArmLengthM = Vector3.Distance(upper.position, elbow.position),
                forearmLengthM = Vector3.Distance(elbow.position, wrist.position),
                clavicleOrScapulaArticulation = false,
                bones = new List<RigBoneMap>()
            };
            if (entry.geometryCaptured)
            {
                entry.shoulderFlexionAxisBody = geometry.shoulderFlexionAxisBody;
                entry.upperArmSegmentVectorLocalM = geometry.upperArmSegmentVectorLocalM;
                entry.forearmSegmentVectorLocalM = geometry.forearmSegmentVectorLocalM;
                entry.shoulderAbductionAxisBody = geometry.shoulderAbductionAxisBody;
                entry.shoulderRotationAxisBody = geometry.shoulderRotationAxisBody;
                entry.elbowFlexionAxisBody = geometry.elbowFlexionAxisBody;
                entry.forearmLongAxisLocal = geometry.forearmLongAxisLocal;
                entry.wristFlexionAxisLocal = geometry.wristFlexionAxisLocal;
                entry.wristDeviationAxisLocal = geometry.wristDeviationAxisLocal;
            }

            entry.bones.Add(CaptureBone("upper_arm", "shoulder flexion/abduction/rotation", avatar.transform, upper, elbow, avatar));
            entry.bones.Add(CaptureBone("elbow_forearm", "elbow flexion; forearm pronation/supination", avatar.transform, elbow, wrist, avatar));
            entry.bones.Add(CaptureBone("wrist", "wrist flexion/extension; radial/ulnar deviation", avatar.transform, wrist, null, avatar));
            HandRigDriver driver = wrist.GetComponentInChildren<HandRigDriver>(true);
            if (driver)
                entry.bones.Add(CaptureBone("hand_root", "20 normalized finger channels via authorized Host/Router", avatar.transform, driver.transform, null, avatar));

            entry.handControlChannels = new List<HandControlMap>();
            for (int index = 0; index < Neuralife.VirtualHand.Diagnostics.HandJointLab.ControlLabels.Length; index++)
                entry.handControlChannels.Add(new HandControlMap
                {
                    index = index,
                    label = Neuralife.VirtualHand.Diagnostics.HandJointLab.ControlLabels[index],
                    valueRange = "0..1 normalized",
                    neutralValue = index == 3 || index == 7 || index == 11 || index == 15 || index == 19 ? 0.5f : 0f
                });
            artifact.arms.Add(entry);
        }

        static RigBoneMap CaptureBone(string role, string channels, Transform rigRoot,
                                      Transform bone, Transform segmentEnd, GameObject avatar)
        {
            Vector3 direction = segmentEnd ? segmentEnd.position - bone.position : Vector3.zero;
            var map = new RigBoneMap
            {
                role = role,
                channels = channels,
                name = bone.name,
                pathFromAvatarRoot = TransformPath(rigRoot, bone),
                parentPathFromAvatarRoot = bone.parent ? TransformPath(rigRoot, bone.parent) : string.Empty,
                localRestPosition = bone.localPosition,
                localRestRotation = bone.localRotation,
                localScale = bone.localScale,
                localAxisRight = bone.localRotation * Vector3.right,
                localAxisUp = bone.localRotation * Vector3.up,
                localAxisForward = bone.localRotation * Vector3.forward,
                worldPositionM = bone.position,
                worldRotation = bone.rotation,
                segmentLengthToChildM = direction.magnitude,
                segmentDirectionWorld = direction.sqrMagnitude > 0.000001f ? direction.normalized : Vector3.zero,
                bindPoseMappings = new List<RigBindPoseMap>()
            };
            foreach (SkinnedMeshRenderer renderer in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!renderer.sharedMesh || renderer.bones == null) continue;
                Matrix4x4[] bindposes = renderer.sharedMesh.bindposes;
                for (int index = 0; index < renderer.bones.Length && index < bindposes.Length; index++)
                {
                    if (renderer.bones[index] != bone) continue;
                    map.bindPoseMappings.Add(new RigBindPoseMap
                    {
                        meshName = renderer.sharedMesh.name,
                        rendererPath = TransformPath(avatar.transform, renderer.transform),
                        boneIndex = index,
                        matrixRowMajor = FlattenMatrix(bindposes[index])
                    });
                }
            }
            return map;
        }

        static string TransformPath(Transform root, Transform target)
        {
            var names = new List<string>();
            for (Transform current = target; current && current != root; current = current.parent)
                names.Add(current.name);
            names.Reverse();
            return string.Join("/", names);
        }

        static Transform FindUniqueBone(Transform root, string boneName)
        {
            Transform[] matches = root.GetComponentsInChildren<Transform>(true)
                .Where(candidate => candidate.name == boneName).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException("Expected exactly one " + boneName +
                    " trunk landmark under " + root.name + "; found " + matches.Length + ".");
            return matches[0];
        }

        static float[] FlattenMatrix(Matrix4x4 matrix)
        {
            var values = new float[16];
            int index = 0;
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    values[index++] = matrix[row, column];
            return values;
        }

        [Serializable]
        sealed class RigMapArtifact
        {
            public string schemaVersion;
            public string generatedAtUtc;
            public string prefabAssetPath;
            public string bodyFrame;
            public string skeletonWriter;
            public Vector3 bodySpaceWorldPositionM;
            public Quaternion bodySpaceWorldRotation;
            public Vector3 bodySpaceLossyScale;
            public RigCollisionProxyMap trunkCollisionProxy;
            public string[] upperLimbDofMap;
            public bool hasIndependentClavicleOrScapulaBones;
            public List<string> clavicleBonePaths = new List<string>();
            public List<string> scapulaBonePaths = new List<string>();
            public List<RigArmMap> arms = new List<RigArmMap>();
        }

        [Serializable]
        sealed class RigCollisionProxyMap
        {
            public string model;
            public string lowerLandmarkPath;
            public string upperLandmarkPath;
            public float upperArmRadiusM;
            public float forearmRadiusM;
            public float trunkRadiusM;
            public bool usePhysicsAuthority;
        }

        [Serializable]
        sealed class RigArmMap
        {
            public string side;
            public bool geometryCaptured;
            public Vector3 shoulderPositionBodyM;
            public float upperArmLengthM;
            public float forearmLengthM;
            public Vector3 upperArmSegmentVectorLocalM;
            public Vector3 forearmSegmentVectorLocalM;
            public bool clavicleOrScapulaArticulation;
            public string clavicleBonePath;
            public Vector3 shoulderFlexionAxisBody;
            public Vector3 shoulderAbductionAxisBody;
            public Vector3 shoulderRotationAxisBody;
            public Vector3 elbowFlexionAxisBody;
            public Vector3 forearmLongAxisLocal;
            public Vector3 wristFlexionAxisLocal;
            public Vector3 wristDeviationAxisLocal;
            public List<RigBoneMap> bones;
            public List<HandControlMap> handControlChannels;
        }

        [Serializable]
        sealed class RigBoneMap
        {
            public string role;
            public string channels;
            public string name;
            public string pathFromAvatarRoot;
            public string parentPathFromAvatarRoot;
            public Vector3 localRestPosition;
            public Quaternion localRestRotation;
            public Vector3 localScale;
            public Vector3 localAxisRight;
            public Vector3 localAxisUp;
            public Vector3 localAxisForward;
            public Vector3 worldPositionM;
            public Quaternion worldRotation;
            public float segmentLengthToChildM;
            public Vector3 segmentDirectionWorld;
            public List<RigBindPoseMap> bindPoseMappings;
        }

        [Serializable]
        sealed class RigBindPoseMap
        {
            public string meshName;
            public string rendererPath;
            public int boneIndex;
            public float[] matrixRowMajor;
        }

        [Serializable]
        sealed class HandControlMap
        {
            public int index;
            public string label;
            public string valueRange;
            public float neutralValue;
        }

        [MenuItem("VirtualHand/Upper Limb/Build Windows Lab Player")]
        public static void BuildWindowsPlayer()
        {
            Build();
            BuildWindowsPlayerFromSavedSceneInternal();
        }

        [MenuItem("VirtualHand/Upper Limb/Build Windows Lab Player From Saved Scene")]
        public static void BuildWindowsPlayerFromSavedScene()
        {
            string scenePath = Path.GetFullPath(ScenePath);
            if (!File.Exists(scenePath))
                throw new FileNotFoundException(
                    "Saved UpperLimbLab scene was not found: " + ScenePath, scenePath);

            BuildWindowsPlayerFromSavedSceneInternal();
        }

        static void BuildWindowsPlayerFromSavedSceneInternal()
        {
            string configuredOutputDirectory =
                Environment.GetEnvironmentVariable("NEURALIFE_UPPER_LIMB_BUILD_DIR");
            string outputDirectory = Path.GetFullPath(
                string.IsNullOrWhiteSpace(configuredOutputDirectory)
                    ? Path.Combine(Application.dataPath, "..", "..", "UpperLimbLabBuild-r1")
                    : configuredOutputDirectory);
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
