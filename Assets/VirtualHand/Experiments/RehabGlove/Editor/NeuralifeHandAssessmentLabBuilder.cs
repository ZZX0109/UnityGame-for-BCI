#if UNITY_EDITOR
// Rehab glove module r9: builds the NeuralifeHandAssessmentLab scene
// (module 5 closure). Same accepted recipe as NeuralifeGloveLabBuilder
// — real Elena FirstPersonHands prefab, live control components
// stripped, both HandRigDriver instances wired to the GloveRehabRuntime
// — plus the GloveAssessmentController that feeds the runtime's
// pipeline frames into the performance / participation / classifier
// analyzers. Descriptive software scoring only; no clinical claim.
using System;
using Neuralife.VirtualHand.RehabGlove;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.RehabGlove.Editor
{
    /// <summary>Builds the NeuralifeHandAssessmentLab scene.</summary>
    public static class NeuralifeHandAssessmentLabBuilder
    {
        public const string ExperimentDirectory =
            "Assets/VirtualHand/Experiments/RehabGlove";
        public const string ScenePath =
            ExperimentDirectory + "/NeuralifeHandAssessmentLab.unity";
        public const string HandsPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

        [MenuItem("Neuralife/Virtual Hand/Build Hand Assessment Lab")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scene.name = "NeuralifeHandAssessmentLab";

            var root = new GameObject("NeuralifeHandAssessmentLab");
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

            var assessmentObject = new GameObject("GloveAssessmentController");
            assessmentObject.transform.SetParent(root.transform, false);
            var assessment =
                assessmentObject.AddComponent<GloveAssessmentController>();
            assessment.runtime = runtime;
            assessment.assessedHand = SeatedHandSide.Right;

            var hudObject = new GameObject("GloveHud");
            hudObject.transform.SetParent(root.transform, false);
            var hud = hudObject.AddComponent<GloveHud>();
            hud.runtime = runtime;

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException(
                    "Could not save scene: " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[GLM-GLOVE-REHAB-R9] Built " + ScenePath);
        }

        /// <summary>Resolves the assessment wiring of a built scene —
        /// used by the EditMode acceptance tests.</summary>
        public static GloveAssessmentController FindAssessment(
            Scene scene)
        {
            foreach (var go in scene.GetRootGameObjects())
            {
                var controller =
                    go.GetComponentInChildren<GloveAssessmentController>(
                        true);
                if (controller != null) return controller;
            }
            return null;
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
