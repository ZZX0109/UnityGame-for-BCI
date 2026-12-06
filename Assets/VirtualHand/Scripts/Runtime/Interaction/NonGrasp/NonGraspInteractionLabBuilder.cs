// GLM-H08-113: builds and saves the non-grasp interaction lab scene.
// The logic lives in the RUNTIME assembly (editor-guarded) so PlayMode
// tests exercise the exact scene path; the Editor menu shim forwards.
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;
using Scene = UnityEngine.SceneManagement.Scene;

namespace Neuralife.VirtualHand.Interaction.NonGrasp
{
    public static class NonGraspInteractionLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/NonGraspInteractionLab.unity";
        public const string RootName = "NonGraspInteractionLabRoot";
        public const int PushObjectId = 201;
        public const int SlideObjectId = 202;
        public const int PressObjectId = 203;

        public static GameObject Build()
        {
            // r1: PlayMode tests cannot call NewScene — there the lab
            // hierarchy is assembled in the CURRENT scene (the same
            // wiring); only the editor path creates+persists the asset.
            UnityEngine.SceneManagement.Scene scene =
                UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!Application.isPlaying)
            {
                scene = EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            var root = new GameObject(RootName);
            var hostGo = new GameObject("Host");
            hostGo.transform.SetParent(root.transform, false);
            var host = hostGo.AddComponent<VirtualHandHost>();

            // push cube: free body, Push profile
            var pushGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pushGo.name = "PushCube";
            pushGo.transform.SetParent(root.transform, false);
            pushGo.transform.position = new Vector3(-0.4f, 0.5f, 0f);
            var pushBody = pushGo.AddComponent<Rigidbody>();
            pushBody.useGravity = false;
            var pushProfile =
                new NonGraspMotionTargetProfile(PushObjectId);
            var pushProcessor = new NonGraspMotionProcessor(pushProfile);

            // constrained slider: Slide profile with a declared pull axis
            var slideGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slideGo.name = "Slider";
            slideGo.transform.SetParent(root.transform, false);
            slideGo.transform.position = new Vector3(0f, 0.5f, 0.2f);
            slideGo.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            var slideBody = slideGo.AddComponent<Rigidbody>();
            slideBody.useGravity = false;
            var slideProfile =
                new NonGraspMotionTargetProfile(SlideObjectId)
                {
                    LocalPullAxis = Vector3.right,
                    PullAxisTolerance = 0.5f,
                };
            var slideProcessor = new NonGraspMotionProcessor(slideProfile);

            // press button: NonGraspActionTarget + PressPokeProcessor
            var buttonGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            buttonGo.name = "PressButton";
            buttonGo.transform.SetParent(root.transform, false);
            buttonGo.transform.position = new Vector3(0.4f, 0.5f, 0f);
            var pressTarget = new NonGraspActionTarget(
                PressObjectId, requiredFingerCount: 1);
            var pressProcessor = new PressPokeProcessor(pressTarget);

            var runner = root.AddComponent<NonGraspInteractionLabRunner>();
            runner.host = host;
            runner.pushProcessor = pushProcessor;
            runner.slideProcessor = slideProcessor;
            runner.pressProcessor = pressProcessor;
            runner.pushBody = pushBody;
            runner.slideBody = slideBody;

            // r6 (review hour14): the saved scene carries its OWN real
            // tracked-source chain — Elena rigs + XRHandsPoseProvider +
            // HandInputRouter wired through the SAME production seams the
            // acceptance tests use (ConfigureTrackedReplay /
            // SetTrackedSource). The lost-tracking button stops THIS
            // chain; no test injection is needed to make the scene
            // operable. Idempotent: a rebuilt scene adopts existing
            // components instead of duplicating them.
            var router = root.GetComponent<HandInputRouter>()
                         ?? root.AddComponent<HandInputRouter>();
            host.inputRouter = router;
            var providerGo = root.transform.Find("TrackedProvider")?.gameObject;
            if (providerGo == null)
            {
                providerGo = new GameObject("TrackedProvider");
                providerGo.transform.SetParent(root.transform, false);
            }
            var provider = providerGo.GetComponent<XRHandsPoseProvider>()
                           ?? providerGo.AddComponent<XRHandsPoseProvider>();
            runner.trackedProvider = provider;
            HandRigDriver rigLeft = null, rigRight = null;
            foreach (var driver in root.GetComponentsInChildren<HandRigDriver>(true))
            {
                if (driver.IsMirrored) rigLeft = driver;
                else rigRight = driver;
            }
            if (rigLeft == null || rigRight == null)
            {
                foreach (var prefabName in new[] { "ElenaHand_L", "ElenaHand_R" })
                {
                    var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/VirtualHand/Prefabs/ElenaFF/" + prefabName + ".prefab");
                    if (prefab == null) continue;
                    var rig = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(
                        prefab, root.transform.gameObject.scene);
                    rig.name = prefabName;
                    rig.transform.SetParent(root.transform, false);
                }
                foreach (var driver in root.GetComponentsInChildren<HandRigDriver>(true))
                {
                    if (driver.IsMirrored) rigLeft = driver;
                    else rigRight = driver;
                }
            }
            if (rigLeft != null && rigRight != null)
                router.ConfigureTrackedReplay(provider, rigLeft, rigRight);
            // NOTE: the plain-C# replay source and the host's replay
            // contact authorization are RUNTIME state (not serializable);
            // NonGraspInteractionLabRunner.EnsureTrackedWiring binds them
            // idempotently on first GUI use after every scene load.

            // a capture camera + light so the scene is openable/legible
            var camGo = new GameObject("MainCamera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.position = new Vector3(0f, 1.4f, 1.6f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 0.45f, 0f) - camGo.transform.position);
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";
            var lightGo = new GameObject("KeyLight");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;

            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, ScenePath);
                var enabled = new System.Collections.Generic.List<
                    EditorBuildSettingsScene>(EditorBuildSettings.scenes);
                if (!enabled.Exists(s => s.path == ScenePath))
                {
                    enabled.Add(new EditorBuildSettingsScene(ScenePath, true));
                    EditorBuildSettings.scenes = enabled.ToArray();
                }
            }
            return root;
        }
    }
}
