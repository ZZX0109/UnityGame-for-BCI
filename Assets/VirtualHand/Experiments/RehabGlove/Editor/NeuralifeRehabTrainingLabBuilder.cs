#if UNITY_EDITOR
// Rehab glove module r15: builds the NeuralifeRehabTrainingLab scene
// (module 6, item 3 — the four-mode integration). Real Elena
// FirstPersonHands + GloveRehabRuntime + GloveTrainingController (four
// task engines) + GloveAssessmentController + GloveIntentAssist (mode
// 4's permit is software-only) + GloveHud + first-person camera.
// Same accepted recipe as the r4/r9 builders. Descriptive software
// scoring only; no clinical claim.
using System;
using Neuralife.VirtualHand.RehabGlove;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.RehabGlove.Editor
{
    /// <summary>Builds the NeuralifeRehabTrainingLab scene.</summary>
    public static class NeuralifeRehabTrainingLabBuilder
    {
        public const string ExperimentDirectory =
            "Assets/VirtualHand/Experiments/RehabGlove";
        public const string ScenePath =
            ExperimentDirectory + "/NeuralifeRehabTrainingLab.unity";
        public const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        [MenuItem("Neuralife/Virtual Hand/Build Rehab Training Lab")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scene.name = "NeuralifeRehabTrainingLab";

            var root = new GameObject("NeuralifeRehabTrainingLab");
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
                    "Expected two HandRigDriver instances, got " +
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

            var trainingObject = new GameObject("GloveTrainingController");
            trainingObject.transform.SetParent(root.transform, false);
            var training =
                trainingObject.AddComponent<GloveTrainingController>();
            training.runtime = runtime;

            var assessmentObject = new GameObject("GloveAssessmentController");
            assessmentObject.transform.SetParent(root.transform, false);
            var assessment =
                assessmentObject.AddComponent<GloveAssessmentController>();
            assessment.runtime = runtime;

            var intentObject = new GameObject("GloveIntentAssist");
            intentObject.transform.SetParent(root.transform, false);
            var intent = intentObject.AddComponent<GloveIntentAssist>();
            intent.runtime = runtime;
            intent.assessment = assessment;
            // Deliberately no auxiliary signal without a connected source.

            var hudObject = new GameObject("GloveHud");
            hudObject.transform.SetParent(root.transform, false);
            var hud = hudObject.AddComponent<GloveHud>();
            hud.runtime = runtime;

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException(
                    "Could not save scene: " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[GLM-GLOVE-REHAB-R15] Built " + ScenePath);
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
    }
}


#endif
