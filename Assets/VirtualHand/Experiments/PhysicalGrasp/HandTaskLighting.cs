using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // The lights belong to the loaded scene, not to a particular task or hand rig.
    internal static class HandTaskLighting
    {
        const string Root = "Assets/VirtualHand/Experiments/";
        internal const string Desk = Root + "PhysicalGrasp/PhysicalGraspLab.unity";
        internal const string Palm = Root + "InHandManipulation/InHandManipulationLab.unity";
        internal const string Keys = Root + "DexterousInputLab/Scenes/DexterousInputLab.unity";
        internal const string Arms = Root + "UpperLimbCore/NeuralifeUpperLimbLab.unity";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            // Play can restart without a domain reload.
            SceneManager.sceneLoaded -= OnLoaded;
            SceneManager.sceneLoaded += OnLoaded;
            Apply(SceneManager.GetActiveScene());
        }

        static void OnLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) Apply(scene);
        }

        static void Apply(Scene scene)
        {
            string keyName;
            switch (scene.path)
            {
                case Desk:
                case Palm: keyName = "ExperimentLight"; break;
                case Keys: keyName = "DexterousInputKeyLight"; break;
                case Arms: keyName = "LabKeyLight"; break;
                default: return;
            }

            Light key = null, fill = null;
            foreach (var root in scene.GetRootGameObjects())
            foreach (var light in root.GetComponentsInChildren<Light>(true))
            {
                if (light.name == keyName) key = light;
                else if (light.name == "Desk diffuse fill" || light.name == "LabFrontFillLight") fill = light;
            }
            if (!key)
            {
                Debug.LogWarning($"[HandTaskLighting] Missing {keyName} in {scene.path}");
                return;
            }

            // Match the original PourMilk / CutPotato / UnscrewLid balance.
            RenderSettings.reflectionIntensity = .12f;
            RenderSettings.ambientMode = AmbientMode.Flat;
            // The upper-limb lab starts at a 164-degree orbit. Its palms face
            // away from the desk key. Keep the reflection cap and two lights,
            // but distribute a little more light into the finger shadows.
            bool arms = scene.path == Arms;
            RenderSettings.ambientLight = arms
                ? new Color(.14f, .15f, .16f)
                : new Color(.34f * .12f, .38f * .12f, .44f * .12f);
            key.transform.rotation = Quaternion.Euler(45f, -35f, 0f);
            key.color = Color.white;
            key.intensity = arms ? .96f : 1f;

            // Reuse the upper-limb fill instead of adding a second light over it.
            if (!fill)
            {
                fill = new GameObject("Desk diffuse fill").AddComponent<Light>();
                fill.transform.SetParent(key.transform, false);
            }
            fill.type = LightType.Directional;
            fill.transform.rotation = Quaternion.LookRotation(arms
                ? new Vector3(.28f, -.18f, -1f)
                : new Vector3(-.48f, -.24f, -1f));
            fill.color = new Color(.92f, .96f, 1f);
            fill.intensity = .72f;
            fill.shadows = LightShadows.None;
        }
    }
}
