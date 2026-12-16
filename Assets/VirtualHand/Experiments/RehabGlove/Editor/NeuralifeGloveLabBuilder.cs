#if UNITY_EDITOR
// Rehab glove module r4: builds the NeuralifeGloveLab scene (work-order
// module 3). Follows the accepted GraspGeometryLabBuilder pattern: a
// MenuItem-built, deterministic scene wired from the real Elena
// FirstPersonHands prefab (two HandRigDriver instances) plus the rehab
// glove runtime stack — GloveRehabRuntime drives both drivers from the
// simulated source (PRESET lane) through filter->calibration->mapping,
// GloveHud monitors, and the mirror path is configured but off by
// default. Play flow: press Play, watch the first-person hands follow
// the simulated finger bends; tune the mode/calibration via HUD.
using System;
using System.IO;
using Neuralife.VirtualHand.RehabGlove;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.RehabGlove.Editor
{
    /// <summary>Builds the NeuralifeGloveLab scene from real Elena assets.</summary>
    public static class NeuralifeGloveLabBuilder
    {
        public const string ExperimentDirectory =
            "Assets/VirtualHand/Experiments/RehabGlove";
        public const string ScenePath =
            ExperimentDirectory + "/NeuralifeGloveLab.unity";
        public const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        [MenuItem("Neuralife/Virtual Hand/Build Rehab Glove Lab")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scene.name = "NeuralifeGloveLab";

            var root = new GameObject("NeuralifeGloveLab");
            AddEnvironment(root.transform);

            GameObject handsAsset = AssetDatabase.LoadAssetAtPath<GameObject>(
                HandsPrefabPath);
            if (handsAsset == null)
                throw new InvalidOperationException(
                    "Missing real Elena hands prefab: " + HandsPrefabPath);
            var hands = (GameObject)PrefabUtility.InstantiatePrefab(handsAsset,
                scene);
            hands.name = "ElenaHands_ActualAsset";
            hands.transform.SetParent(root.transform, true);

            // The live control components would fight the glove pipeline
            // for the same drivers; the lab is driven by GloveRehabRuntime.
            foreach (MonoBehaviour component in
                     hands.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component is VirtualHandHost ||
                    component is HandInputRouter ||
                    component is XRHandsPoseProvider)
                    UnityEngine.Object.DestroyImmediate(component);
                else if (component is ControllerHandPair ||
                         component is FirstPersonWrist)
                {
                    component.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(
                        component);
                }
            }

            var drivers = hands.GetComponentsInChildren<HandRigDriver>(true);
            if (drivers.Length != 2)
                throw new InvalidOperationException(
                    "Expected two HandRigDriver instances in FirstPersonHands, got " +
                    drivers.Length);
            HandRigDriver left = null, right = null;
            foreach (var driver in drivers)
            {
                if (driver.IsMirrored) left = driver;
                else right = driver;
            }
            if (left == null || right == null)
                throw new InvalidOperationException(
                    "Could not disambiguate left/right HandRigDriver.");

            var runtimeObject = new GameObject("GloveRehabRuntime");
            runtimeObject.transform.SetParent(root.transform, false);
            var runtime = runtimeObject.AddComponent<GloveRehabRuntime>();
            runtime.leftDriver = left;
            runtime.rightDriver = right;

            var hudObject = new GameObject("GloveHud");
            hudObject.transform.SetParent(root.transform, false);
            var hud = hudObject.AddComponent<GloveHud>();
            hud.runtime = runtime;

            var trainingObject = new GameObject("GloveTrainingController");
            trainingObject.transform.SetParent(root.transform, false);
            var training = trainingObject.AddComponent<GloveTrainingController>();
            training.runtime = runtime;

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException(
                    "Could not save scene: " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[GLM-GLOVE-REHAB-R4] Built " + ScenePath);
        }

        /// <summary>Resolves the runtime wiring of a built scene without
        /// loading it into the editor as an active scene — used by
        /// EditMode acceptance tests.</summary>
        public static GloveRehabRuntime FindRuntime(Scene scene)
        {
            foreach (var go in scene.GetRootGameObjects())
            {
                var runtime = go.GetComponentInChildren<GloveRehabRuntime>(true);
                if (runtime != null) return runtime;
            }
            return null;
        }

        static void AddEnvironment(Transform parent)
        {
            var cameraObject = new GameObject("ExperimentCamera");
            cameraObject.transform.SetParent(parent, false);
            // first-person: camera between the hands, looking at them
            cameraObject.transform.position = new Vector3(0f, 0.18f, -0.45f);
            cameraObject.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
            cameraObject.AddComponent<Camera>();
            var tag = new GameObject("FirstPersonAnchor");
            tag.transform.SetParent(cameraObject.transform, false);

            var lightObject = new GameObject("ExperimentLight");
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
        }
    }
}


#endif
