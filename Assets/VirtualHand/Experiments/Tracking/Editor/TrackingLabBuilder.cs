using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace Neuralife.VirtualHand.Experiments.Tracking
{
    /// <summary>
    /// GLM-H07-103: builds the TrackingLab scene — board/pivot + a
    /// TrackingLabDriver instance with synthetic fixtures (crossover
    /// occlusion, high-speed switches, clock gaps + recovery) and a 3000+
    /// frame long replay per side, all from injected software fixtures.
    /// </summary>
    public static class TrackingLabBuilder
    {
        const int LongReplayFrames = 3000;

        public const string ScenePath = "Assets/VirtualHand/Experiments/Tracking/TrackingLab.unity";

        /// <summary>
        /// r3: builds AND SAVES the real scene asset — the executable lab
        /// entry (autoBuildAndPlay set). Opening TrackingLab.unity and
        /// pressing Play replays the standard scenario.
        /// </summary>
        [MenuItem("Neuralife/Tracking Lab/Build TrackingLab Scene")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
                UnityEditor.SceneManagement.NewSceneMode.Single);
            var go = new GameObject("TrackingLab");
            var driver = go.AddComponent<TrackingLabDriver>();
            driver.autoBuildAndPlay = true; // the scene IS the executable entry
            BuildFixtures(driver);
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[TrackingLabBuilder] scene saved: " + ScenePath
                + " — " + driver.Summary());
        }

        /// <summary>
        /// Builds the synthetic fixtures on the driver: baseline hold,
        /// crossover occlusion (both sides swap positions), high-speed
        /// switch, clock gap and recovery — then a long linear sweep.
        /// </summary>
        /// <summary>
        /// r3: delegates to the runtime fixture builder on the driver, so
        /// the editor menu and the scene's auto-entry build IDENTICAL
        /// fixtures (one definition, no drift).
        /// </summary>
        public static void BuildFixtures(TrackingLabDriver driver)
        {
            driver.BuildStandardFixtures();
        }

    }
}
