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
        const string RigMapPath = "evidence/R51/upper-limb-rig-map.json";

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

            poseController.leftClavicle = FindDirectClavicleParent(poseController.leftUpperArm, "clavicle_l");
            poseController.rightClavicle = FindDirectClavicleParent(poseController.rightUpperArm, "clavicle_r");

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

            XRHandsPoseProvider trackedProvider = avatar.GetComponent<XRHandsPoseProvider>();
            if (!trackedProvider) trackedProvider = avatar.AddComponent<XRHandsPoseProvider>();
            trackedProvider.trackingOrigin = coordinateRoot.transform;
            router.ConfigureTrackedSource(trackedProvider);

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
            diagnostics.ShowDiagnostics = false;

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

        [MenuItem("VirtualHand/Upper Limb/Export Rig Map v3 (Bind Pose)")]
        public static void ExportRigMapOnly()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (!prefab)
                throw new InvalidOperationException("Full-body source prefab was not found: " + PrefabPath);

            Scene previewScene = EditorSceneManager.NewPreviewScene();
            GameObject avatar = null;
            try
            {
                avatar = (GameObject)PrefabUtility.InstantiatePrefab(prefab, previewScene);
                if (!avatar)
                    throw new InvalidOperationException("Could not instantiate the full-body prefab for rig-map export.");

                FullBodyPoseController poseController = avatar.GetComponent<FullBodyPoseController>();
                if (!poseController || !poseController.bodySpace ||
                    !poseController.leftUpperArm || !poseController.rightUpperArm ||
                    !poseController.leftElbow || !poseController.rightElbow ||
                    !poseController.leftWrist || !poseController.rightWrist)
                    throw new InvalidOperationException("The full-body prefab is missing the existing bilateral arm rig mapping.");

                poseController.leftClavicle = FindDirectClavicleParent(poseController.leftUpperArm, "clavicle_l");
                poseController.rightClavicle = FindDirectClavicleParent(poseController.rightUpperArm, "clavicle_r");

                poseController.ApplyPose(FullBodyPoseController.PoseNaturalSeated);
                var armController = avatar.AddComponent<BilateralUpperLimbController>();
                armController.bodyController = poseController;
                armController.bodySpace = poseController.bodySpace;
                armController.trunkCollisionLower = poseController.bodySpace;
                armController.trunkCollisionUpper = FindUniqueBone(avatar.transform, "spine_03");
                WriteRigMap(avatar, poseController, armController);
            }
            finally
            {
                if (avatar)
                    UnityEngine.Object.DestroyImmediate(avatar);
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        static void WriteRigMap(
            GameObject avatar, FullBodyPoseController poseController,
            BilateralUpperLimbController armController)
        {
            var artifact = new RigMapArtifact
            {
                schemaVersion = "neuralife.upper-limb-rig-map/3.0.0",
                generatedAtUtc = DateTime.UtcNow.ToString("o"),
                prefabAssetPath = PrefabPath,
                poseCapture = "PoseNaturalSeated for runtime geometry; local rest transforms are reconstructed from skinned-mesh bind poses",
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
                    "clavicle: protraction/retraction, elevation/depression and axial rotation; driven only when a real clavicle bone is bound",
                    "scapula: no independent scapula bone was found; no scapula articulation is claimed",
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
            bool leftClavicleSupported = poseController.TryGetUpperLimbGeometry(
                SeatedHandSide.Left, out UpperLimbArmGeometry leftGeometry) &&
                leftGeometry.supportsClavicleArticulation;
            bool rightClavicleSupported = poseController.TryGetUpperLimbGeometry(
                SeatedHandSide.Right, out UpperLimbArmGeometry rightGeometry) &&
                rightGeometry.supportsClavicleArticulation;
            artifact.clavicleArticulationStatus = leftClavicleSupported && rightClavicleSupported
                ? "bilateral real clavicle bones are actuated by FullBodyPoseController through three ROM-clamped channels; no independent scapula articulation is present"
                : "bilateral clavicle articulation is unavailable; left=" + leftClavicleSupported + ", right=" + rightClavicleSupported + "; scapula bone count=" + artifact.scapulaBonePaths.Count;

            Dictionary<Transform, Matrix4x4> bindPoseWorldMatrices =
                CaptureBindPoseWorldMatrices(avatar, out HashSet<Transform> inconsistentBindPoseBones);

            AddArmMap(artifact, avatar, poseController, bindPoseWorldMatrices,
                inconsistentBindPoseBones, SeatedHandSide.Left);
            AddArmMap(artifact, avatar, poseController, bindPoseWorldMatrices,
                inconsistentBindPoseBones, SeatedHandSide.Right);

            string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", RigMapPath));
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(artifact, true));
            Debug.Log("[UpperLimbLabBuilder] Exported BindPose-aware rig map: " + outputPath);
        }

        static void AddArmMap(RigMapArtifact artifact, GameObject avatar,
                              FullBodyPoseController poseController,
                              Dictionary<Transform, Matrix4x4> bindPoseWorldMatrices,
                              HashSet<Transform> inconsistentBindPoseBones,
                              SeatedHandSide side)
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
                supportsClavicleArticulation = false,
                bones = new List<RigBoneMap>()
            };
            if (entry.geometryCaptured)
            {
                entry.supportsClavicleArticulation = geometry.supportsClavicleArticulation;
                entry.claviclePivotPositionBodyM = geometry.claviclePivotPositionBodyM;
                entry.neutralClavicleRotationBody = geometry.neutralClavicleRotationBody;
                entry.clavicleProtractionAxisBody = geometry.clavicleProtractionAxisBody;
                entry.clavicleElevationAxisBody = geometry.clavicleElevationAxisBody;
                entry.clavicleAxialRotationAxisBody = geometry.clavicleAxialRotationAxisBody;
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

            if (upper.parent && upper.parent.name.ToLowerInvariant().Contains("clav"))
                entry.bones.Add(CaptureBone(
                    "clavicle", "protraction/retraction, elevation/depression and axial rotation; sole writer FullBodyPoseController",
                    avatar.transform, upper.parent, upper, avatar,
                    bindPoseWorldMatrices, inconsistentBindPoseBones));
            entry.bones.Add(CaptureBone("upper_arm", "shoulder flexion/abduction/rotation",
                avatar.transform, upper, elbow, avatar, bindPoseWorldMatrices, inconsistentBindPoseBones));
            entry.bones.Add(CaptureBone("elbow_forearm", "elbow flexion; forearm pronation/supination",
                avatar.transform, elbow, wrist, avatar, bindPoseWorldMatrices, inconsistentBindPoseBones));
            entry.bones.Add(CaptureBone("wrist", "wrist flexion/extension; radial/ulnar deviation",
                avatar.transform, wrist, null, avatar, bindPoseWorldMatrices, inconsistentBindPoseBones));
            HandRigDriver driver = wrist.GetComponentInChildren<HandRigDriver>(true);
            if (driver)
            {
                entry.bones.Add(CaptureBone("hand_control_root", "20 normalized finger channels via authorized Host/Router; control object is not a skin bone",
                    avatar.transform, driver.transform, null, avatar,
                    bindPoseWorldMatrices, inconsistentBindPoseBones));
                Transform[] handSkeletonBones = driver.GetComponentsInChildren<Transform>(true)
                    .Where(candidate => candidate != driver.transform && bindPoseWorldMatrices.ContainsKey(candidate))
                    .OrderBy(candidate => TransformPath(avatar.transform, candidate), StringComparer.Ordinal)
                    .ToArray();
                foreach (Transform handBone in handSkeletonBones)
                    entry.bones.Add(CaptureBone(
                        "hand_skeleton_bone",
                        "driven by the existing HandRigDriver; control identity is recorded in handControlChannels",
                        avatar.transform, handBone, null, avatar,
                        bindPoseWorldMatrices, inconsistentBindPoseBones));
            }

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
                                      Transform bone, Transform segmentEnd, GameObject avatar,
                                      Dictionary<Transform, Matrix4x4> bindPoseWorldMatrices,
                                      HashSet<Transform> inconsistentBindPoseBones)
        {
            Vector3 direction = segmentEnd ? segmentEnd.position - bone.position : Vector3.zero;
            var map = new RigBoneMap
            {
                role = role,
                channels = channels,
                name = bone.name,
                pathFromAvatarRoot = TransformPath(rigRoot, bone),
                parentPathFromAvatarRoot = bone.parent ? TransformPath(rigRoot, bone.parent) : string.Empty,
                currentLocalPosition = bone.localPosition,
                currentLocalRotation = bone.localRotation,
                currentLocalScale = bone.localScale,
                currentWorldPositionM = bone.position,
                currentWorldRotation = bone.rotation,
                segmentLengthToChildM = direction.magnitude,
                segmentDirectionWorld = direction.sqrMagnitude > 0.000001f ? direction.normalized : Vector3.zero,
                bindPoseMappingsConsistent = !inconsistentBindPoseBones.Contains(bone),
                bindPoseMappings = new List<RigBindPoseMap>()
            };
            bool hasBindPoseWorld = bindPoseWorldMatrices.TryGetValue(bone, out Matrix4x4 bindPoseWorld);
            map.bindPoseCaptured = hasBindPoseWorld;
            map.bindPoseMappingsConsistent &= hasBindPoseWorld;
            if (hasBindPoseWorld && !inconsistentBindPoseBones.Contains(bone))
            {
                map.bindPoseWorldMatrixRowMajor = FlattenMatrix(bindPoseWorld);
                map.bindPoseWorldPositionM = bindPoseWorld.MultiplyPoint3x4(Vector3.zero);
                map.bindPoseWorldRotation = bindPoseWorld.rotation;
            }
            foreach (SkinnedMeshRenderer renderer in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!renderer.sharedMesh || renderer.bones == null) continue;
                Matrix4x4[] bindposes = renderer.sharedMesh.bindposes;
                for (int index = 0; index < renderer.bones.Length && index < bindposes.Length; index++)
                {
                    if (renderer.bones[index] != bone) continue;
                    Matrix4x4 candidateWorld = renderer.transform.localToWorldMatrix * bindposes[index].inverse;
                    map.bindPoseMappingsConsistent &= hasBindPoseWorld && IsFinite(candidateWorld) &&
                        MatrixApproximatelyEqual(bindPoseWorld, candidateWorld, 0.0005f);
                    map.bindPoseMappings.Add(new RigBindPoseMap
                    {
                        meshName = renderer.sharedMesh.name,
                        rendererPath = TransformPath(avatar.transform, renderer.transform),
                        boneIndex = index,
                        matrixRowMajor = FlattenMatrix(bindposes[index])
                    });
                }
            }

            map.bindPoseMappingCount = map.bindPoseMappings.Count;
            map.isSkinnedBone = map.bindPoseMappingCount > 0;
            map.bindPoseMappingsConsistent &= map.bindPoseMappingCount > 0;
            bool hasRestWorld = TryResolveRestWorldMatrix(
                bone, rigRoot, bindPoseWorldMatrices, inconsistentBindPoseBones, out Matrix4x4 restWorld);
            Matrix4x4 parentRestWorld = Matrix4x4.identity;
            bool hasParentRestWorld = !bone.parent || TryResolveRestWorldMatrix(
                bone.parent, rigRoot, bindPoseWorldMatrices, inconsistentBindPoseBones, out parentRestWorld);
            map.localRestPoseCaptured = hasRestWorld && hasParentRestWorld;
            if (map.localRestPoseCaptured)
            {
                Matrix4x4 localRest = bone.parent
                    ? parentRestWorld.inverse * restWorld
                    : restWorld;
                map.localRestPosition = localRest.MultiplyPoint3x4(Vector3.zero);
                map.localRestRotation = localRest.rotation;
                map.localScale = localRest.lossyScale;
                map.localRestPoseSource = hasBindPoseWorld
                    ? "skin bind pose"
                    : "authored hierarchy reconstructed from nearest skin bind pose";
                map.localAxesFrame = "parent bind-pose frame";
                map.localAxisRight = localRest.rotation * Vector3.right;
                map.localAxisUp = localRest.rotation * Vector3.up;
                map.localAxisForward = localRest.rotation * Vector3.forward;
            }
            return map;
        }

        static Transform FindDirectClavicleParent(Transform upperArm, string expectedName)
        {
            return upperArm && upperArm.parent &&
                   string.Equals(upperArm.parent.name, expectedName, StringComparison.OrdinalIgnoreCase)
                ? upperArm.parent : null;
        }

        static bool TryResolveRestWorldMatrix(
            Transform target, Transform rigRoot,
            Dictionary<Transform, Matrix4x4> bindPoseWorldMatrices,
            HashSet<Transform> inconsistentBindPoseBones,
            out Matrix4x4 restWorld)
        {
            restWorld = Matrix4x4.identity;
            if (!target || !rigRoot || !target.IsChildOf(rigRoot) && target != rigRoot)
                return false;

            var unskinnedChain = new Stack<Transform>();
            Transform current = target;
            while (current && current != rigRoot && !bindPoseWorldMatrices.ContainsKey(current))
            {
                if (inconsistentBindPoseBones.Contains(current))
                    return false;
                unskinnedChain.Push(current);
                current = current.parent;
            }

            if (current && current != rigRoot)
            {
                if (inconsistentBindPoseBones.Contains(current))
                    return false;
                restWorld = bindPoseWorldMatrices[current];
            }
            else if (current == rigRoot)
            {
                restWorld = rigRoot.localToWorldMatrix;
            }
            else
            {
                return false;
            }

            while (unskinnedChain.Count > 0)
            {
                Transform child = unskinnedChain.Pop();
                restWorld *= Matrix4x4.TRS(child.localPosition, child.localRotation, child.localScale);
            }
            return IsFinite(restWorld);
        }

        static Dictionary<Transform, Matrix4x4> CaptureBindPoseWorldMatrices(
            GameObject avatar, out HashSet<Transform> inconsistentBones)
        {
            var captured = new Dictionary<Transform, Matrix4x4>();
            inconsistentBones = new HashSet<Transform>();
            foreach (SkinnedMeshRenderer renderer in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!renderer.sharedMesh || renderer.bones == null)
                    continue;
                Matrix4x4[] bindposes = renderer.sharedMesh.bindposes;
                for (int index = 0; index < renderer.bones.Length && index < bindposes.Length; index++)
                {
                    Transform bone = renderer.bones[index];
                    if (!bone)
                        continue;
                    Matrix4x4 bindWorld = renderer.transform.localToWorldMatrix * bindposes[index].inverse;
                    if (!IsFinite(bindWorld))
                        continue;
                    if (captured.TryGetValue(bone, out Matrix4x4 existing))
                    {
                        if (!MatrixApproximatelyEqual(existing, bindWorld, 0.0005f))
                            inconsistentBones.Add(bone);
                    }
                    else
                    {
                        captured.Add(bone, bindWorld);
                    }
                }
            }
            return captured;
        }

        static bool IsFinite(Matrix4x4 matrix)
        {
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    if (float.IsNaN(matrix[row, column]) || float.IsInfinity(matrix[row, column]))
                        return false;
            return Mathf.Abs(matrix.determinant) > 1e-18f;
        }

        static bool MatrixApproximatelyEqual(Matrix4x4 left, Matrix4x4 right, float tolerance)
        {
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    if (Mathf.Abs(left[row, column] - right[row, column]) > tolerance)
                        return false;
            return true;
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
            public string poseCapture;
            public string bodyFrame;
            public string skeletonWriter;
            public Vector3 bodySpaceWorldPositionM;
            public Quaternion bodySpaceWorldRotation;
            public Vector3 bodySpaceLossyScale;
            public RigCollisionProxyMap trunkCollisionProxy;
            public string[] upperLimbDofMap;
            public bool hasIndependentClavicleOrScapulaBones;
            public string clavicleArticulationStatus;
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
            public bool supportsClavicleArticulation;
            public string clavicleBonePath;
            public Vector3 claviclePivotPositionBodyM;
            public Quaternion neutralClavicleRotationBody;
            public Vector3 clavicleProtractionAxisBody;
            public Vector3 clavicleElevationAxisBody;
            public Vector3 clavicleAxialRotationAxisBody;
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
            public bool bindPoseCaptured;
            public bool bindPoseMappingsConsistent;
            public int bindPoseMappingCount;
            public bool isSkinnedBone;
            public bool localRestPoseCaptured;
            public string localRestPoseSource;
            public float[] bindPoseWorldMatrixRowMajor;
            public Vector3 bindPoseWorldPositionM;
            public Quaternion bindPoseWorldRotation;
            public Vector3 localRestPosition;
            public Quaternion localRestRotation;
            public Vector3 localScale;
            public string localAxesFrame;
            public Vector3 localAxisRight;
            public Vector3 localAxisUp;
            public Vector3 localAxisForward;
            public Vector3 currentLocalPosition;
            public Quaternion currentLocalRotation;
            public Vector3 currentLocalScale;
            public Vector3 currentWorldPositionM;
            public Quaternion currentWorldRotation;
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
            PlaceFirstPersonAnchor(anchor.transform, avatar);
            return anchor.transform;
        }

        internal static void PlaceFirstPersonAnchor(Transform anchor, Transform avatar)
        {
            // Head-bone local units inherit the FBX import scale. Position the camera in metres.
            anchor.SetPositionAndRotation(
                anchor.parent.position + avatar.rotation * new Vector3(0f, .055f, .10f),
                avatar.rotation * Quaternion.Euler(51f, 0f, 0f));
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
