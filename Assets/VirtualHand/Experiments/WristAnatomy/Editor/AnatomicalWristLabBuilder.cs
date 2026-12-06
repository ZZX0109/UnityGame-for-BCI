// GLM-H06-122: builds the SAVED AnatomicalWristLab scene — the accepted
// demo Host + two Elena hands + the lab controller + a readable display.
// Editor-only persistence; the runtime path (BuildInPlace) is what the
// PlayMode tests exercise.
using UnityEngine;
using UnityEditor;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using UnityEditor.SceneManagement;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    public static class AnatomicalWristLabBuilder
    {
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/AnatomicalWristLab.unity";

        /// <summary>Builds (or idempotently completes) the lab hierarchy in
        /// the active scene. Returns the lab root.</summary>
        public static GameObject BuildInPlace()
        {
            var root = GameObject.Find(AnatomicalWristLabController.RootName);
            if (root == null)
            {
                root = new GameObject(AnatomicalWristLabController.RootName);
                if (!Application.isPlaying)
                {
                    var scene = EditorSceneManager.GetActiveScene();
                    UnityEngine.SceneManagement.SceneManager
                        .MoveGameObjectToScene(root, scene);
                }
            }

            // the production chain: ONE Host (+ Router) on the root —
            // without it the demo's LabReady never turns true.
            if (root.GetComponent<VirtualHandHost>() == null)
                root.AddComponent<VirtualHandHost>();
            if (root.GetComponent<HandInputRouter>() == null)
                root.AddComponent<HandInputRouter>();
            var demo = root.GetComponent<NeuralifeDemoController>()
                       ?? root.AddComponent<NeuralifeDemoController>();
            var controller = root.GetComponent<AnatomicalWristLabController>()
                             ?? root.AddComponent<AnatomicalWristLabController>();
            controller.demo = demo;

            // r5: the demo controller's own Start() ADDITIVELY LOADS the
            // accepted PhysicalGraspLab.unity when no lab driver exists in
            // the scene — the production composition. Do NOT hand-build a
            // partial grasp chain here (a fabricated executor/driver pair
            // would skip the FSM geometry and fail init). Register the
            // accepted lab scene in the build settings so the load works.
            // register the accepted PhysicalGraspLab scene so the demo's
            // own additive load in Start() succeeds.
            var bs = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            const string labScene =
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
            if (!bs.Exists(x => x.path == labScene))
            {
                bs.Add(new UnityEditor.EditorBuildSettingsScene(labScene, true));
                UnityEditor.EditorBuildSettings.scenes = bs.ToArray();
            }

            // the TWO Elena hands (bilateral lab): the accepted route
            // drives real rigs, so the scene instantiates both prefabs.
            EnsureHand(root, "ElenaHand_L");
            EnsureHand(root, "ElenaHand_R");
            if (!controller.EnsureWristOutputPath())
                Debug.LogWarning(
                    "Anatomical wrist outputs could not be wired; check the " +
                    "Elena hand prefabs and existing ControllerHandPair.", root);

            // the readable display (world-space TextMesh: captured by
            // RenderTexture cameras)
            var display = root.transform.Find(
                AnatomicalWristLabController.DisplayRootName);
            if (display == null)
            {
                display = new GameObject(
                    AnatomicalWristLabController.DisplayRootName).transform;
                display.SetParent(root.transform, false);
                display.localPosition = new Vector3(-0.14f, 0.32f, 0f);
                var mesh = display.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0042f;
                mesh.anchor = TextAnchor.UpperLeft;
                mesh.color = Color.white;
                // the TextMesh readable face is its local -Z; the capture
                // camera sits at +Z — yaw 180 so the text is not mirrored.
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
                Font font = Resources.GetBuiltinResource<Font>(
                    "LegacyRuntime.ttf");
                mesh.font = font;
                mesh.GetComponent<MeshRenderer>().sharedMaterial =
                    font.material;
            }
            else
            {
                // self-heal an older committed pose
                display.localPosition = new Vector3(-0.14f, 0.32f, 0f);
                AnatomicalWristLabController.EnsureDisplayFacing(display);
            }

            return root;
        }

        static void EnsureHand(GameObject root, string name)
        {
            if (root.transform.Find(name) != null) return;
            var wristOutput = root.transform.Find(name + "_WristOutput");
            if (wristOutput != null && wristOutput.Find(name) != null) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/" + name + ".prefab");
            if (prefab == null) return;
            var hand = (GameObject)PrefabUtility.InstantiatePrefab(
                prefab, root.transform.gameObject.scene);
            hand.name = name;
            hand.transform.SetParent(root.transform, false);
        }

        /// <summary>Builds in place then SAVES the lab scene asset,
        /// registering it in the build settings.</summary>
        public static void BuildAndSaveScene()
        {
            BuildInPlace();
            var scene = UnityEngine.SceneManagement.SceneManager
                .GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AnatomicalWristLabController.EnsureInSceneBuildSettings();
        }

        [MenuItem("Neuralife/VirtualHand/Build Anatomical Wrist Lab")]
        public static void BuildFromMenu() => BuildAndSaveScene();
    }
}
