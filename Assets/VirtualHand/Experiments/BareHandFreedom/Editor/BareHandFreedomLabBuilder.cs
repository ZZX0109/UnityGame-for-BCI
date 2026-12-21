using System;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using Unity.XR.CoreUtils;
using Unity.XR.OpenXR.Features.PICOSupport;
using Unity.XR.PXR;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace Neuralife.VirtualHand.Editor
{
    public static class BareHandFreedomLabBuilder
    {
        const string Directory = "Assets/VirtualHand/Experiments/BareHandFreedom";
        public const string ScenePath = Directory + "/BareHandFreedomLab.unity";
        public const string DualArmsScenePath = Directory + "/BareHandDualArmsLab.unity";
        const string ReleasedSkinFolder = "Assets/VirtualHand/Experiments/UpperLimbCore/";
        const string FontPath = Directory + "/BareHandLabSans.otf";
        const string Menu = "Neuralife/Bare Hand Freedom/";

        static readonly Color Background = new Color(0.046f, 0.074f, 0.115f);
        static readonly Color Surface = new Color(0.066f, 0.102f, 0.153f, 0.96f);
        static readonly Color Card = new Color(0.105f, 0.155f, 0.215f);
        static readonly Color Foreground = new Color(0.92f, 0.95f, 0.99f);
        static readonly Color Secondary = new Color(0.68f, 0.77f, 0.86f);
        static readonly Color LeftAccent = new Color(0.30f, 0.92f, 0.81f);
        static readonly Color RightAccent = new Color(1f, 0.69f, 0.43f);

        [MenuItem(Menu + "Open Test Scene")]
        public static void OpenScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }

        [MenuItem(Menu + "Open Dual Arms Scene")]
        public static void OpenDualArmsScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(DualArmsScenePath);
        }

        public static void GenerateScene() => GenerateScene(false);

        public static void GenerateDualArmsScene() => GenerateScene(true);

        static void GenerateScene(bool dualArms)
        {
            ConfigureOpenXR(BuildTargetGroup.Standalone);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var origin = new GameObject("XR Origin").AddComponent<XROrigin>();
            var tracking = new GameObject("Tracking space").transform;
            tracking.SetParent(origin.transform, false);
            origin.CameraFloorOffsetObject = tracking.gameObject;
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;
            origin.CameraYOffset = 0f;

            Camera camera = new GameObject("XR Camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
            camera.transform.SetParent(tracking, false);
            camera.tag = "MainCamera";
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 20f;
            camera.fieldOfView = 40f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            origin.Camera = camera;
            var poseDriver = camera.gameObject.AddComponent<TrackedPoseDriver>();
            poseDriver.positionInput = PoseInput("Head Position", "<XRHMD>/centerEyePosition");
            poseDriver.rotationInput = PoseInput("Head Rotation", "<XRHMD>/centerEyeRotation");
            poseDriver.trackingStateInput = PoseInput("Head Tracking State", "<XRHMD>/trackingState");
            poseDriver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;

            var lab = new GameObject("Bare Hand Freedom Lab").AddComponent<BareHandFreedomLab>();
            lab.source = lab.gameObject.AddComponent<BareHandTrackingSource>();
            if (dualArms) lab.dualArms = CreateDualArms(tracking, camera.transform);
            else CreateShortHands(lab, tracking);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.48f, 0.53f);
            CreateLight("Hand key light", new Vector3(36f, -25f, 0f), 0.85f);
            CreateLight("Hand fill light", new Vector3(15f, 145f, 0f), 0.38f);
            CreatePanel(lab, camera.transform, dualArms);

            if (!EditorSceneManager.SaveScene(scene, dualArms ? DualArmsScenePath : ScenePath))
                throw new InvalidOperationException("Could not save the bare-hand test scene.");
            AssetDatabase.SaveAssets();
        }

        static void CreateShortHands(BareHandFreedomLab lab, Transform tracking)
        {
            var approvedRig = AssetDatabase.LoadAssetAtPath<GameObject>(ReleasedSkinFolder + "UpperLimbBareArmLabRig.prefab");
            var reviewSkin = AssetDatabase.LoadAssetAtPath<Material>(ReleasedSkinFolder + "UpperLimbReviewSkin.mat");
            if (!approvedRig || !reviewSkin)
                throw new InvalidOperationException("The dual-arm release skin assets could not be loaded.");
            var sourceRig = UnityEngine.Object.Instantiate(approvedRig);
            try
            {
                var body = sourceRig.GetComponent<FullBodyPoseController>();
                var skins = sourceRig.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                lab.leftHandSkin = CreateSkin(tracking, body.leftElbow, body.leftWrist,
                    skins.Single(skin => skin.name == "Bare forearm skin L"), reviewSkin, true);
                lab.rightHandSkin = CreateSkin(tracking, body.rightElbow, body.rightWrist,
                    skins.Single(skin => skin.name == "Bare forearm skin R"), reviewSkin, false);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sourceRig);
            }
        }

        static BareHandDualArmRig CreateDualArms(Transform tracking, Transform head)
        {
            const string releasePath = ReleasedSkinFolder + "NeuralifeUpperLimbLab.unity";
            Scene release = SceneManager.GetSceneByPath(releasePath);
            bool openHere = !release.isLoaded;
            if (openHere) release = EditorSceneManager.OpenScene(releasePath, OpenSceneMode.Additive);
            try
            {
                var releaseBody = release.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<FullBodyPoseController>(true)).Single();
                var rig = UnityEngine.Object.Instantiate(releaseBody.gameObject, tracking, false);
                rig.name = "Released Game04 dual arms";
                var body = rig.GetComponent<FullBodyPoseController>();
                var twist = rig.GetComponent<UpperLimbForearmSkinTwist>();
                var palms = rig.GetComponentsInChildren<HandRigDriver>(true);
                if (!twist || !twist.proximalSkin || !twist.leftForearmSkin || !twist.rightForearmSkin ||
                    palms.Length != 2 ||
                    !twist.leftForearmSkin.GetComponent<UpperLimbWristSkinBend>() ||
                    !twist.rightForearmSkin.GetComponent<UpperLimbWristSkinBend>())
                    throw new InvalidOperationException("The published scene is missing its complete arm skin bindings.");

                var skin = new Renderer[] { twist.proximalSkin, twist.leftForearmSkin, twist.rightForearmSkin,
                    palms[0].GetComponentInChildren<SkinnedMeshRenderer>(true),
                    palms[1].GetComponentInChildren<SkinnedMeshRenderer>(true) };
                foreach (var renderer in rig.GetComponentsInChildren<Renderer>(true))
                    if (skin.Contains(renderer)) renderer.enabled = false;
                    else UnityEngine.Object.DestroyImmediate(renderer);
                foreach (var behaviour in rig.GetComponentsInChildren<MonoBehaviour>(true))
                    if (behaviour != body && behaviour != twist && !(behaviour is HandRigDriver) &&
                        !(behaviour is UpperLimbWristSkinBend))
                        UnityEngine.Object.DestroyImmediate(behaviour);
                foreach (var animator in rig.GetComponentsInChildren<Animator>(true))
                    UnityEngine.Object.DestroyImmediate(animator);
                foreach (var animation in rig.GetComponentsInChildren<Animation>(true))
                    UnityEngine.Object.DestroyImmediate(animation);
                foreach (var filter in rig.GetComponentsInChildren<MeshFilter>(true))
                    UnityEngine.Object.DestroyImmediate(filter);
                foreach (var collider in rig.GetComponentsInChildren<Collider>(true))
                    UnityEngine.Object.DestroyImmediate(collider);

                twist.UseDisplayRig(body);
                var dualArms = rig.AddComponent<BareHandDualArmRig>();
                dualArms.Configure(head, tracking, body, twist);
                return dualArms;
            }
            finally
            {
                if (openHere) EditorSceneManager.CloseScene(release, true);
            }
        }

        [MenuItem(Menu + "Build Windows OpenXR Test")]
        public static void BuildWindowsLab()
        {
            ConfigureOpenXR(BuildTargetGroup.Standalone);
            string output = Environment.GetEnvironmentVariable("NEURALIFE_BARE_HAND_BUILD_PATH");
            if (string.IsNullOrWhiteSpace(output))
                output = Path.GetFullPath("Builds/BareHandFreedom/BareHandFreedomLab.exe");
            string previousName = PlayerSettings.productName;
            FullScreenMode previousMode = PlayerSettings.fullScreenMode;
            int previousWidth = PlayerSettings.defaultScreenWidth;
            int previousHeight = PlayerSettings.defaultScreenHeight;
            BuildReport report;
            try
            {
                PlayerSettings.productName = "Game04 Bare Hand Freedom";
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.defaultScreenWidth = 1280;
                PlayerSettings.defaultScreenHeight = 720;
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath, DualArmsScenePath, ContactScene },
                    target = BuildTarget.StandaloneWindows64,
                    locationPathName = output
                });
            }
            finally
            {
                PlayerSettings.productName = previousName;
                PlayerSettings.fullScreenMode = previousMode;
                PlayerSettings.defaultScreenWidth = previousWidth;
                PlayerSettings.defaultScreenHeight = previousHeight;
            }
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"Bare-hand test build {report.summary.result}.");
            Debug.Log($"Bare-hand test built at {report.summary.outputPath} ({report.summary.totalSize} bytes).");
        }

        [MenuItem(Menu + "Build PICO APK")]
        public static void BuildPicoLab() => BuildPicoScene(ScenePath, "com.neuralife.barehandfreedomlab",
            "Game04 Bare Hand Freedom", "BareHandFreedomLab.apk");

        [MenuItem(Menu + "Build PICO Dual Arms APK")]
        public static void BuildPicoDualArmsLab() => BuildPicoScene(DualArmsScenePath,
            "com.neuralife.barehandfreedomlab.dualarms", "Game04 Dual Arms", "BareHandDualArmsLab.apk");

        public const string ContactScene=Directory+"/BareHandContactCheck.unity";
        [MenuItem(Menu+"Build PICO contact check")]
        public static void BuildContactCheck()
        {
            if (!File.Exists(ContactScene)) CreateContactCheck();
            BuildPicoScene(ContactScene,"com.neuralife.barehandfreedomlab.contact","Neuralife Contact Check","ContactCheck.apk");
        }
        public static void CreateContactCheck()
        {
            var scene=EditorSceneManager.OpenScene(DualArmsScenePath,OpenSceneMode.Single);
            var lab=UnityEngine.Object.FindObjectOfType<BareHandFreedomLab>();
            var space=GameObject.Find("Tracking space").transform;
            var observer=lab.gameObject.AddComponent<BareHandContactCheck>();
            observer.lab=lab;
            observer.space=space;
            var desk=GameObject.CreatePrimitive(PrimitiveType.Cube);
            desk.name="Contact check table";
            desk.transform.SetParent(space,false);
            desk.transform.localPosition=new Vector3(0,.725f,.38f);
            desk.transform.localScale=new Vector3(.9f,.05f,.52f);
            var cup=new GameObject("Cup 601 • observation only").transform;
            cup.SetParent(space,false);
            cup.localPosition=new Vector3(.08f,.8f,.34f);
            observer.cup=cup;
            for(int i=0;i<32;i++)
            {
                var wall=GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                wall.SetParent(cup,false);
                wall.localRotation=Quaternion.Euler(0,i*360f/32,0);
                wall.localPosition=wall.localRotation*Vector3.forward*.036f;
                wall.localScale=new Vector3(.00739f,.1f,.003f);
            }
            var disk=GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
            disk.SetParent(cup,false);
            disk.localPosition=Vector3.down*.0485f;
            disk.localScale=new Vector3(.075f,.0015f,.075f);
            UnityEngine.Object.DestroyImmediate(disk.GetComponent<Collider>());
            var floor=disk.gameObject.AddComponent<MeshCollider>();
            floor.sharedMesh=disk.GetComponent<MeshFilter>().sharedMesh;
            if(!EditorSceneManager.SaveScene(scene,ContactScene,true)) throw new InvalidOperationException(ContactScene);
        }

        public static void BuildPicoSet()
        {
            BuildPicoLab();
            BuildPicoDualArmsLab();
            BuildContactCheck();
            BuildCup();
            BuildTraining();
        }

        public static void BuildW02()
        {
            var oldVersion=PlayerSettings.bundleVersion;
            var oldCode=PlayerSettings.Android.bundleVersionCode;
            try
            {
                PlayerSettings.bundleVersion="2.1.0";
                PlayerSettings.Android.bundleVersionCode=261221;
                BuildPicoScene(ContactScene,"com.neuralife.barehandfreedomlab.training.w02","Neuralife W02","W02.apk");
            }
            finally
            {
                PlayerSettings.bundleVersion=oldVersion;
                PlayerSettings.Android.bundleVersionCode=oldCode;
            }
        }
        public static void BuildTraining() => BuildPicoScene(ContactScene,
            "com.neuralife.barehandfreedomlab.training","Neuralife Tracked Tasks","Training.apk");
        public static void BuildCup() => BuildPicoScene(ContactScene,
            "com.neuralife.barehandfreedomlab.cup","Neuralife Cup","Cup.apk");

        static void BuildPicoScene(string scenePath, string packageName, string productName, string apkName)
        {
            const BuildTarget target = BuildTarget.Android;
            const BuildTargetGroup group = BuildTargetGroup.Android;
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
                throw new InvalidOperationException("Install Android Build Support before building the PICO test.");

            ConfigureOpenXR(group);
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            var pico = settings.GetFeature<PICOFeature>();
            var extensions = settings.GetFeature<OpenXRExtensions>();
            if (!pico || !extensions)
                throw new InvalidOperationException("PICO OpenXR Support is missing.");

            pico.enabled = true;
            extensions.enabled = true;
            var picoProject = PICOProjectSetting.GetProjectConfig();
            picoProject.isHandTracking = true;
            picoProject.handTrackingSupportType = HandTrackingSupport.HandsOnly;
            // The SDK's build callback trims this value, including for local tests without a store ID.
            var picoPlatform = PXR_PlatformSetting.Instance;
            if (picoPlatform.appID == null)
            {
                picoPlatform.appID = string.Empty;
                EditorUtility.SetDirty(picoPlatform);
            }
            EditorUtility.SetDirty(pico);
            EditorUtility.SetDirty(extensions);
            EditorUtility.SetDirty(picoProject);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            string output = scenePath==ContactScene && apkName!="W02.apk"?null:Environment.GetEnvironmentVariable("NEURALIFE_BARE_HAND_APK_PATH");
            if (string.IsNullOrWhiteSpace(output))
                output = Path.GetFullPath("Builds/BareHandFreedom/PICO/" + apkName);

            var android = NamedBuildTarget.Android;
            string previousName = PlayerSettings.productName;
            string previousIdentifier = PlayerSettings.GetApplicationIdentifier(android);
            ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(android);
            AndroidArchitecture previousArchitectures = PlayerSettings.Android.targetArchitectures;
            AndroidSdkVersions previousMinApi = PlayerSettings.Android.minSdkVersion;
            AndroidSdkVersions previousTargetApi = PlayerSettings.Android.targetSdkVersion;
            UIOrientation previousOrientation = PlayerSettings.defaultInterfaceOrientation;
            ColorSpace previousColorSpace = PlayerSettings.colorSpace;
            bool previousUseDefaultApis = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
            GraphicsDeviceType[] previousApis = PlayerSettings.GetGraphicsAPIs(target);
            bool previousBundle = EditorUserBuildSettings.buildAppBundle;
            bool previousStrip = PlayerSettings.stripEngineCode;
            bool previousTiming = PlayerSettings.enableFrameTimingStats;
            bool previousExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            BuildReport report;
            try
            {
                // Runtime primitives in Training require native Sphere/CapsuleCollider classes absent from the saved scene.
                if (packageName=="com.neuralife.barehandfreedomlab.training" || apkName=="W02.apk")
                {
                    PlayerSettings.stripEngineCode=false;
                    PlayerSettings.enableFrameTimingStats=true;
                }
                PlayerSettings.productName = productName;
                PlayerSettings.SetApplicationIdentifier(android, packageName);
                PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
                PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
                PlayerSettings.colorSpace = ColorSpace.Linear;
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.OpenGLES3 });
                EditorUserBuildSettings.buildAppBundle = false;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scenePath },
                    target = target,
                    locationPathName = output
                });
            }
            finally
            {
                PlayerSettings.productName = previousName;
                PlayerSettings.SetApplicationIdentifier(android, previousIdentifier);
                PlayerSettings.SetScriptingBackend(android, previousBackend);
                PlayerSettings.Android.targetArchitectures = previousArchitectures;
                PlayerSettings.Android.minSdkVersion = previousMinApi;
                PlayerSettings.Android.targetSdkVersion = previousTargetApi;
                PlayerSettings.defaultInterfaceOrientation = previousOrientation;
                PlayerSettings.colorSpace = previousColorSpace;
                PlayerSettings.SetGraphicsAPIs(target, previousApis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, previousUseDefaultApis);
                EditorUserBuildSettings.buildAppBundle = previousBundle;
                PlayerSettings.stripEngineCode = previousStrip;
                PlayerSettings.enableFrameTimingStats = previousTiming;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = previousExport;
            }

            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"PICO bare-hand test build {report.summary.result}.");
            Debug.Log($"PICO bare-hand test built at {report.summary.outputPath} ({report.summary.totalSize} bytes).");
        }

        static void ConfigureOpenXR(BuildTargetGroup target)
        {
            if (!EditorBuildSettings.TryGetConfigObject<XRGeneralSettingsPerBuildTarget>(
                    XRGeneralSettings.k_SettingsKey, out var settings) || !settings)
                throw new InvalidOperationException("XR Plug-in Management settings are missing.");

            if (!settings.HasManagerSettingsForBuildTarget(target))
                settings.CreateDefaultManagerSettingsForBuildTarget(target);
            XRGeneralSettings platform = settings.SettingsForBuildTarget(target);
            XRManagerSettings manager = platform.Manager;
            if (!manager.activeLoaders.Any(loader => loader is OpenXRLoader) &&
                !XRPackageMetadataStore.AssignLoader(manager, typeof(OpenXRLoader).FullName, target))
                throw new InvalidOperationException($"Could not assign OpenXR to {target}.");
            platform.InitManagerOnStart = true;

            FeatureHelpers.RefreshFeatures(target);
            OpenXRSettings openXR = OpenXRSettings.GetSettingsForBuildTargetGroup(target);
            var handTracking = openXR?.GetFeature<HandTracking>();
            var simpleProfile = openXR?.GetFeature<KHRSimpleControllerProfile>();
            if (!handTracking || !simpleProfile)
                throw new InvalidOperationException($"OpenXR features could not be configured for {target}.");
            handTracking.enabled = true;

            // Unity OpenXR 1.11 validates one interaction profile at build time.
            // The lab reads only XRHandSubsystem data.
            simpleProfile.enabled = true;
            EditorUtility.SetDirty(platform);
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(handTracking);
            EditorUtility.SetDirty(simpleProfile);
            EditorUtility.SetDirty(openXR);
            AssetDatabase.SaveAssets();
        }

        static InputActionProperty PoseInput(string name, string binding) =>
            new InputActionProperty(new InputAction(name, InputActionType.PassThrough, binding));

        static Transform CreateSkin(Transform trackingSpace, Transform elbow, Transform wrist,
                                    SkinnedMeshRenderer forearm, Material skin, bool left)
        {
            var driver = wrist.GetComponentInChildren<HandRigDriver>(true);
            var palm = driver ? driver.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            if (!palm || !driver.CacheBones() || forearm.bones[0] != elbow || !wrist.IsChildOf(elbow))
                throw new InvalidOperationException("The released wrist and palm could not be bound.");

            var bones = driver.GetComponentsInChildren<Transform>(true);
            Transform Bone(string name) => Array.Find(bones, bone => ElenaNativeRigProfile.MatchesBone(bone.name, name))
                ?? throw new InvalidOperationException("Missing hand skin landmark " + name);
            var palmRoot = Bone("hand.R_02");
            Vector3 forward = Bone("middle_01").position - palmRoot.position;
            Vector3 across = Bone("pinky_01").position - Bone("index_01").position;
            Vector3 dorsal = Vector3.Cross(forward, left ? -across : across);
            if (dorsal.sqrMagnitude < 1e-10f)
                throw new InvalidOperationException("The released hand skin has an invalid palm basis.");

            var mount = new GameObject(left ? "Left skinned hand" : "Right skinned hand").transform;
            mount.SetParent(trackingSpace, false);
            mount.SetPositionAndRotation(palmRoot.position, Quaternion.LookRotation(forward, dorsal));
            // Keep the released hand proportions and attach the forearm in the palm's bind space.
            elbow.SetParent(mount, true);
            palm.sharedMaterial = skin;
            AttachedForearmSkin.Attach(forearm, palm, left);
            mount.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            UnityEngine.Object.DestroyImmediate(driver);
            foreach (var animator in mount.GetComponentsInChildren<Animator>(true))
                UnityEngine.Object.DestroyImmediate(animator);
            foreach (var animation in mount.GetComponentsInChildren<Animation>(true))
                UnityEngine.Object.DestroyImmediate(animation);

            mount.gameObject.SetActive(false);
            return mount;
        }

        static void CreateLight(string name, Vector3 rotation, float intensity)
        {
            var light = new GameObject(name).AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(rotation);
            light.intensity = intensity;
            light.shadows = LightShadows.None;
        }

        static void CreatePanel(BareHandFreedomLab lab, Transform camera, bool dualArms)
        {
            Font font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            if (!font) throw new InvalidOperationException("Bare-hand lab font is missing.");
            var panel = new GameObject("Hand measurement display", typeof(RectTransform), typeof(Canvas));
            var canvas = panel.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera.GetComponent<Camera>();
            var rect = (RectTransform)panel.transform;
            rect.SetParent(camera, false);
            rect.sizeDelta = new Vector2(1064, 430);
            rect.localPosition = new Vector3(0f, 0.17f, 1.05f);
            rect.localScale = Vector3.one * 0.00088f;

            Box(rect, "Panel", 0, 0, 1064, 430, Surface);
            Label(rect, font, dualArms ? "Game04  Dual Arms" : "裸手自由度测试",
                27, 15, 998, 45, 32, Foreground, true);
            Label(rect, font, dualArms ? "Wrist and fingers tracked. Shoulders and elbows estimated."
                : "逐节弯曲和张开手指，观察角度；把手移出视野，检查失追。", 29, 64, 1000, 30, 20, Secondary);
            Box(rect, "Tracking status", 24, 104, 1016, 38, Card);
            lab.trackingStatus = Label(rect, font, "等待 OpenXR 头显", 36, 104, 991, 38, 20, Foreground);
            lab.leftReadout = CreateReadout(rect, font, 24, "左手", LeftAccent);
            lab.rightReadout = CreateReadout(rect, font, 540, "右手", RightAccent);
            Label(rect, font, "拇指三列为基部、掌指、指间。其余四指为掌指、近端、远端。", 29, 398, 1008, 24, 17, Secondary);
        }

        static BareHandFreedomLab.HandReadout CreateReadout(RectTransform panel, Font font,
                                                            float x, string title, Color accent)
        {
            RectTransform card = Box(panel, title + " card", x, 155, 500, 236, Card);
            Label(card, font, title, 14, 7, 83, 35, 25, accent, true);
            Text state = Label(card, font, "未追踪", 99, 9, 387, 31, 19, Secondary, true);
            Text pose = Label(card, font, "腕位置 —    腕旋转 —\n捏距 —", 15, 43, 474, 51, 17, Secondary);
            Box(card, "Column headings", 11, 96, 478, 30, Surface);
            Label(card, font, "手指", 16, 96, 80, 30, 16, Secondary, true);
            string[] headings = { "基部", "中节", "末节", "展角" };
            var values = new Text[headings.Length];
            Label(card, font, "拇指\n食指\n中指\n无名指\n小指", 16, 127, 83, 103, 17, Foreground);
            for (int i = 0; i < headings.Length; i++)
            {
                float columnX = 102 + i * 94;
                Label(card, font, headings[i], columnX, 96, 91, 30, 16, Secondary, true, TextAnchor.MiddleCenter);
                values[i] = Label(card, font, "—\n—\n—\n—\n—",
                    columnX, 127, 91, 103, 17, Foreground, false, TextAnchor.MiddleCenter);
            }
            return new BareHandFreedomLab.HandReadout { state = state, pose = pose, angles = values };
        }

        static RectTransform Box(RectTransform parent, string objectName, float x, float y,
                                 float width, float height, Color color)
        {
            RectTransform rect = Place(parent, objectName, x, y, width, height);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rect;
        }

        static Text Label(RectTransform parent, Font font, string value, float x, float y,
                          float width, float height, int size, Color color, bool bold = false,
                          TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var text = Place(parent, value.Split('\n')[0], x, y, width, height).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.alignment = anchor;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.text = value;
            return text;
        }

        static RectTransform Place(RectTransform parent, string objectName, float x, float y,
                                   float width, float height)
        {
            var rect = (RectTransform)new GameObject(objectName, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }
    }
}
